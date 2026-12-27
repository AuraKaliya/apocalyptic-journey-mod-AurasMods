#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        internal Presentation.Media.MediaService? RouteMedia;
        internal const string Marker="Aura.Core.Mode";
        internal static readonly string[] Bases={"Normal","Teach","Slot","Sublimation"};
        private readonly ScopeCatalog scopes;
        private readonly RegistrationRegistry registry;
        private readonly OperationCoordinator operations;
        private readonly SessionAccess host;
        private readonly IOperationApi commands;
        internal readonly Action<string> Log;
        internal readonly string FinaleRoot;
        internal string CurrentSave=>Save;
        internal ScopeRef? EncounterBattle=>LiveScope(ScopeKind.Battle);
        internal SessionAccess HostAccess=>host;
        internal Result<IReadOnlyList<ModePlan>> ListHost()=>List(host,ActiveScope);
        private long identityRevision=-1;
        private ScopeRef? identityScope;
        private IReadOnlyList<ModePlan> identityPlans=Array.Empty<ModePlan>();
        internal IReadOnlyList<ModePlan> SaveIdentityPlans()
        {
            var scope=ActiveScope;long revision=registry.CatalogRevision;
            if(identityRevision==revision&&identityScope.Equals(scope))return identityPlans;
            var list=List(host,scope);
            if(!list.IsSuccess)return Array.Empty<ModePlan>();
            identityScope=scope;identityRevision=revision;return identityPlans=list.Value;
        }
        private readonly Dictionary<(string save,string owner),StartState> starts=new Dictionary<(string,string),StartState>();
        private readonly Dictionary<(string save,string mode),ModePlan> frozen=new Dictionary<(string,string),ModePlan>();
        private readonly Dictionary<(ScopeRef scope,string owner),StartResult> results=new Dictionary<(ScopeRef,string),StartResult>();
        internal Func<NativeModes.SaveIdentityResult>? CurrentMode;
        internal Func<string>? SaveIdentity;
        internal Func<StartSlot,string,bool>? IsDefinition;
        private NativeModes? native;
        private IAdventureModeApi? panelApi;
        internal AdventureModeService(ScopeCatalog scopes,RegistrationRegistry registrations,OperationCoordinator operations,SessionAccess host,string dataRoot,Action<string> log)
        {this.scopes=scopes;registry=registrations;this.operations=operations;this.host=host;FinaleRoot=dataRoot;Log=log;commands=operations.Bind(host);scopes.Changed+=ObserveModeScope;}
        internal IAdventureModeApi Bind(SessionAccess access)=>new Bound(this,access,registry.Bind(access));
        internal void AttachNative(GUI.ModeCards cards){native??=new NativeModes(this,cards);native.Attach();}
        internal void CloseScope(ScopeRef scope)
        {foreach(var k in results.Keys.Where(k=>k.scope.Equals(scope)).ToArray())results.Remove(k);
         if(scope.Kind==ScopeKind.Battle){native?.ReleaseEncounterListeners(scope);native?.ReleasePrivateCards(scope);native?.EndCardCracks(scope);native?.CloseCardHealth(scope);}
         ReleaseModeScope(scope);}
        internal void Close(){EndPanelWait();scopes.Changed-=ObserveModeScope;DetachExpeditionCards();native?.Detach();CloseNetwork();starts.Clear();frozen.Clear();prepared.Clear();results.Clear();}
        internal ScopeRef ActiveScope=>scopes.OfKind(ScopeKind.Adventure).LastOrDefault() is {Kind:ScopeKind.Adventure} adventure?adventure:
            scopes.OfKind(ScopeKind.Lobby).LastOrDefault() is {Kind:ScopeKind.Lobby} lobby?lobby:scopes.Root;
        private string Save=>IsRemote?(HasRemoteMode?replicaSave:""):SaveIdentity?.Invoke()??"";
        internal static bool Id(string? id)=>id!=null && id.Length>0 && id.Length<=96 && id.All(c=>c>='A'&&c<='Z'||c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'||c=='-');
        private static string NativeId(string provider,string id)=>"AuraMode."+provider+"."+id;
        internal static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        internal static Result<Unit> No(CoreErrorCode code,string why)=>Result<Unit>.Failure(code,why);
        // Both gameplay revisions and in-flight finale stamps exclude presentation.
        internal static Newtonsoft.Json.Linq.JObject GameplayFields(Newtonsoft.Json.Linq.JObject shape)
        {
            foreach(string key in new[]{nameof(ModeSpec.MenuOrder),nameof(ModeSpec.MenuTitle),nameof(ModeSpec.MenuDescription),nameof(ModeSpec.MapFeatures),nameof(ModeSpec.EvacuationIcon)})
                shape.Remove(key);
            if(shape[nameof(ModeSpec.Route)] is Newtonsoft.Json.Linq.JObject route)route.Remove(nameof(ModeRoute.ChapterNames));
            return shape;
        }
        private static long Version(object data)
        {
            if(data is ModeSpec m&&m.Route==null&&m.BattleRules==null&&m.Preparation==null&&m.Expedition==null)data=new{m.LocalId,m.Title,m.BaseMode,m.Sections,m.StartFields};
            string json=JsonConvert.SerializeObject(data);
            if(data is ModeSpec old)
            {
                var shape=GameplayFields(Newtonsoft.Json.Linq.JObject.Parse(json));
                if(old.BattleRules==null)shape.Remove(nameof(ModeSpec.BattleRules));
                if(old.Expedition==null)shape.Remove(nameof(ModeSpec.Expedition));
                json=shape.ToString(Formatting.None);
            }
            return Convert.ToInt64(AtomicFileStore.Key(json).Substring(0,15),16)+1;
        }
        private static Result<Unit> ValidateSpec(ModeSpec? m,string provider)
        {
            if(m==null || !Id(m.LocalId)||string.IsNullOrWhiteSpace(m.Title)||m.Title.Length>160||!Bases.Contains(m.BaseMode)||
                m.Sections.Count!=m.Sections.Select(s=>s?.Section).Distinct().Count()||m.StartFields.Count!=m.StartFields.Select(s=>s?.Slot).Distinct().Count())
                return No(CoreErrorCode.InvalidInput,"Invalid or duplicate mode, section or start-field identity.");
            if(m.MapFeatures.Any(f=>string.IsNullOrWhiteSpace(f)||f.Length>192||!f.Contains("/"))||
                m.EvacuationIcon.Length!=0&&!m.EvacuationIcon.StartsWith(provider+"/",StringComparison.Ordinal))
                return No(CoreErrorCode.InvalidInput,"地图功能须声明来源，撤离图标须归模式提供者。");
            var opening=m.Preparation;
            var stories=(m.Route?.Nodes??Array.Empty<FixedRouteNode>()).SelectMany(n=>new[]{n?.BeforeDialogue,n?.AfterDialogue}).Append(opening?.Story);
            foreach(var story in stories)
                if(story!=null&&(story.Pages==null||EndingDefinition.Pages(story.Pages) is not string[] pages ||
                    pages.Any(id=>!Id(id)||!id.StartsWith(provider+"_",StringComparison.Ordinal))))
                    return No(CoreErrorCode.InvalidInput,"整备或事件对白须指向本提供者的连续原生页。");
            if(opening!=null&&(opening.DeckSize<0||opening.DeckSize>128||opening.OriginPoints<0||opening.OriginPoints>10000||
                opening.BlessingsPerTier.Any(p=>p.Key<0||p.Key>99||p.Value<1||p.Value>128)||opening.BlessingsPerTier.Values.Sum(v=>(long)v)>128||
                opening.DeckSize>0&&m.StartFields.Any(f=>f?.Slot==StartSlot.Deck)||
                opening.AdditionalCardPacks.Count>64||opening.AdditionalCardPacks.Any(id=>!Id(id)||id==Workshop.WorkFormat.HistoryPack)||
                opening.ExcludedCardMarkers.Concat(opening.ExcludedBlessings).Any(s=>string.IsNullOrWhiteSpace(s)||s.Length>200)))
                return No(CoreErrorCode.InvalidInput,"整备配额、筛选标记或开局卡组所有权不一致。");
            foreach(var section in m.Sections)
                if(section==null || !Enum.IsDefined(typeof(ModeSection),section.Section)||!Enum.IsDefined(typeof(ModeBehavior),section.Behavior)||
                    (section.Behavior!=ModeBehavior.Inherit && section.Section!=ModeSection.Opening && !Id(section.Handler)))
                    return No(CoreErrorCode.InvalidInput,"The section needs a real handler for its modified or replaced branch.");
            foreach(var field in m.StartFields)
            {
                if(field==null||!Enum.IsDefined(typeof(StartSlot),field.Slot)||!Enum.IsDefined(typeof(ModeBehavior),field.Behavior)||
                    field.Behavior==ModeBehavior.Inherit || field.Options.Count>100 || field.Options.Count!=field.Options.Select(o=>o?.Id).Distinct().Count()||
                    field.DefaultOption!=null&&!field.Options.Any(o=>o.Id==field.DefaultOption) || field.DrawIfUnselected&&field.Options.All(o=>o.Weight==0) ||
                    field.Required&&field.Options.Count==0)
                    return No(CoreErrorCode.InvalidInput,"Missing, empty, or ambiguous start field "+field?.Slot+".");
                foreach(var o in field.Options)
                    if(o==null||!Id(o.Id)||o.Weight<0||o.Weight>1000000||o.Definitions.Count>150||o.Definitions.Any(d=>!Id(d))||
                        (field.Slot==StartSlot.Career||field.Slot==StartSlot.Familiar)&&o.Definitions.Count!=1)
                        return No(CoreErrorCode.InvalidInput,"Malformed option in "+field.Slot+".");
            }
            var map=ValidateExpedition(m);if(!map.IsSuccess)return map;
            var battle=ValidateBattleRules(m);return battle.IsSuccess?ModeRouteRules.Validate(m):battle;
        }
        private Result<IReadOnlyList<ModePlan>> List(SessionAccess access,ScopeRef scope)
        {
            var allowed=access.CheckRead(scope);if(!allowed.IsSuccess)return Result<IReadOnlyList<ModePlan>>.Failure(allowed.Error);
            var group=registry.Capture(scope,new OperationId(Guid.NewGuid().ToString("N")),new Revision(0),"Mode.Catalog").ResolveList(AdventureModePoints.Catalog);
            if(!group.IsSuccess)return Result<IReadOnlyList<ModePlan>>.Failure(group.Error);
            var plans=group.Value.Select(d=>new ModePlan(NativeId(d.Provider,d.Spec.LocalId),d.Provider,d.Spec,new Revision(Version(d.Spec)))).OrderBy(d=>d.ModeId,StringComparer.Ordinal).ToArray();
            return Result<IReadOnlyList<ModePlan>>.Success(plans);
        }
        internal ModePlan? Lookup(string mode)
        {var plans=List(host,ActiveScope);return plans.IsSuccess?plans.Value.FirstOrDefault(p=>p.ModeId==mode):null;}
        internal Result<ModePlan> Plan(SessionAccess access,ScopeRef scope)
        {
            var ready=access.CheckRead(scope);if(!ready.IsSuccess)return Result<ModePlan>.Failure(ready.Error);
            var identity=SelectedIdentity();
            string mode=identity.Mode;
            if(identity.Custom&&!identity.Certain)return Result<ModePlan>.Failure(CoreErrorCode.NeedsReconciliation,"存档的模式身份存在冲突。");
            if(!identity.External)
            {
                if(frozen.TryGetValue((Save,mode),out var selected))return Result<ModePlan>.Success(selected);
                if(identity.Custom)
                {
                    var registered=Lookup(mode);
                    return registered!=null?Result<ModePlan>.Success(registered):
                        Result<ModePlan>.Failure(CoreErrorCode.SourceUnavailable,"The save's mode provider is absent: "+mode);
                }
            }
            return Result<ModePlan>.Success(new ModePlan(mode,"Game",new ModeSpec(mode,mode,mode,Array.Empty<ModeSectionSpec>()),new Revision(1),identity.External));
        }
        // Selection menus can default to Normal. A live launcher needs a confirmed save
        // or the current host's projection, including the distinction from a custom Normal base.
        internal bool InWorldSimulation()
        {
            if(IsRemote)return HasRemoteMode&&replicaIdentity.FitsSlot("Normal");
            return native==null?SelectedIdentity().FitsSlot("Normal"):!Leaving&&native.SelectedMode()?.FitsSlot("Normal")==true;
        }
        private NativeModes.SaveIdentityResult SelectedIdentity()
        {
            if(IsRemote)return HasRemoteMode?replicaIdentity:NativeModes.SaveIdentityResult.FromMode("Normal");
            return CurrentMode?.Invoke()??NativeModes.SaveIdentityResult.FromMode("Normal");
        }
        private sealed class StartState
        {
            internal readonly Dictionary<StartSlot,string> Choices=new Dictionary<StartSlot,string>();
            internal long Revision=1;
            internal bool Locked;
            internal StartResult? Result;
        }
        private StartState State(OwnerRef owner)
        {var k=(Save,owner.Id);if(!starts.TryGetValue(k,out var state))starts.Add(k,state=new StartState());return state;}
        private Result<StartOptionSnapshot> Options(SessionAccess access,ScopeRef scope,OwnerRef subject)
        {
            var plan=Plan(access,scope);if(!plan.IsSuccess)return Result<StartOptionSnapshot>.Failure(plan.Error);
            if(scope.Kind!=ScopeKind.Lobby&&scope.Kind!=ScopeKind.Adventure)return Result<StartOptionSnapshot>.Failure(CoreErrorCode.InvalidInput,"Preparation belongs to the current room or adventure.");
            if(subject.Kind!=OwnerKind.Player||!subject.Equals(access.LocalPlayer)&&!access.IsAuthority)return Result<StartOptionSnapshot>.Failure(CoreErrorCode.NotAuthorized,"Another player owns these choices.");
            var state=State(subject);
            return Result<StartOptionSnapshot>.Success(new StartOptionSnapshot(scope,subject,plan.Value,new Revision(state.Revision),state.Choices,state.Locked));
        }
        private Result<Unit> Allowed(ModePlan plan,StartState state,Revision expected,StartSlot slot,string selected,bool controllable)
        {
            if(state.Locked)return No(CoreErrorCode.ScopeClosed,"The native start already consumed these fields.");
            if(state.Revision!=expected.Value)return No(CoreErrorCode.StaleRevision,"The player's preparation changed.");
            var f=plan.Spec.StartFields.FirstOrDefault(field=>field.Slot==slot);
            if(f==null||controllable&&!f.PlayerMayChoose)return No(CoreErrorCode.NotAuthorized,"The mode owns this start field.");
            var option=f.Options.FirstOrDefault(o=>o.Id==selected);
            if(option==null || option.Definitions.Any(id=>IsDefinition?.Invoke(slot,id)==false))return No(CoreErrorCode.SourceUnavailable,"The start option or its native definitions disappeared.");
            return Ok();
        }
        private Result<StepId> StageChoice(SessionAccess access,IStagingContext tx,OwnerRef subject,Revision expected,StartSlot slot,string value,bool remote,string? claimedPack=null)
        {
            if(tx==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing preparation transaction.");
            var can=operations.ValidateStaging(access,tx);if(!can.IsSuccess)return Result<StepId>.Failure(can.Error);
            if(!host.IsAuthority || !remote&&!subject.Equals(access.LocalPlayer))return Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"Only the host commits the authenticated player's preparation.");
            var snap=Options(access,tx.Scope,subject);if(!snap.IsSuccess)return Result<StepId>.Failure(snap.Error);
            var p=snap.Value.Mode;var st=State(subject);
            Result<Unit> Check()=>!AllowsTheme(p,slot,value,subject,claimedPack)?No(CoreErrorCode.SourceUnavailable,"原玩家未提供本次主题所需的已启用牌包。"):
                Allowed(p,st,expected,slot,value,access.Provider.Value!=p.Provider||remote);
            var valid=Check();if(!valid.IsSuccess)return Result<StepId>.Failure(valid.Error);
            return operations.StageMemory(access,tx,"mode/start/"+subject.Id+"/"+slot,Check,()=>{st.Choices[slot]=value;st.Revision++;},()=>transport?.ProjectionsChanged());
        }
        internal ModeDecision Decide(ModePlan p,ModeSection section,string method,string? type=null,string? id=null)
        {
            var spec=p.Section(section);if(spec.Behavior==ModeBehavior.Inherit)return new ModeDecision(true,type,id);
            if(spec.Handler==null)return new ModeDecision(true,type,id);
            var facts=new List<ModeDecision>();string source="ModeHandler."+p.Provider+"."+spec.Handler;
            var frame=registry.Capture(ActiveScope,new OperationId(Guid.NewGuid().ToString("N")),p.Revision,source);
            var result=frame.Transform(AdventureModePoints.Dispatch,()=>new ModeDispatch(p,section,method,type,id),
                (provider,error)=>Diag.For(Log, "mode.handler-rejected")?.Write(("provider", provider), ("reason", error.Message)),
                (provider,decision)=>{if(provider.Value==p.Provider&&decision!=null)facts.Add(decision);});
            if(!result.IsSuccess||facts.Count!=1)
            {Diag.For(Log, "mode.section-cancelled")?.Write(
                ("mode", p.ModeId), ("source", source), ("reason", (result.IsSuccess?"no unique live handler":result.Error.Message)));return new ModeDecision(false);}
            return facts[0];
        }
        // One player revision covers all start fields. A receipt may arrive before the member projection.
        private StartOptionSnapshot? pendingPanel;
        private IDisposable? panelWatch;
        private StartSlot pendingSlot;
        private void EndPanelWait()
        {
            pendingPanel=null;panelWatch?.Dispose();panelWatch=null;
        }
        internal StartSlot? PanelWait(StartOptionSnapshot snapshot)
        {
            if(pendingPanel==null)return null;
            if(!host.IsAuthority&&!snapshot.Locked&&snapshot.Scope.Equals(pendingPanel.Scope)&&
                snapshot.Player.Equals(pendingPanel.Player)&&snapshot.Mode.ModeId==pendingPanel.Mode.ModeId&&
                snapshot.Mode.Revision.Equals(pendingPanel.Mode.Revision)&&snapshot.Revision.Equals(pendingPanel.Revision))
                return pendingSlot;
            EndPanelWait();return null;
        }
        internal Result<Unit> SelectFromPanel(StartOptionSnapshot row,StartSlot slot,string id)
        {
            if(!row.Mode.Spec.StartFields.Any(f=>f.Slot==slot&&f.PlayerMayChoose))return No(CoreErrorCode.NotAuthorized,"This field belongs to the mode.");
            string intent="mode-choice-"+Guid.NewGuid().ToString("N");
            if(!host.IsAuthority)
            {
                if(pendingPanel!=null)return No(CoreErrorCode.Conflict,"请等待房主确认上一次选择。");
                if(transport==null)return No(CoreErrorCode.ScopeClosed,"房间已关闭。");
                panelApi??=Bind(host);var sent=panelApi.RequestStartChoice(row.Scope,row.Revision,slot,id,intent);
                if(!sent.IsSuccess)return Result<Unit>.Failure(sent.Error);
                pendingPanel=row;pendingSlot=slot;
                var observed=transport.Bind(host).ObserveNetworkResult(sent.Value,receipt=>{
                    if(!ReferenceEquals(row,pendingPanel)||receipt.Status is OperationStatus.Accepted or OperationStatus.Committed)return;
                    EndPanelWait();native?.PanelRejected();
                });
                if(!observed.IsSuccess){EndPanelWait();return Result<Unit>.Failure(observed.Error);}
                if(ReferenceEquals(pendingPanel,row))panelWatch=observed.Value;else observed.Value.Dispose();
                return Ok();
            }
            var begin=commands.BeginOperation(new OperationRequest(row.Scope,intent,row.Player,"Mode.StartChoice"));
            if(!begin.IsSuccess)return Result<Unit>.Failure(begin.Error);
            var tx=begin.Value.Transaction!;var staged=StageChoice(host,tx,row.Player,row.Revision,slot,id,false);
            if(!staged.IsSuccess){commands.Cancel(tx,CancelReason.PrerequisiteLost);return Result<Unit>.Failure(staged.Error);}
            var done=commands.Commit(tx);return done.IsSuccess&&done.Value.Status==OperationStatus.Committed?Ok():
                No(CoreErrorCode.Conflict,done.IsSuccess?done.Value.Reason:done.Error.Message);
        }
        internal Result<StartOptionSnapshot> LocalOptions()=>Options(host,ActiveScope,host.LocalPlayer);
        private sealed partial class Bound:IAdventureModeApi
        {
            private readonly AdventureModeService world;private readonly SessionAccess access;private readonly IRegistrationApi registry;
            internal Bound(AdventureModeService w,SessionAccess a,IRegistrationApi r){world=w;access=a;registry=r;}
            private Result<RegistrationHandle> Save(ScopeRef scope,ModeSpec spec,RegistrationHandle? old,Revision expected)
            {
                var permission=access.CheckContentControl();
                if(!permission.IsSuccess)return Result<RegistrationHandle>.Failure(permission.Error);
                var valid=ValidateSpec(spec,access.Provider.Value);if(!valid.IsSuccess)return Result<RegistrationHandle>.Failure(valid.Error);
                if(spec.Route!=null&&world.native!=null)
                {var resources=NativeModes.ValidateRouteFiles(spec.Route);if(!resources.IsSuccess)return Result<RegistrationHandle>.Failure(resources.Error);}
                var decl=new ContributionSpec("Mode."+spec.LocalId,scope,"Adventure.Mode","1");
                if(old!=null&&old.LocalId!=decl.LocalId)return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Update the original mode identity.");
                var value=new AdventureModePoints.Declaration(access.Provider.Value,spec);
                var result=old==null?registry.RegisterList(decl,AdventureModePoints.Catalog,value):registry.UpdateRegistration(old,expected,RegistrationDefinition.List(decl,AdventureModePoints.Catalog,value));
                if(result.IsSuccess)world.native?.RefreshModeMenu();return result;
            }
            public Result<RegistrationHandle> RegisterMode(ScopeRef scope,ModeSpec spec)=>Save(scope,spec,null,default);
            public Result<RegistrationHandle> UpdateMode(RegistrationHandle h,Revision expected,ModeSpec spec)=>h==null?Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Missing handle."):Save(h.Scope,spec,h,expected);
            public Result<Unit> UnregisterMode(RegistrationHandle h,Revision rev)
            {if(h==null||!h.LocalId.StartsWith("Mode.",StringComparison.Ordinal))return No(CoreErrorCode.InvalidInput,"Expected a mode handle.");
             var removed=registry.Unregister(h,rev);if(removed.IsSuccess)world.native?.RefreshModeMenu();return removed;}
            public Result<RegistrationHandle> RegisterModeHandler(ScopeRef s,string id,string version,Func<ModeDispatch,Result<ModeDecision>> handler)=>!Id(id)||handler==null?
                Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Missing named mode handler."):
                registry.RegisterHook(new HookDeclaration("ModeHandler."+id,s,id,version,new[]{"ModeHandler."+access.Provider.Value+"."+id}),AdventureModePoints.Dispatch,c=>handler(c.Snapshot));
            public Result<IReadOnlyList<ModePlan>> ListModes(ScopeRef s)=>world.List(access,s);
            public Result<ModePlan> GetModePlan(ScopeRef s)=>world.Plan(access,s);
            public Result<StartOptionSnapshot> GetStartOptions(ScopeRef s,OwnerRef p)=>world.Options(access,s,p);
            public Result<StepId> SetStartChoice(IStagingContext tx,OwnerRef p,Revision expected,StartSlot slot,string option)=>world.StageChoice(access,tx,p,expected,slot,option,false);
            public Result<StartResult> GetStartResult(ScopeRef s,OwnerRef p)
            {
                var allowed=world.Options(access,s,p);if(!allowed.IsSuccess)return Result<StartResult>.Failure(allowed.Error);
                return world.State(p).Result is { } row?Result<StartResult>.Success(row):Result<StartResult>.Failure(CoreErrorCode.SourceUnavailable,"The native start has not yet been confirmed.");
            }
        }
    }
}
