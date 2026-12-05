using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private const string OrdinaryCommand="ChooseOrdinaryOpening";
        internal const string OrdinaryMarker="Aura.Core.OrdinaryOpening.1";
        private sealed class OrdinaryPacket
        {
            public string Save="",Intent="";
            public long Revision;
            public string? Career,Familiar;
            public string[]? Deck,Relics,Careers,Partners;
        }
        internal sealed class OrdinaryOrder
        {
            public int Schema=1;
            public string Save="",Player="",Intent="",Request="",Digest="";
            public long Revision;
            public string? Career,Familiar,RandomCareer,RandomFamiliar;
            public string[]? Deck,Relics;
            internal OrdinaryStartChoice View()=>new OrdinaryStartChoice(Career,Familiar,Deck,Relics);
            internal string Identity()=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object?[]{Schema,Save,Player,Intent,Revision,Request,Career,Familiar,RandomCareer,RandomFamiliar,Deck,Relics}));
            internal bool Valid(string save,string player)=>Schema==1&&Save==save&&Player==player&&Revision>0&&Digest==Identity();
        }
        private static string OrdinaryKey(string player)=>OrdinaryMarker+"/"+AtomicFileStore.Key(player);
        private OrdinaryOrder? ordinaryReplica;
        private readonly Dictionary<string,string> ordinaryParts=new Dictionary<string,string>(StringComparer.Ordinal);
        private string ordinaryRoom="";
        private event Action? ordinaryChanged;
        private void NotifyOrdinary()
        {
            if(ordinaryChanged==null)return;
            foreach(Action callback in ordinaryChanged.GetInvocationList())try{callback();}catch(Exception e){Log("event=ordinary-start.observer-failed reason="+e.GetBaseException().Message);}
        }
        private bool ordinaryReplicaEditable;
        private (ScopeRef Scope,NetworkTicket Ticket,INetworkActionApi Channel,string Intent)? ordinaryPending;
        internal IOrdinaryStartApi Ordinary(SessionAccess owner)=>new OrdinaryBound(this,owner);
        private OrdinaryOrder? OrdinaryFor(string player)
        {
            if(IsRemote)return ordinaryReplica?.Valid(Save,player)==true?ordinaryReplica:null;
            var save=GameSaveManager.GetNowSave();
            if(save?.GameVars==null||!save.GameVars.TryGetValue(OrdinaryKey(player),out var raw))return null;
            var order=JsonConvert.DeserializeObject<OrdinaryOrder>(raw);
            if(order?.Valid(Save,player)!=true)throw new FormatException("普通开局原单与存档不一致。");
            return order;
        }
        private bool OrdinaryLobby(ScopeRef scope)
        {
            if(scope.Kind!=ScopeKind.Lobby||!scopes.IsLive(scope)||Leaving||string.IsNullOrEmpty(Save))return false;
            var plan=Plan(host,scope);return plan.IsSuccess&&plan.Value.Provider=="Game"&&plan.Value.ModeId=="Normal";
        }
        internal string OrdinaryStamp(string player)=>OrdinaryFor(player)?.Digest??"";
        internal void NotifyOrdinaryView()=>NotifyOrdinary();
        private bool EditableOrdinary(string player)=>native?.OrdinaryEditable(player)==true;
        private static Result<Unit> CheckSelections(OrdinaryPacket q,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> table)
        {
            bool Contains(StartSlot slot,IEnumerable<string>? values,int cap)
            {
                if(values==null)return true;
                var list=values.ToArray();if(list.Length>cap)return false;
                var ids=new HashSet<string>(table[slot].Select(v=>v.Id),StringComparer.Ordinal);
                return list.All(id=>id!=null&&ids.Contains(id));
            }
            bool Pick(StartSlot slot,string? id,string[]? roster)
            {
                if(id!=OrdinaryStartChoice.Random)return roster==null&&(id==null||Contains(slot,new[]{id},1));
                return roster!=null&&roster.Length>0&&roster.Distinct(StringComparer.Ordinal).Count()==roster.Length&&Contains(slot,roster,512);
            }
            return Pick(StartSlot.Career,q.Career,q.Careers)&&Pick(StartSlot.Familiar,q.Familiar,q.Partners)&&
                Contains(StartSlot.Deck,q.Deck,150)&&Contains(StartSlot.Relics,q.Relics,150)?Ok():No(CoreErrorCode.InvalidInput,"开局目录内缺少指定条目，或随机池为空。");
        }
        private Result<Unit> VerifyOrdinary(ScopeRef scope,string player,OrdinaryPacket q)
        {
            if(q==null||!OrdinaryLobby(scope)||q.Save!=Save||!host.IsAuthority||!Id(q.Intent)||!EditableOrdinary(player))
                return No(CoreErrorCode.ScopeClosed,"原普通新局或该玩家的战备已经关闭。");
            var old=OrdinaryFor(player);string hash=AtomicFileStore.Key(JsonConvert.SerializeObject(q));
            if(old!=null&&old.Intent==q.Intent)return old.Request==hash?Ok():No(CoreErrorCode.Conflict,"同一开局意图的内容已改变。");
            if((old?.Revision??0)!=q.Revision)return No(CoreErrorCode.StaleRevision,"房主已受理更新的开局选择。");
            return CheckSelections(q,OrdinaryStartCatalog.Read(false));
        }
        private void AcceptOrdinary(ScopeRef scope,string player,OrdinaryPacket q)
        {
            var valid=VerifyOrdinary(scope,player,q);if(!valid.IsSuccess)throw new InvalidOperationException(valid.Error.Message);
            var prior=OrdinaryFor(player);if(prior?.Intent==q.Intent)return;
            var order=new OrdinaryOrder{Save=Save,Player=player,Intent=q.Intent,Request=AtomicFileStore.Key(JsonConvert.SerializeObject(q)),
                Revision=q.Revision+1,Deck=q.Deck,Relics=q.Relics,RandomCareer=prior?.RandomCareer,RandomFamiliar=prior?.RandomFamiliar};
            string? Reveal(string? choice,StartSlot slot,string[]? ids,ref string? first)
            {
                if(choice!=OrdinaryStartChoice.Random)return choice;
                if(first==null)
                {
                    var options=ids!.OrderBy(i=>i,StringComparer.Ordinal).ToArray();
                    long roll=Convert.ToInt64(AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{Save,player,slot.ToString()})).Substring(0,15),16);
                    first=options[roll%options.Length];
                }
                if(!ids!.Contains(first,StringComparer.Ordinal))throw new InvalidOperationException("此前揭晓的原选项现已不可用。");
                return first;
            }
            order.Career=Reveal(q.Career,StartSlot.Career,q.Careers,ref order.RandomCareer);
            order.Familiar=Reveal(q.Familiar,StartSlot.Familiar,q.Partners,ref order.RandomFamiliar);order.Digest=order.Identity();
            var save=GameSaveManager.GetNowSave();string key=OrdinaryKey(player);
            bool existing=save.GameVars.TryGetValue(key,out var raw);save.GameVars[key]=JsonConvert.SerializeObject(order);
            try{NativeAdventureSave.Write(save);}catch{if(existing)save.GameVars[key]=raw;else save.GameVars.Remove(key);throw;}
            Log("event=ordinary-opening.authorized player="+player+" save="+Save+" revision="+order.Revision+" operation="+order.Digest);
            transport?.ProjectionsChanged();NotifyOrdinary();
        }

        private sealed class OrdinaryBound:IOrdinaryStartApi
        {
            private readonly AdventureModeService world;
            private readonly SessionAccess access;
            internal OrdinaryBound(AdventureModeService world,SessionAccess access){this.world=world;this.access=access;}
            public bool IsAvailable(ScopeRef lobby)=>access.CheckRead(lobby).IsSuccess&&access.HasLocalPlayer&&world.OrdinaryLobby(lobby);
            public Result<IDisposable> Observe(ScopeRef lobby,Action changed)
            {
                var check=access.CheckRead(lobby);if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
                if(changed==null||!world.OrdinaryLobby(lobby))return Result<IDisposable>.Failure(CoreErrorCode.ScopeClosed,"原普通开局大厅已关闭。");
                void Relay(){if(access.CheckRead(lobby).IsSuccess)changed();}
                world.ordinaryChanged+=Relay;var sub=new Api.State.Subscription(()=>world.ordinaryChanged-=Relay);
                access.OnClose(sub.Dispose);return Result<IDisposable>.Success(sub);
            }
            public Result<OrdinaryStartForm> GetOwnStart(ScopeRef lobby)
            {
                var check=access.CheckRead(lobby);if(!check.IsSuccess)return Result<OrdinaryStartForm>.Failure(check.Error);
                if(!access.HasLocalPlayer||!world.OrdinaryLobby(lobby))return Result<OrdinaryStartForm>.Failure(CoreErrorCode.SourceUnavailable,"本入口用于普通冒险的新角色。");
                try
                {
                    var order=world.OrdinaryFor(access.LocalPlayer.Id);
                    return Result<OrdinaryStartForm>.Success(new OrdinaryStartForm(world.Save,order?.Revision??0,
                        world.IsRemote?world.ordinaryReplicaEditable&&world.native?.OrdinaryEditingOpen(access.LocalPlayer.Id)==true:world.EditableOrdinary(access.LocalPlayer.Id),
                        order?.View()??new OrdinaryStartChoice(),OrdinaryStartCatalog.Read(true)));
                }
                catch(Exception ex){return Result<OrdinaryStartForm>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
            public Result<NetworkTicket?> Submit(ScopeRef lobby,string save,long expected,OrdinaryStartChoice choice,string intent)
            {
                var control=access.CheckControl();if(!control.IsSuccess)return Result<NetworkTicket?>.Failure(control.Error);
                var form=GetOwnStart(lobby);if(!form.IsSuccess)return Result<NetworkTicket?>.Failure(form.Error);
                if(choice==null||!form.Value.Editable||form.Value.Save!=save||form.Value.Revision!=expected||!Id(intent))
                    return Result<NetworkTicket?>.Failure(CoreErrorCode.StaleRevision,"原战备、玩家或开局修订已变化。");
                string[]? Roster(string? choiceId,StartSlot slot)=>choiceId==OrdinaryStartChoice.Random?form.Value.Catalog[slot].Select(c=>c.Id).ToArray():null;
                var body=new OrdinaryPacket{Save=save,Intent=intent,Revision=expected,Career=choice.Career,Familiar=choice.Familiar,
                    Deck=choice.Deck?.ToArray(),Relics=choice.Relics?.ToArray(),Careers=Roster(choice.Career,StartSlot.Career),Partners=Roster(choice.Familiar,StartSlot.Familiar)};
                try
                {
                    var valid=CheckSelections(body,form.Value.Catalog);if(!valid.IsSuccess)return Result<NetworkTicket?>.Failure(valid.Error);
                    if(!world.IsRemote){world.AcceptOrdinary(lobby,access.LocalPlayer.Id,body);return Result<NetworkTicket?>.Success(null);}
                    var channel=world.transport!.Bind(access);
                    var send=channel.SubmitNetworkAction(new NetworkActionRequest<OrdinaryPacket>("Core/"+OrdinaryCommand,1,lobby,intent,body));
                    if(!send.IsSuccess)return Result<NetworkTicket?>.Failure(send.Error);
                    world.ordinaryPending=(lobby,send.Value,channel,intent);return Result<NetworkTicket?>.Success(send.Value);
                }
                catch(Exception ex){return Result<NetworkTicket?>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
        }
    }
}
