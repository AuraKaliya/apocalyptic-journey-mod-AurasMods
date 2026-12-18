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
        internal sealed class OrdinaryOrderSource
        {
            public string Provider="",Module="";
            public string? Profile;
            internal bool Matches(OrdinaryOrderSource? other)=>other!=null&&Provider==other.Provider&&Module==other.Module&&Profile==other.Profile;
            internal static OrdinaryOrderSource From(SessionAccess owner,string? profile)=>new(){Provider=owner.Provider.Value,Module=owner.Module.Value,Profile=profile};
        }
        private sealed class OrdinaryPacket
        {
            public string Save="",Intent="";
            public long Revision;
            public string? Career,Familiar;
            public string[]? Deck,Relics,Careers,Partners;
            [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public OrdinaryOrderSource? Source;
            [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string? Selection;
            [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Withdraw;
        }
        internal sealed class OrdinaryOrder
        {
            public int Schema;
            public OrdinaryOrderSource? Source;
            public string? Selection;
            internal bool OwnedBy(OrdinaryOrderSource source)=>source.Profile!=null&&source.Matches(Source);
            public string Save="",Player="",Intent="",Request="",Digest="";
            public long Revision;
            public string? Career,Familiar,RandomCareer,RandomFamiliar;
            public string[]? Deck,Relics,CareerPool,PartnerPool;

            internal void KeepRevealed(OrdinaryOrder? prior)
            {
                if(prior==null||Player!=prior.Player||Save!=prior.Save||Source?.Profile!=RandomProfile||!Source.Matches(prior.Source))return;
                bool Retained(int index)=>RandomOption.Token(Selection,index) is {Length:32} token&&token==RandomOption.Token(prior.Selection,index);
                if(CareerPool!=null&&Retained(0))Career=RandomCareer=prior.RandomCareer;
                if(PartnerPool!=null&&Retained(1))Familiar=RandomFamiliar=prior.RandomFamiliar;
            }
            internal OrdinaryStartChoice View()=>new OrdinaryStartChoice(Career,Familiar,Deck,Relics);
            internal string Identity()
            {
                var fields=new List<object?>{Schema,Save,Player,Intent,Revision,Request,Career,Familiar,RandomCareer,RandomFamiliar,Deck,Relics};
                fields.AddRange(new object?[]{Source?.Provider,Source?.Module,Source?.Profile,Selection,CareerPool,PartnerPool});
                return AtomicFileStore.Key(JsonConvert.SerializeObject(fields));
            }
            internal bool Valid(string save,string player)=>Schema==2&&Save==save&&Player==player&&Revision>0&&Digest==Identity();
        }
        private static string OrdinaryKey(string player)=>OrdinaryMarker+"/"+AtomicFileStore.Key(player);
        internal sealed class OrdinaryReceipts
        {
            private readonly Dictionary<(ScopeRef Room,string Save,string Player,string Intent),(string Request,NetworkTicket? Ticket)> accepted=new();
            internal Result<NetworkTicket?>? Read(ScopeRef room,string save,string player,string intent,string request)
            {
                if(!accepted.TryGetValue((room,save,player,intent),out var prior))return null;
                return prior.Request==request?Result<NetworkTicket?>.Success(prior.Ticket):
                    Result<NetworkTicket?>.Failure(CoreErrorCode.Conflict,"同一开局意图已由另一份请求使用。");
            }
            internal void Remember(ScopeRef room,string save,string player,string intent,string request,NetworkTicket? ticket)=>
                accepted[(room,save,player,intent)]=(request,ticket);
            internal void Clear()=>accepted.Clear();
        }
        private readonly OrdinaryReceipts ordinaryReceipts=new();
        private OrdinaryOrder? ordinaryReplica;
        private readonly Dictionary<string,string> ordinaryParts=new Dictionary<string,string>(StringComparer.Ordinal);
        private string ordinaryRoom="";
        private event Action? ordinaryChanged;
        private void NotifyOrdinary()
        {
            if(ordinaryChanged==null)return;
            foreach(Action callback in ordinaryChanged.GetInvocationList())try{callback();}catch(Exception e){Diag.For(Log, "ordinary-start.observer-failed")?.Write(("reason", e.GetBaseException()));}
        }
        private bool ordinaryReplicaEditable;
        private (ScopeRef Scope,NetworkTicket Ticket,INetworkActionApi Channel,string Intent,string? Automatic)? ordinaryPending;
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
            var plan=Plan(host,scope);return plan.IsSuccess&&OrdinaryMode(plan.Value);
        }
        internal string OrdinaryStamp(string player)=>OrdinaryFor(player)?.Request??"";
        internal void NotifyOrdinaryView()=>NotifyOrdinary();
        private bool EditableOrdinary(string player)=>native?.OrdinaryEditable(player)==true;
        private static Result<Unit> CheckSelections(OrdinaryPacket q,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> table,bool peerRandom=false)
        {
            bool Contains(StartSlot slot,IEnumerable<string>? values,int cap)
            {
                if(values==null)return true;
                var list=values.ToArray();if(list.Length>cap)return false;
                if(peerRandom&&slot is StartSlot.Career or StartSlot.Familiar)
                    return list.All(id=>OrdinaryStartCatalog.PeerChoiceExists(slot,id));
                if(slot==StartSlot.Relics&&list.Distinct(StringComparer.Ordinal).Count()!=list.Length)return false;
                var ids=new HashSet<string>(table[slot].Select(v=>v.Id),StringComparer.Ordinal);
                return list.All(id=>id!=null&&ids.Contains(id));
            }
            bool Pick(StartSlot slot,string? id,string[]? roster)
            {
                if(id!=OrdinaryStartChoice.Random)return roster==null&&(id==null||Contains(slot,new[]{id},1));
                return roster!=null&&roster.Length>0&&roster.Distinct(StringComparer.Ordinal).Count()==roster.Length&&Contains(slot,roster,512);
            }
            return Pick(StartSlot.Career,q.Career,q.Careers)&&Pick(StartSlot.Familiar,q.Familiar,q.Partners)&&
                Contains(StartSlot.Deck,q.Deck,150)&&Contains(StartSlot.Relics,q.Relics,150)?Ok():No(CoreErrorCode.InvalidInput,"开局条目不可选、超出 150 项、遗物重复或随机池为空。");
        }
        private Result<Unit> VerifyOrdinary(ScopeRef scope,string player,OrdinaryPacket q)
        {
            if(q==null||!OrdinaryLobby(scope)||q.Save!=Save||!host.IsAuthority||!Id(q.Intent))
                return No(CoreErrorCode.ScopeClosed,"原普通新局或该玩家的战备已经关闭。");
            var old=OrdinaryFor(player);string hash=AtomicFileStore.Key(JsonConvert.SerializeObject(q));
            if(old!=null&&old.Intent==q.Intent)return old.Request==hash?Ok():No(CoreErrorCode.Conflict,"同一开局意图的内容已改变。");
            if(!EditableOrdinary(player))return No(CoreErrorCode.ScopeClosed,"本人的战备选择已经关闭。");
            if((old?.Revision??0)!=q.Revision)return No(CoreErrorCode.StaleRevision,"房主已受理更新的开局选择。");
            if(q.Source?.Profile is {} profile)
            {
                if(!NativeModes.ConfirmedWorld||profile!=RandomProfile||randomOption==null||!randomOption.Owner.IsActive||
                    randomOption.Owner.Provider.Value!=q.Source.Provider||randomOption.Owner.Module.Value!=q.Source.Module||
                    q.Deck!=null||q.Relics!=null||q.Career!=null&&q.Career!=OrdinaryStartChoice.Random||
                    q.Familiar!=null&&q.Familiar!=OrdinaryStartChoice.Random)
                    return No(CoreErrorCode.SourceUnavailable,"当前世界推演没有此开局配置来源。");
                if(q.Withdraw&&(old?.OwnedBy(q.Source)!=true||q.Career!=null||q.Familiar!=null||q.Deck!=null||q.Relics!=null||q.Careers!=null||q.Partners!=null))
                    return No(CoreErrorCode.NotAuthorized,"只能撤回此配置来源已提交的开局方案。");
                if(q.Withdraw?q.Selection!=null:!NetworkCommandDigest(q.Selection)||
                    (RandomOption.Token(q.Selection,0)!="")!=(q.Career!=null)||(RandomOption.Token(q.Selection,1)!="")!=(q.Familiar!=null)||
                    q.Career==null&&q.Familiar==null)return No(CoreErrorCode.InvalidInput,"开局配置修订无效。");
            }
            else if(q.Withdraw||q.Selection!=null)return No(CoreErrorCode.InvalidInput,"手动开局指令不能撤回自动配置。");
            bool peerRandom=q.Source?.Profile==RandomProfile&&host.HasLocalPlayer&&player!=host.LocalPlayer.Id;
            return q.Withdraw?Ok():CheckSelections(q,OrdinaryStartCatalog.Read(false),peerRandom);
        }
        private static bool NetworkCommandDigest(string? value)=>value?.Length==64&&value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
        private void AcceptOrdinary(ScopeRef scope,string player,OrdinaryPacket q)
        {
            var valid=VerifyOrdinary(scope,player,q);if(!valid.IsSuccess)throw new InvalidOperationException(valid.Error.Message);
            var prior=OrdinaryFor(player);if(prior?.Intent==q.Intent)return;
            var order=new OrdinaryOrder{Schema=2,Save=Save,Player=player,Intent=q.Intent,Request=AtomicFileStore.Key(JsonConvert.SerializeObject(q)),
                Source=q.Withdraw?null:q.Source,Selection=q.Selection,
                Revision=q.Revision+1,Deck=q.Deck,Relics=q.Relics};
            // During preparation only freeze the sender's eligible roster. Never roll on Ready.
            order.CareerPool=q.Careers;order.PartnerPool=q.Partners;
            order.Career=q.Career==OrdinaryStartChoice.Random?null:q.Career;
            order.Familiar=q.Familiar==OrdinaryStartChoice.Random?null:q.Familiar;
            order.KeepRevealed(prior);
            order.Digest=order.Identity();
            var save=GameSaveManager.GetNowSave();string key=OrdinaryKey(player);
            bool existing=save.GameVars.TryGetValue(key,out var raw);save.GameVars[key]=JsonConvert.SerializeObject(order);
            try{NativeAdventureSave.Write(save);}catch{if(existing)save.GameVars[key]=raw;else save.GameVars.Remove(key);throw;}
            Diag.For(Log, "ordinary-opening.authorized")?.Write(
                ("player", player), ("save", Save), ("revision", order.Revision),
                ("operation", order.Digest));
            transport?.ProjectionsChanged();NotifyOrdinary();
        }

        private sealed partial class OrdinaryBound:IOrdinaryStartApi,IConfiguredStartApi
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
            public Result<OrdinaryStartForm> GetOwnStart(ScopeRef lobby)=>OwnStart(lobby,true);
            private Result<OrdinaryStartForm> OwnStart(ScopeRef lobby,bool readCatalog)
            {
                var check=access.CheckRead(lobby);if(!check.IsSuccess)return Result<OrdinaryStartForm>.Failure(check.Error);
                if(!access.HasLocalPlayer||!world.OrdinaryLobby(lobby))return Result<OrdinaryStartForm>.Failure(CoreErrorCode.SourceUnavailable,"本入口用于普通冒险的新角色。");
                try
                {
                    var order=world.OrdinaryFor(access.LocalPlayer.Id);
                    return Result<OrdinaryStartForm>.Success(new OrdinaryStartForm(world.Save,order?.Revision??0,
                        world.IsRemote?world.ordinaryReplicaEditable&&world.native?.OrdinaryEditingOpen(access.LocalPlayer.Id)==true:world.EditableOrdinary(access.LocalPlayer.Id),
                        order?.View()??new OrdinaryStartChoice(),readCatalog?OrdinaryStartCatalog.Read(true):
                            new Dictionary<StartSlot,IReadOnlyList<OpeningCandidate>>()));
                }
                catch(Exception ex){return Result<OrdinaryStartForm>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
            public Result<NetworkTicket?> Submit(ScopeRef lobby,string save,long expected,OrdinaryStartChoice choice,string intent)=>
                SubmitOwned(lobby,save,expected,choice,intent,null,null,false);
            internal Result<NetworkTicket?> SubmitOwned(ScopeRef lobby,string save,long expected,OrdinaryStartChoice choice,string intent,
                string? profile,string? selection,bool withdraw,string? automatic=null)
            {
                var control=access.CheckControl();if(!control.IsSuccess)return Result<NetworkTicket?>.Failure(control.Error);
                var live=access.CheckRead(lobby);if(!live.IsSuccess)return Result<NetworkTicket?>.Failure(live.Error);
                if(choice==null||!Id(intent)||!access.HasLocalPlayer||!world.OrdinaryLobby(lobby)||world.Save!=save)
                    return Result<NetworkTicket?>.Failure(CoreErrorCode.ScopeClosed,"原普通开局或玩家作用域已关闭。");
                string player=access.LocalPlayer.Id;
                var body=new OrdinaryPacket{Save=save,Intent=intent,Revision=expected,Career=choice.Career,Familiar=choice.Familiar,
                    Source=OrdinaryOrderSource.From(access,profile),Selection=selection,Withdraw=withdraw,
                    Deck=choice.Deck?.ToArray(),Relics=choice.Relics?.ToArray()};
                // Identify the caller's selection before capturing a random roster that may change after acceptance.
                string request=AtomicFileStore.Key(JsonConvert.SerializeObject(body));
                if(world.ordinaryReceipts.Read(lobby,save,player,intent,request) is {} known)return known;
                var form=OwnStart(lobby,!withdraw);if(!form.IsSuccess)return Result<NetworkTicket?>.Failure(form.Error);
                string[]? Roster(string? id,StartSlot slot)=>id==OrdinaryStartChoice.Random?form.Value.Catalog[slot].Select(c=>c.Id).ToArray():null;
                body.Careers=Roster(choice.Career,StartSlot.Career);body.Partners=Roster(choice.Familiar,StartSlot.Familiar);
                Result<NetworkTicket?> Accepted(NetworkTicket? ticket)
                {
                    world.ordinaryReceipts.Remember(lobby,save,player,intent,request,ticket);
                    return Result<NetworkTicket?>.Success(ticket);
                }
                try
                {
                    var prior=world.OrdinaryFor(player);
                    if(prior!=null&&prior.Intent==intent)
                    {
                        if(prior.Request!=AtomicFileStore.Key(JsonConvert.SerializeObject(body)))
                            return Result<NetworkTicket?>.Failure(CoreErrorCode.Conflict,"同一开局意图的内容已改变。");
                        if(!world.IsRemote)return Accepted(null);
                    }
                    else
                    {
                        if(!form.Value.Editable||form.Value.Revision!=expected)
                            return Result<NetworkTicket?>.Failure(CoreErrorCode.StaleRevision,"原战备、玩家或开局修订已变化。");
                        var valid=withdraw?Ok():CheckSelections(body,form.Value.Catalog);
                        if(!valid.IsSuccess)return Result<NetworkTicket?>.Failure(valid.Error);
                    }
                    if(!world.IsRemote){world.AcceptOrdinary(lobby,player,body);return Accepted(null);}
                    var channel=world.transport!.Bind(access);
                    var send=channel.SubmitNetworkAction(new NetworkActionRequest<OrdinaryPacket>("Core/"+OrdinaryCommand,1,lobby,intent,body));
                    if(!send.IsSuccess)return Result<NetworkTicket?>.Failure(send.Error);
                    world.ordinaryPending=(lobby,send.Value,channel,intent,automatic);return Accepted(send.Value);
                }
                catch(Exception ex){return Result<NetworkTicket?>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
        }
    }
}
