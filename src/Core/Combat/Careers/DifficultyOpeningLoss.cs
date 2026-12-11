using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private const string LossBookKey="Aura.Core.Difficulty.OpeningLoss/1";
    private const string LossMark="Aura.Core.Difficulty.Health/";
    private sealed class OpeningLossBook
    {
        public string Save="";
        public Dictionary<string,long> Counts=new(StringComparer.Ordinal);
        public Dictionary<string,OpeningLossOrder> History=new(StringComparer.Ordinal);
        public OpeningLossOrder? Current;
    }
    private sealed class OpeningLossOrder
    {
        public string Save="",Node="",Id="",Host="";
        public string[] Sources=Array.Empty<string>(),Players=Array.Empty<string>();
        public int[] Percent=Array.Empty<int>();
        public Dictionary<string,string> Results=new(StringComparer.Ordinal);
        public Dictionary<string,LossReport> Facts=new(StringComparer.Ordinal);
        public bool Closed;
        internal bool Valid()=>WalletNative.Digest(Id)&&WalletNative.Digest(Node)&&(WalletNative.Digest(Save)||Guid.TryParseExact(Save,"N",out _))&&
            Sources.Length==Percent.Length&&Percent.All(v=>v>=0&&v<=100)&&Sources.All(WalletNative.Digest)&&
            Players.Length>0&&Players.Length<=32&&Players.Distinct(StringComparer.Ordinal).Count()==Players.Length&&
            !string.IsNullOrWhiteSpace(Host)&&Facts!=null&&Facts.Count==Results.Count&&
            Results.All(k=>Players.Contains(k.Key,StringComparer.Ordinal)&&WalletNative.Digest(k.Value)&&Facts.TryGetValue(k.Key,out var f)&&
                f.Order==Id&&f.Player==k.Key&&f.Save==Save&&f.Seal()==k.Value&&f.Proof==k.Value);
    }
    private sealed class OpeningSeat
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal string Level="",Issue="";
        internal StatusManager? Body;
        internal RoleTable? Role;
        internal int Health=-1;
        internal OpeningLossOrder? Order;
        internal HardUse[]? OriginalRules;
        internal string Permit="";
        internal NetworkTicket? Ticket;
        internal int Attempt;
        internal DateTime Next;
    }
    private sealed class LossReport
    {
        public string Order="",Save="",Player="",Outcome="",Proof="";
        public int Opening,Before,Request,After;
        internal string Seal()=>RankHash(Order,Save,Player,Outcome,Opening.ToString(CultureInfo.InvariantCulture),
            Before.ToString(CultureInfo.InvariantCulture),Request.ToString(CultureInfo.InvariantCulture),After.ToString(CultureInfo.InvariantCulture));
    }
    private sealed class LossOffer {public string Room="",Nonce="",Member="";public long Generation;public OpeningLossOrder? Order;}
    private readonly Dictionary<ScopeRef,OpeningSeat> openingSeats=new();
    private IDisposable? openingLossWire;

    private void AttachOpeningLoss()
    {
        scopes.Changed+=OpeningLossScope;
        scopes.NativeBattleEnded+=OriginalLossEnded;
        network.Ticked+=TickOpeningLoss;
        openingLossWire=network.RegisterMemberProjection("Difficulty.OpeningLoss.v1",ProjectOpeningLoss,ReceiveOpeningLoss);
        var registered=commands.RegisterNetworkAction<LossReport>(new NetworkActionSpec("OriginalOpeningLoss",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Difficulty.OpeningLoss.Owner.v1","Difficulty.OpeningLoss.Role.v1"),c=>AcceptOpeningLoss(c.Scope,c.Player.Id,c.Payload,false),(tx,c)=>
        {
            var step=transactions.StageNativeStep(system,tx,"health/"+c.Payload.Order,()=>AcceptOpeningLoss(c.Scope,c.Player.Id,c.Payload,false),()=>
            {
                var committed=AcceptOpeningLoss(c.Scope,c.Player.Id,c.Payload,true);
                if(!committed.IsSuccess)throw new IOException(committed.Error.Message);
            });
            return step.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Order):Result<string>.Failure(step.Error);
        });
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
    }
    private void CloseOpeningLoss()
    {scopes.Changed-=OpeningLossScope;scopes.NativeBattleEnded-=OriginalLossEnded;network.Ticked-=TickOpeningLoss;openingLossWire?.Dispose();openingSeats.Clear();lateLossOffers.Clear();}

    private void OpeningLossScope(ScopeChange change)
    {
        if(change.Scope.Kind==ScopeKind.Adventure&&change.Kind==ScopeChangeKind.Closed)lateLossOffers.Remove(change.Scope);
        if(change.Scope.Kind!=ScopeKind.Battle)return;
        if(change.Kind==ScopeChangeKind.Closed)
        {
            openingSeats.Remove(change.Scope);
            return;
        }
        if(change.Source!="Fight_Start.Init"||FightUI.IsReset||FightManager.Instance is not FightManager fight||fight.IsFake||
            !hardRules.Values.Any(r=>r.Rule.Moment==DifficultyMoment.PriorBattlesHealthLoss))return;
        var seat=new OpeningSeat{Scope=change.Scope,Fight=fight,Epoch=fight.TempVarsMap,Level=fight.level};
        openingSeats[change.Scope]=seat;TickOpeningSeat(seat);
    }
    private static bool AtOriginalFight(OpeningSeat seat)=>ReferenceEquals(FightManager.Instance,seat.Fight)&&!seat.Fight.IsFake&&
        ReferenceEquals(seat.Fight.TempVarsMap,seat.Epoch)&&seat.Fight.level==seat.Level&&seat.Fight.fightType!=FightType.Win&&
        seat.Fight.fightType!=FightType.Loss&&seat.Fight.fightType!=FightType.Escape&&seat.Fight.fightType!=FightType.None&&!FightUI.IsReset;
    private void LossIssue(OpeningSeat s,Exception e)
    {
        string reason=e.GetBaseException().Message;if(s.Issue==reason)return;
        s.Issue=reason;Diag.For(log, "difficulty.opening-loss-unavailable")?.Write(("battle", s.Scope.InstanceId), ("reason", reason));
    }
    private void TickOpeningLoss(){foreach(var seat in openingSeats.Values.ToArray())TickOpeningSeat(seat);TickLateLoss();}
    private void TickOpeningSeat(OpeningSeat seat)
    {
        if(!scopes.IsLive(seat.Scope)||!AtOriginalFight(seat))return;
        try
        {
            if(seat.Body==null&&FightPlayer.Instance?.Status is StatusManager candidate&&RoleTable.Instance is RoleTable owner&&
                owner.Id==candidate.InstanceId&&owner.Id==scopes.LocalPlayer.Id&&Living(seat.Fight,candidate)&&!candidate.IsApplyingAuthoritativeStatus)
            {seat.Body=candidate;seat.Role=owner;seat.Health=candidate.CurHp;}
            if(DateTime.UtcNow<seat.Next)return;seat.Next=DateTime.UtcNow.AddMilliseconds(350);
            if(IsFieldAuthority&&seat.Order==null)AdmitOpeningLoss(seat);
            if(seat.Order==null||seat.Order.Closed||seat.Body==null||seat.Role==null||!ReferenceEquals(seat.Body,FightPlayer.Instance?.Status)||
                !ReferenceEquals(RoleTable.Instance,seat.Role)||seat.Body.InstanceId!=seat.Role.Id||!Living(seat.Fight,seat.Body))return;
            if(!IsFieldAuthority&&(!fieldSlots.TryGetValue(seat.Scope,out var slot)||slot.Nonce!=seat.Permit||slot.AdventureId!=seat.Order.Save))return;
            if(!seat.Order.Players.Contains(seat.Role.Id,StringComparer.Ordinal)||seat.Order.Results.ContainsKey(seat.Role.Id))return;
            var receipt=ApplyOpeningLoss(seat,seat.Order);
            if(receipt==null)return;
            var adventure=scopes.OfKind(ScopeKind.Adventure).Where(s=>scopes.Contains(s,seat.Scope)).ToArray();if(adventure.Length!=1)return;
            if(IsFieldAuthority)
            {
                var result=AcceptOpeningLoss(adventure[0],seat.Role.Id,receipt,true);
                if(!result.IsSuccess)throw new IOException(result.Error.Message);
                return;
            }
            if(seat.Ticket!=null)
            {
                var result=commands.GetNetworkResult(seat.Ticket);
                if(result.IsSuccess&&(result.Value.Status==OperationStatus.Accepted||result.Value.Status==OperationStatus.Committed))return;
                seat.Ticket=null;seat.Attempt++;
            }
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<LossReport>("Core/OriginalOpeningLoss",1,adventure[0],
                "original/"+receipt.Proof+"/"+seat.Attempt,receipt));
            if(sent.IsSuccess)seat.Ticket=sent.Value;
        }
        catch(Exception error){LossIssue(seat,error);}
    }

    private static OpeningLossBook ReadLossBook(SaveInfo save)
    {
        string id=RecordAdventureId(save);
        var disk=WalletNative.ReadAdventure(save).Data;
        string? actual=(string?)disk["GameVars"]?[LossBookKey];save.GameVars.TryGetValue(LossBookKey,out var memory);
        if(actual!=memory)throw new IOException("原开局难度存档与当前内存不同。");
        if(actual==null)return new OpeningLossBook{Save=id};
        var book=JsonConvert.DeserializeObject<OpeningLossBook>(actual);
        if(book==null||book.Save!=id||book.Counts==null||book.History==null||book.History.Any(p=>p.Key!=p.Value?.Id||!p.Value.Valid()||p.Value.Save!=id)||book.Counts.Any(k=>!WalletNative.Digest(k.Key)||k.Value<0)||
            book.Current!=null&&(!book.Current.Valid()||book.Current.Save!=id))throw new IOException("原难度计数或开战原单损坏。");
        return book;
    }
    private static void WriteLossBook(SaveInfo save,OpeningLossBook book)
    {
        string value=JsonConvert.SerializeObject(book);string? old=save.GameVars.TryGetValue(LossBookKey,out var prior)?prior:null;
        try
        {save.GameVars[LossBookKey]=value;NativeAdventureSave.Write(save);if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[LossBookKey]!=value)throw new IOException("原存档尚未保存本次作业。");}
        catch
        {
            try
            {
                string? written=(string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[LossBookKey];
                if(written==old){if(old==null)save.GameVars.Remove(LossBookKey);else save.GameVars[LossBookKey]=old;}
            }
            catch(IOException) { }
            throw;
        }
    }
    private void AdmitOpeningLoss(OpeningSeat seat)
    {
        var save=WalletNative.CurrentSave();if(save==null)return;
        var book=ReadLossBook(save);ApplyRecordedLossEnd(save,book);
        if(AuthorityDifficulties()==null)return;
        var choices=seat.OriginalRules??=CaptureDifficulties(DifficultyMoment.PriorBattlesHealthLoss);
        var node=save.mapTree?.currentNode;
        string expedition="";
        if(save.GameVars.TryGetValue("Aura.Core.Mode.Expedition",out var record))
        {var floor=JObject.Parse(record);expedition=RankHash((string?)floor["Run"]??"",(string?)floor["Floor"]??"",(string?)floor["Visited"]?["Position"]??"");}
        string anchor=RankHash(book.Save,save.modeType,save.Level.ToString(CultureInfo.InvariantCulture),seat.Level,
            node?.depth.ToString(CultureInfo.InvariantCulture)??"",node?.data?.TryGetValue("Id",out var location)==true?location:"",expedition);
        if(book.Current?.Node==anchor&&!book.Current.Closed){seat.Order=book.Current;network.ProjectionsChanged();return;}
        if(choices.Length==0){seat.Order=new OpeningLossOrder{Closed=true};return;}
        var players=seat.Fight.statuses.Values.Where(s=>s!=null&&(s.fatherObject is FightPlayer||s.fatherObject is OtherPlayer)&&save.roleTable.ContainsKey(s.InstanceId))
            .Select(s=>s.InstanceId).Distinct(StringComparer.Ordinal).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        if(players.Length==0||!players.Contains(scopes.LocalPlayer.Id,StringComparer.Ordinal))return;
        var added=GameServer.Instance?.LobbyInfo?.AddedPlayers;
        var ids=added?.Select(p=>p?.Id).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        var room=network.CurrentMembership;
        if(ids==null||ids.Length==0||!players.SequenceEqual(ids,StringComparer.Ordinal)||
            (room.Connected?!room.IsHost||!players.SequenceEqual(room.Members.OrderBy(p=>p,StringComparer.Ordinal)):
                players.Length!=1||Mirror.NetworkServer.connections.Count>1))return;
        var sources=new List<string>();var percentages=new List<int>();
        foreach(var use in choices)
        {
            var rule=use.Entry.Rule;string key=RankHash(use.Entry.Provider,rule.LocalId);
            if(!book.Counts.TryGetValue(key,out long prior)&&rule.LegacyCounter!=null&&save.GameVars.TryGetValue(rule.LegacyCounter,out var legacy))
            {if(!long.TryParse(legacy,NumberStyles.None,CultureInfo.InvariantCulture,out prior)||prior<0)throw new InvalidDataException("原难度历史计数无法解析。");}
            sources.Add(key);percentages.Add((int)Math.Min(rule.PercentageLimit,Math.Min(prior,rule.PercentageLimit)*rule.Amount*use.Count));
            book.Counts[key]=checked(prior+1);
        }
        if(book.Current!=null)book.History[book.Current.Id]=book.Current;
        book.Current=new OpeningLossOrder{Id=RankHash(book.Save,Guid.NewGuid().ToString("N")),Save=book.Save,Host=scopes.LocalPlayer.Id,Node=anchor,Sources=sources.ToArray(),Percent=percentages.ToArray(),Players=players};
        WriteLossBook(save,book);seat.Order=book.Current;network.ProjectionsChanged();
        Diag.For(log, "difficulty.opening-loss-admitted")?.Write(
            ("battle", seat.Scope.InstanceId), ("operation", book.Current.Id), ("percent", string.Join(",",percentages)));
    }
    private IReadOnlyDictionary<string,string> ProjectOpeningLoss(ScopeRef scope,string member)
    {
        var view=new Dictionary<string,string>();var room=network.CurrentMembership;
        if(scope.Kind==ScopeKind.Adventure)return ProjectLateLoss(room,member,view);
        if(!room.IsHost||!room.Connected||!room.Members.Contains(member)||!openingSeats.TryGetValue(scope,out var seat)||seat.Order is not {Closed:false} order||!order.Players.Contains(member,StringComparer.Ordinal))return view;
        var original=FieldSlot(scope);var copy=JsonConvert.DeserializeObject<OpeningLossOrder>(JsonConvert.SerializeObject(order))!;
        foreach(string other in copy.Results.Keys.Where(k=>k!=member).ToArray()){copy.Results.Remove(other);copy.Facts.Remove(other);}
        view["opening"]=JsonConvert.SerializeObject(new LossOffer{Member=member,Room=room.RoomId,Generation=room.Generation,Nonce=original.Nonce,Order=copy});return view;
    }
    private void ReceiveOpeningLoss(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        var room=network.CurrentMembership;
        if(scope.Kind==ScopeKind.Adventure){ReceiveLateLoss(scope,delta);return;}
        if(!room.Connected||room.IsHost||!openingSeats.TryGetValue(scope,out var seat)||!delta.TryGetValue("opening",out var raw))return;
        if(raw==null){seat.Order=null;seat.Ticket=null;return;}
        try
        {
            var offer=JsonConvert.DeserializeObject<LossOffer>(raw);
            if(offer?.Order==null||!offer.Order.Valid()||offer.Order.Closed||offer.Order.Host!=room.HostMember||offer.Room!=room.RoomId||offer.Generation!=room.Generation||
                offer.Member!=scopes.LocalPlayer.Id||!Guid.TryParseExact(offer.Nonce,"N",out _))return;
            if(seat.Permit!=offer.Nonce){seat.Ticket=null;seat.Attempt=0;}
            seat.Order=offer.Order;seat.Permit=offer.Nonce;seat.Next=DateTime.MinValue;
        }
        catch(JsonException e){LossIssue(seat,e);}
    }
}
