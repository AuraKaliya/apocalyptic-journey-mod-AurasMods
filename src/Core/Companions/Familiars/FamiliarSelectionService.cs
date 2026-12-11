using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Companions
{
    internal sealed partial class FamiliarSelectionService : IDisposable
    {
        internal sealed class Entry
        {
            internal string Provider="";
            internal FamiliarSpecies Spec=null!;
            internal long Revision;
            internal readonly HashSet<SessionAccess> Owners=new HashSet<SessionAccess>();
        }
        private sealed class Selection
        {
            public int Schema=1;
            public string Player="",Partner="",Bless="",Run="",Operation="",Token="";
            public bool Placeholder;
            public Dictionary<string,string>? Training;
            public bool TrainingRestored;
        }
        private sealed class Projection
        {
            public string Room="";public long Generation;public Selection Choice=null!;
        }
        private const string Pending="Aura.Core.Familiar.Pending.1",Chosen="Aura.Core.Familiar.Confirmed.1",ModeChoice="Aura.Core.Familiar";
        private readonly Dictionary<string,Entry> declarations=new Dictionary<string,Entry>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeRef,Projection> received=new Dictionary<ScopeRef,Projection>();
        private readonly ScopeCatalog scopes;
        private readonly NetworkActionService network;
        private readonly SessionAccess host;
        private readonly INetworkActionApi commands;
        private readonly Action<string> log;
        private IDisposable projection;
        private long revision;
        private static FamiliarSelectionService? current;

        internal FamiliarSelectionService(ScopeCatalog scopes,NetworkActionService network,OperationCoordinator operations,Action<string> log)
        {
            this.scopes=scopes;this.network=network;this.log=log;recoveryOperations=operations;
            host=new SessionAccess(scopes,"Core","FamiliarSelection",log);
            commands=network.Bind(host);
            ConfigureAdmissions(operations);
            projection=network.RegisterMemberProjection("Adventure.FamiliarSelection.v1",Publish,Receive);
            scopes.Released+=Release;network.Ticked+=Reconcile;
        }
        internal void Attach()
        {
            current=this;AttachBattle();
            ModHookRegistry.AddAfter("GameEntryUI.CheckCareer",ObserveChoice);
            ModHookRegistry.AddBefore("GameServer.StartRole",StartRoles);
            ModHookRegistry.AddBefore("GameServer.ReceiveRoleTable",SanitizeUploadedRole);
            ModHookRegistry.AddAfter("GameServer.ReceiveRoleTable",ReceivedRole);
        }
        private static string Hash(params string[] values)=>AtomicFileStore.Key(JsonConvert.SerializeObject(values));
        private static bool Key(string? id)=>!string.IsNullOrWhiteSpace(id)&&id!.Length<=180&&!id.Any(char.IsControl);
        private static string RunId(SaveInfo save)=>Hash(save.Name,save.CreatedTime??"");
        private static string Storage(string player)=>Chosen+"/"+AtomicFileStore.Key(player);
        private static bool FromTable(string partner,out string blessing)
        {
            blessing="";
            if(!Key(partner)||Singleton<GameConfigManager>.Instance==null)return false;
            var row=Singleton<GameConfigManager>.Instance.GetTable(DataType.Partner).Getlines().FirstOrDefault(x=>x.TryGetValue("Id",out var id)&&id==partner);
            if(row==null||!row.TryGetValue("Bless",out var resolved)||!Key(resolved))return false;
            blessing=resolved;return true;
        }
        private static bool HasNativeBless(RoleTable role,string id)=>role.blessingConfigs!=null&&role.blessingConfigs.Any(x=>x?.data!=null&&x.data.TryGetValue("Id",out var actual)&&actual==id);
        private static void ObserveChoice(ModHookContext context)
        {
            var service=current;var role=RoleTable.Instance;var partner=GameEntryUI.partner;
            if(service==null||role?.SpecialVarMap==null||!Key(role.Id)||partner?.data==null||!partner.data.TryGetValue("Id",out var id))return;
            try
            {
                if(!FromTable(id,out var blessing)||!partner.data.TryGetValue("Bless",out var native)||native!=blessing||!HasNativeBless(role,blessing))return;
                var save=GameEntryUI.selectedSave??GameSaveManager.GetNowSave();
                Selection? prior=null;
                if(role.SpecialVarMap.TryGetValue(Pending,out var old))prior=JsonConvert.DeserializeObject<Selection>(old);
                string run=save==null?"":RunId(save);
                var witnessed=new Selection{Player=role.Id,Partner=id,Bless=blessing,Run=run,Token=prior!=null&&prior.Run==run&&prior.Player==role.Id&&prior.Partner==id&&prior.Bless==blessing&&Guid.TryParseExact(prior.Token,"N",out _)?prior.Token:Guid.NewGuid().ToString("N")};
                role.SpecialVarMap[Pending]=JsonConvert.SerializeObject(witnessed);
                service.ObserveTrainingDeparture("preparation",witnessed.Token,witnessed.Player);
            }
            catch(Exception e){Diag.For(service.log, "familiar.choice-unavailable")?.Write(("player", role.Id), ("reason", e.GetBaseException()));}
        }
        private static void StartRoles(ModHookContext c)
        {
            var service=current;
            if(service==null||!Mirror.NetworkServer.active||c.Arguments.Length!=1||c.Arguments[0] is not Dictionary<string,RoleTable> roles)return;
            var save=GameSaveManager.GetNowSave();
            if(save?.GameVars==null||!ReferenceEquals(save.roleTable,roles))return;
            foreach(var pair in roles.ToArray())
            {
                if(pair.Value?.Id!=pair.Key||!Key(pair.Key))continue;
                try{service.Freeze(save,pair.Value,true);}catch(Exception e){Diag.For(service.log, "familiar.choice-unavailable")?.Write(("player", pair.Key), ("reason", e.GetBaseException()));}
            }
        }
        private static void ReceivedRole(ModHookContext c)
        {
            var service=current;var save=GameSaveManager.GetNowSave();
            if(service==null||!Mirror.NetworkServer.active||c.Target is not GameServer server||c.Arguments.Length!=1||c.Arguments[0] is not RoleTable request||
                save?.roleTable==null||!save.roleTable.TryGetValue(request.Id,out var native)||!server.RoleTables.TryGetValue(request.Id,out var observed)||!ReferenceEquals(native,observed))return;
            try{service.Freeze(save,native,false);}catch(Exception e){Diag.For(service.log, "familiar.choice-unavailable")?.Write(("player", request.Id), ("reason", e.GetBaseException()));}
        }
        private static void SanitizeUploadedRole(ModHookContext c)
        {
            var service=current;var save=GameSaveManager.GetNowSave();
            if(service==null||!Mirror.NetworkServer.active||save?.roleTable==null||c.Target is not GameServer server||
                c.Arguments.Length!=1||c.Arguments[0] is not RoleTable sender||!Key(sender.Id)||!save.roleTable.ContainsKey(sender.Id)||
                !server.LobbyInfo.AddedPlayers.Any(p=>p.Id==sender.Id))return;
            // ReceiveRoleTable can synchronously run CollectRoleTables(GameSaveManager.Save). Strip a proven old marker before it can enter that file.
            try{if(service.Stored(save,sender.Id) is Selection settled)CleanConfirmedRole(sender,settled);}
            catch(Exception e){service.Report(sender.Id,e.GetBaseException().Message);}
        }
        private static void CleanConfirmedRole(RoleTable role,Selection s)
        {
            if(!s.Placeholder||role.Id!=s.Player||role.blessingConfigs==null||role.ExtraordinaryBlessings==null)return;
            foreach(var data in role.blessingConfigs.Where(d=>d?.data!=null&&d.data.TryGetValue("Id",out var id)&&id==s.Bless).ToArray())
                role.blessingConfigs.Remove(data);
            for(int i=role.ExtraordinaryBlessings.Count-1;i>=0;i--)
                if(role.ExtraordinaryBlessings[i]==s.Bless)role.ExtraordinaryBlessings.RemoveAt(i);
        }
        private Selection? Stored(SaveInfo save,string player)
        {
            if(!save.GameVars.TryGetValue(Storage(player),out var raw))return null;
            var s=JsonConvert.DeserializeObject<Selection>(raw);string run=RunId(save);
            if(s==null||s.Schema!=1||s.Player!=player||s.Run!=run||!Key(s.Partner)||!Key(s.Bless)||s.Operation!=Hash("familiar",run,player,s.Partner,s.Bless))
                throw new FormatException("The original familiar selection is incomplete.");
            return s;
        }
        private Selection? FindSource(SaveInfo save,RoleTable role,bool allowLegacy)
        {
            string? id=null;string token="";string run=RunId(save);
            // A mode which owns the start slot writes its actual choice to the native role. Its replacement takes precedence over the lobby preview.
            if(role.SpecialVarMap.TryGetValue(ModeChoice,out var prepared)&&prepared==ConfirmedModeChoice?.Invoke(role.Id))id=prepared;
            else if(role.SpecialVarMap.TryGetValue(Pending,out var raw))
            {
                var local=JsonConvert.DeserializeObject<Selection>(raw);
                if(local==null||local.Schema!=1||local.Player!=role.Id||!Guid.TryParseExact(local.Token,"N",out _)||!FromTable(local.Partner,out var b)||b!=local.Bless||!HasNativeBless(role,b))
                    throw new FormatException("The original native preparation belongs to a different role or adventure.");
                if(role.Id==scopes.LocalPlayer.Id){if(local.Run.Length>0&&local.Run!=run)return null;}
                else
                {
                    var room=network.CurrentMembership;
                    if(!room.Connected||!room.IsHost||!room.Members.Contains(role.Id)||
                        !witnesses.TryGetValue((room.RoomId,room.Generation,role.Id),out var actual)||actual.Token!=local.Token||actual.Partner!=local.Partner||actual.Bless!=b)return null;
                }
                id=local.Partner;token=local.Token;
            }
            if(id==null)
            {
                if(!allowLegacy)return null;
                // Old data has one run-wide key. It carries authority only in a proven one-person adventure.
                var membership=network.CurrentMembership;
                var lobby=GameServer.Instance?.LobbyInfo;
                if(save.roleTable.Count==1&&(!membership.Connected||membership.Members.Count==1)&&
                    lobby!=null&&lobby.AddedPlayers.Count==1&&lobby.AddedPlayers[0].Id==role.Id)
                {
                    var legacy=declarations.Values.Where(x=>x.Spec.LegacyRunKey!=null&&save.GameVars.TryGetValue(x.Spec.LegacyRunKey,out var selected)&&selected==x.Spec.Partner).ToArray();
                    if(legacy.Length==1)id=legacy[0].Spec.Partner;
                }
                if(id==null)
                {
                    var partners=Singleton<GameConfigManager>.Instance.GetTable(DataType.Partner).Getlines();
                    var matches=declarations.Values.Where(e=>e.Spec.Placeholder&&HasNativeBless(role,e.Spec.Blessing)&&
                        partners.Count(row=>row.TryGetValue("Bless",out var id)&&id==e.Spec.Blessing)==1).ToArray();
                    if(matches.Length!=1)return null;
                    id=matches[0].Spec.Partner;
                }
            }
            if(!FromTable(id,out var blessing))throw new InvalidOperationException("The selected native Partner row is unavailable: "+id);
            var rule=declarations.Values.FirstOrDefault(r=>r.Spec.Partner==id);
            if(rule!=null&&rule.Spec.Blessing!=blessing)throw new InvalidOperationException("The original Partner.Bless differs from its registered source.");
            return new Selection{Player=role.Id,Partner=id,Bless=blessing,Run=run,Token=token,Placeholder=rule?.Spec.Placeholder==true,Operation=Hash("familiar",run,role.Id,id,blessing)};
        }
        private void Freeze(SaveInfo save,RoleTable role,bool allowLegacy)
        {
            var stored=Stored(save,role.Id);var origin=stored??FindSource(save,role,allowLegacy);
            if(origin==null)return;
            string key=Storage(role.Id);
            var held=role.blessingConfigs.Select((data,index)=>(data,index)).Where(p=>origin.Placeholder&&
                p.data?.data!=null&&p.data.data.TryGetValue("Id",out var id)&&id==origin.Bless).ToArray();
            var extras=role.ExtraordinaryBlessings.Select((id,index)=>(id,index)).Where(p=>origin.Placeholder&&p.id==origin.Bless).ToArray();
            bool firstTraining=origin.Training==null&&trainingStore!=null;
            if(stored!=null&&!firstTraining&&held.Length==0&&extras.Length==0)return;
            string? previous=save.GameVars.TryGetValue(key,out var oldRaw)?oldRaw:null;
            try
            {
                if(firstTraining){origin.Training=trainingPlans.ToDictionary(k=>k.Key,k=>k.Value.Catalog.Signature,StringComparer.Ordinal);origin.TrainingRestored=stored!=null;}
                if(stored==null||firstTraining)save.GameVars[key]=JsonConvert.SerializeObject(origin);
                foreach(var entry in held.Reverse())role.blessingConfigs.RemoveAt(entry.index);
                foreach(var entry in extras.Reverse())role.ExtraordinaryBlessings.RemoveAt(entry.index);
                NativeAdventureSave.Write(save);
            }
            catch
            {
                if(previous==null)save.GameVars.Remove(key);else save.GameVars[key]=previous;
                foreach(var entry in held)if(!role.blessingConfigs.Contains(entry.data))role.blessingConfigs.Insert(Math.Min(entry.index,role.blessingConfigs.Count),entry.data);
                foreach(var entry in extras)if(role.ExtraordinaryBlessings.Count(x=>x==entry.id)<extras.Length)role.ExtraordinaryBlessings.Insert(Math.Min(entry.index,role.ExtraordinaryBlessings.Count),entry.id);
                throw;
            }
            Diag.For(log, "familiar.selected")?.Write(("player", role.Id), ("source", origin.Partner), ("operation", origin.Operation));
            network.ProjectionsChanged();
        }
        private IReadOnlyDictionary<string,string> Publish(ScopeRef scope,string member)
        {
            var rows=new Dictionary<string,string>();var room=network.CurrentMembership;
            if(scope.Kind!=ScopeKind.Adventure||!room.IsHost||!scopes.IsLive(scope))return rows;
            try
            {
                var save=GameSaveManager.GetNowSave();
                if(save?.roleTable?.ContainsKey(member)==true&&Stored(save,member) is Selection s)
                    rows["own"]=JsonConvert.SerializeObject(new Projection{Room=room.RoomId,Generation=room.Generation,Choice=s});
            }
            catch(Exception e){Diag.For(log, "familiar.projection-unavailable")?.Write(("player", member), ("reason", e.GetBaseException()));}
            return rows;
        }
        private void Receive(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            var room=network.CurrentMembership;
            if(scope.Kind!=ScopeKind.Adventure||room.IsHost||!room.Connected||!delta.TryGetValue("own",out var raw))return;
            if(raw==null){received.Remove(scope);return;}
            var p=JsonConvert.DeserializeObject<Projection>(raw);var s=p?.Choice;
            if(p==null||s==null||p.Room!=room.RoomId||p.Generation!=room.Generation||s.Schema!=1||s.Player!=room.LocalMember||
                !Key(s.Partner)||!Key(s.Bless)||s.Operation!=Hash("familiar",s.Run,s.Player,s.Partner,s.Bless))return;
            received[scope]=p;
            ReconcileLocal(scope,p);
        }
        private void ReconcileLocal(ScopeRef adventure,Projection projectionState)
        {
            var role=RoleTable.Instance;var m=network.CurrentMembership;var s=projectionState.Choice;
            if(!scopes.IsLive(adventure)||!m.Connected||m.IsHost||projectionState.Room!=m.RoomId||projectionState.Generation!=m.Generation||
                role?.Id!=m.LocalMember||s.Player!=role.Id)return;
            // The owner can receive an old native RoleTable a second time after the host projection. Checking the current object also covers this replacement.
            CleanConfirmedRole(role,s);
        }
        private Result<FamiliarChoice> Read(SessionAccess access,ScopeRef scope)
        {
            var ok=access.CheckRead(scope);if(!ok.IsSuccess)return Result<FamiliarChoice>.Failure(ok.Error);
            if(scope.Kind!=ScopeKind.Adventure||!access.HasLocalPlayer)return Result<FamiliarChoice>.Failure(CoreErrorCode.ScopeClosed,"The original adventure is unavailable.");
            try
            {
                var room=network.CurrentMembership;
                Selection? choice=null;
                if(Mirror.NetworkServer.active&&access.IsAuthority)
                {
                    var save=GameSaveManager.GetNowSave();if(save?.roleTable?.ContainsKey(access.LocalPlayer.Id)==true)choice=Stored(save,access.LocalPlayer.Id);
                }
                else if(room.Connected&&received.TryGetValue(scope,out var p)&&p.Room==room.RoomId&&p.Generation==room.Generation&&p.Choice.Player==access.LocalPlayer.Id)choice=p.Choice;
                if(choice==null)return Result<FamiliarChoice>.Failure(CoreErrorCode.SourceUnavailable,"This original player has no verified familiar selection.");
                bool available=FromTable(choice.Partner,out var bless)&&bless==choice.Bless;
                return Result<FamiliarChoice>.Success(new FamiliarChoice(choice.Partner,choice.Bless,access.LocalPlayer,available,choice.Operation));
            }
            catch(Exception e){return Result<FamiliarChoice>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        internal IFamiliarSelectionApi Bind(SessionAccess access)=>new Bound(this,access);
        private sealed class Bound:IFamiliarSelectionApi
        {
            private readonly FamiliarSelectionService host;private readonly SessionAccess owner;
            internal Bound(FamiliarSelectionService host,SessionAccess owner){this.host=host;this.owner=owner;}
            public Result<Revision> Register(FamiliarSpecies s)=>host.Save(owner,s,null);
            public Result<Revision> Update(FamiliarSpecies s,Revision expected)=>host.Save(owner,s,expected);
            public Result<FamiliarChoice> GetOwnChoice(ScopeRef adventure)=>host.Read(owner,adventure);
            public Result<Unit> Withdraw(string id,Revision expected)
            {
                var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
                string k=owner.Provider.Value+"/"+id;
                if(!host.declarations.TryGetValue(k,out var entry))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unknown familiar declaration.");
                if(entry.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The familiar changed.");
                host.declarations.Remove(k);return Result<Unit>.Success(Unit.Value);
            }
        }
        private Result<Revision> Save(SessionAccess owner,FamiliarSpecies s,Revision? expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
            if(s==null||!Key(s.Id)||!Key(s.Partner)||!s.Partner.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)||
                s.ArchivePlan!=null&&(!Key(s.ArchivePlan)||!TrainingCatalog.Name(s.ArchiveName))||!Key(s.Blessing)||s.Placeholder&&!s.Blessing.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)||
                s.LegacyRunKey!=null&&(!Key(s.LegacyRunKey)||!s.LegacyRunKey.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Invalid source, Partner, Bless or legacy key.");
            string key=owner.Provider.Value+"/"+s.Id;
            declarations.TryGetValue(key,out var old);
            if(expected.HasValue&&(old==null||old.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The familiar declaration changed.");
            if(declarations.Any(p=>p.Key!=key&&(p.Value.Spec.Partner==s.Partner||s.Placeholder&&p.Value.Spec.Blessing==s.Blessing)))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"The same native Partner or placeholder already has an owner.");
            bool same=old!=null&&old.Spec.Partner==s.Partner&&old.Spec.Blessing==s.Blessing&&old.Spec.Placeholder==s.Placeholder&&old.Spec.LegacyRunKey==s.LegacyRunKey&&old.Spec.ArchivePlan==s.ArchivePlan&&old.Spec.ArchiveName==s.ArchiveName;
            if(old!=null&&!same&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"The existing familiar declaration differs.");
            if(!same)declarations[key]=old=new Entry{Provider=owner.Provider.Value,Spec=s,Revision=++revision};
            var entry=old!;
            if(entry.Owners.Add(owner))owner.OnClose(()=>{entry.Owners.Remove(owner);if(entry.Owners.Count==0&&declarations.TryGetValue(key,out var active)&&ReferenceEquals(entry,active))declarations.Remove(key);});
            return Result<Revision>.Success(new Revision(entry.Revision));
        }
        private void Release(ScopeRef scope){received.Remove(scope);if(scope.Kind==ScopeKind.Adventure)ticket=null;}
        public void Dispose(){DisposeTraining();DisposeBattle();if(ReferenceEquals(current,this))current=null;scopes.Released-=Release;network.Ticked-=Reconcile;projection.Dispose();host.Close();received.Clear();witnesses.Clear();declarations.Clear();}
    }
}
