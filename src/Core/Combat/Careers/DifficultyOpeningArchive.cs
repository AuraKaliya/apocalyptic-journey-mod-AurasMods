using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private readonly HashSet<string> lossEnds=new(StringComparer.Ordinal);
    private readonly Dictionary<ScopeRef,Dictionary<string,OpeningLossOrder>> lateLossOffers=new();
    private readonly Dictionary<string,(NetworkTicket? Ticket,int Attempt)> lateLossTickets=new(StringComparer.Ordinal);
    private TimeSpan nextLateLoss;

    private string LossEndPath(OpeningLossOrder o)=>AtomicFileStore.Resolve(cards.RecordDataRoot,
        "hard/end/"+RankHash(o.Save,o.Host).Substring(0,14)+"/"+o.Id.Substring(0,27)+".json");
    private void OriginalLossEnded(ScopeRef scope)
    {
        if(!IsFieldAuthority||!openingSeats.TryGetValue(scope,out var seat)||seat.Order is not {Closed:false} order)return;
        lossEnds.Add(order.Id);
        try
        {
            string path=LossEndPath(order);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var receipt=new[]{order.Save,order.Host,order.Id,order.Node};
            AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject{["end"]=JArray.FromObject(receipt),["proof"]=RankHash(receipt)}.ToString(Formatting.None)));
            var save=WalletNative.CurrentSave();if(save==null)return;var book=ReadLossBook(save);ApplyRecordedLossEnd(save,book);
            network.ProjectionsChanged();
        }
        catch(Exception e){LossIssue(seat,e);}
    }
    private void ApplyRecordedLossEnd(SaveInfo save,OpeningLossBook book)
    {
        var o=book.Current;if(o==null||o.Closed)return;
        if(!lossEnds.Contains(o.Id))
        {
            byte[] bytes;
            try{bytes=File.ReadAllBytes(LossEndPath(o));}catch(FileNotFoundException){return;}catch(DirectoryNotFoundException){return;}
            var doc=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));var expected=new[]{o.Save,o.Host,o.Id,o.Node};
            if(doc["end"] is not JArray rows||!expected.SequenceEqual(rows.ToObject<string[]>()!)||(string?)doc["proof"]!=RankHash(expected))throw new IOException("原战斗终态收据不一致。");
        }
        o.Closed=true;WriteLossBook(save,book);lossEnds.Remove(o.Id);
    }
    private static IEnumerable<OpeningLossOrder> UnreportedLoss(OpeningLossBook book,string player)=>
        book.History.Values.Concat(book.Current==null?Array.Empty<OpeningLossOrder>():new[]{book.Current})
            .Where(o=>o.Players.Contains(player,StringComparer.Ordinal)&&!o.Results.ContainsKey(player));
    private IReadOnlyDictionary<string,string> ProjectLateLoss(NetworkMembership room,string member,Dictionary<string,string> result)
    {
        if(!room.Connected||!room.IsHost||!room.Members.Contains(member)||WalletNative.CurrentSave() is not SaveInfo save||!save.GameVars.ContainsKey(LossBookKey))return result;
        try
        {
            foreach(var row in UnreportedLoss(ReadLossBook(save),member).Where(r=>r.Host==scopes.LocalPlayer.Id))
            {
                var copy=JsonConvert.DeserializeObject<OpeningLossOrder>(JsonConvert.SerializeObject(row))!;
                copy.Results.Clear();copy.Facts.Clear();
                result[row.Id]=JsonConvert.SerializeObject(new LossOffer{Member=member,Room=room.RoomId,Generation=room.Generation,Order=copy});
            }
        }
        catch(Exception error){Diag.For(log, "difficulty.opening-loss-archive-read")?.Write(("reason", error.GetType().Name));}
        return result;
    }
    private void ReceiveLateLoss(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        var room=network.CurrentMembership;if(!room.Connected||room.IsHost||!scopes.IsLive(scope))return;
        if(!lateLossOffers.TryGetValue(scope,out var rows))lateLossOffers[scope]=rows=new Dictionary<string,OpeningLossOrder>(StringComparer.Ordinal);
        foreach(var item in delta)
        {
            if(item.Value==null){rows.Remove(item.Key);lateLossTickets.Remove(item.Key);continue;}
            try
            {
                var offer=JsonConvert.DeserializeObject<LossOffer>(item.Value);
                if(offer?.Order is OpeningLossOrder o&&o.Valid()&&o.Id==item.Key&&o.Host==room.HostMember&&offer.Room==room.RoomId&&
                    offer.Generation==room.Generation&&offer.Member==scopes.LocalPlayer.Id&&o.Players.Contains(offer.Member,StringComparer.Ordinal))rows[item.Key]=o;
            }
            catch(JsonException e){Diag.For(log, "difficulty.opening-loss-archive-invalid")?.Write(("reason", e.GetType().Name));}
        }
    }
    private void TickLateLoss()
    {
        if(RuntimeClock.Elapsed<nextLateLoss||!scopes.ProfileReady)return;
        nextLateLoss=RuntimeClock.AfterSeconds(1);
        var adventures=scopes.OfKind(ScopeKind.Adventure).ToArray();var role=RoleTable.Instance;
        if(adventures.Length!=1||role==null||role.Id!=scopes.LocalPlayer.Id)return;
        try
        {
            var adventure=adventures[0];IEnumerable<OpeningLossOrder> candidates;
            if(IsFieldAuthority)
            {
                var save=WalletNative.CurrentSave();if(save==null||!save.GameVars.ContainsKey(LossBookKey))return;
                var book=ReadLossBook(save);ApplyRecordedLossEnd(save,book);candidates=UnreportedLoss(book,role.Id).Where(o=>o.Host==role.Id);
            }
            else if(lateLossOffers.TryGetValue(adventure,out var offers))candidates=offers.Values;
            else return;
            foreach(var o in candidates)
            {
                try
                {
                if(openingSeats.Values.Any(s=>s.Order?.Id==o.Id&&AtOriginalFight(s)))continue;
                string path=AtomicFileStore.Resolve(cards.RecordDataRoot,"hard/h/"+RankHash(o.Save,role.Id).Substring(0,14)+"/"+o.Id.Substring(0,27)+".json");
                var r=ReadLoss(path,o,role.Id);
                if(r?.Outcome!="Observed"||!role.SpecialVarMap.TryGetValue(LossMark+o.Id,out var mark)||mark!=r.Proof)continue;
                if(IsFieldAuthority){AcceptOpeningLoss(adventure,role.Id,r,true);continue;}
                var prior=lateLossTickets.TryGetValue(o.Id,out var state)?state:default;
                if(prior.Ticket!=null)
                {
                    var result=commands.GetNetworkResult(prior.Ticket);
                    if(result.IsSuccess&&(result.Value.Status==OperationStatus.Accepted||result.Value.Status==OperationStatus.Committed))continue;
                }
                if(NetworkClient.active)PlayerManager.Instance?.CmdSyncRoleTable(role);
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<LossReport>("Core/OriginalOpeningLoss",1,adventure,"settle/"+r.Proof+"/"+prior.Attempt,r));
                lateLossTickets[o.Id]=(sent.IsSuccess?sent.Value:null,prior.Attempt+1);
                }
                catch(Exception error){Diag.For(log, "difficulty.opening-loss-history-unavailable")?.Write(("order", o.Id), ("reason", error.GetType().Name));}
            }
        }
        catch(Exception e){Diag.For(log, "difficulty.opening-loss-archive-unavailable")?.Write(("reason", e.GetType().Name));}
    }
}
