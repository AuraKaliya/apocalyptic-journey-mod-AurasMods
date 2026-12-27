using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService:IDisposable
{
    internal readonly TacticalBook Knowledge=new();
    private readonly string root;
    private readonly ScopeCatalog scopes;
    private readonly Func<PublishedFile?> package;
    private readonly SimulationService simulations;
    private SessionAccess? tools;
    private ISimulationApi? local;
    private string profile="";
    private TacticalOptions? options;
    private ProjectionOptions? projection;
    private object adviceEditor=new(),seatEditor=new();
    private TacticalProfiles.Document? document;
    private void WriteSettings(TacticalOptions? advisor,ProjectionOptions? seat)
    {
        var saved=new TacticalProfiles.Document{
            Advisor=advisor==null?document!.Advisor:JToken.FromObject(advisor),
            Projection=seat==null?document!.Projection:JToken.FromObject(seat)};
        TacticalProfiles.Write(SettingsFile,saved);
        document=saved;
    }
    private Encounter? current;
    private event Action? changed;
    internal TacticalService(string dataRoot,ScopeCatalog scopes,SimulationService simulations,Func<PublishedFile?> package)
    {
        root=AtomicFileStore.Resolve(dataRoot,"Tactics");this.scopes=scopes;
        Knowledge.CacheRoot=AtomicFileStore.Resolve(dataRoot,"Cache/Knowledge");
        Knowledge.BooksChanged=InvalidateBooks;
        Knowledge.ProjectionChanged=()=>{seatEditor=new object();if(probe?.Seat==true)CancelProbe();current?.InvalidateProjection();changed?.Invoke();};
        this.simulations=simulations;this.package=package;scopes.Released+=Release;
    }
    internal ITacticalApi Bind(SessionAccess access)
    {
        if(access.ToolRuntime())
        {
            tools=access;
            local=simulations.Bind(access);
            access.OnClose(()=>{if(tools==access){Reset();tools=null;local=null;}});
        }
        return new Bound(this,access);
    }
    private void Release(ScopeRef scope)
    {
        if(current?.Battle.Equals(scope)==true)EndScene();
        if(journal?.Adventure.Equals(scope)==true)journal=null;
    }
    private void Reset(){ResetLibrary();CancelProbe();current?.Dispose();current=null;journal=null;profile="";document=null;options=null;projection=null;adviceEditor=new object();seatEditor=new object();}
    public void Dispose(){Reset();scopes.Released-=Release;changed=null;}
    private string SettingsFile=>AtomicFileStore.Resolve(root,AtomicFileStore.Key(profile)+".json");
    private string SharedPlan=>AtomicFileStore.Resolve(root,"Exchange/Plan.json");
    private TacticalOptions? Settings()
    {
        if(tools?.IsActive!=true||!tools.HasLocalPlayer)return null;
        if(profile==tools.LocalPlayer.Id)return options;
        Reset();profile=tools.LocalPlayer.Id;
        try
        {
            document=TacticalProfiles.Read(SettingsFile);
            options=TacticalProfiles.Section<TacticalOptions>(document.Advisor);
            projection=TacticalProfiles.Section<ProjectionOptions>(document.Projection);
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException){}
        return options;
    }
    private Dictionary<string,string> CareerNames()
    {
        var names=new Dictionary<string,string>(StringComparer.Ordinal);
        if(simulations.HasNativeSource&&GameConfigManager.Instance is {} game)
            foreach(var row in game.AllowedRows(DataType.Career))
                if(row.Localize("Name") is {Length:>0} name)names[row["Id"]]=name;
        return names;
    }
    private Encounter Scene(ScopeRef battle)
    {
        if(current==null||!current.Battle.Equals(battle))
        {
            EndScene();
            if(journal==null||!scopes.Contains(journal.Adventure,battle))
            {
                var parent=scopes.OfKind(ScopeKind.Adventure).Where(a=>scopes.Contains(a,battle)).Select(a=>(ScopeRef?)a).FirstOrDefault();
                journal=new Journal(parent??battle);
            }
            current=new Encounter(battle);SetTrace(current);
        }
        return current;
    }
    private sealed partial class Bound:ITacticalApi,IKnowledgeWorkshop
    {
        private readonly TacticalService service;
        private readonly SessionAccess access;
        private readonly ISimulationApi simulations;
        internal Bound(TacticalService service,SessionAccess access)
        {this.service=service;this.access=access;simulations=service.local!;}
        private Result<Unit> Check(ScopeRef? battle=null,bool write=false,bool account=true)
        {
            var ready=write?access.CheckWrite(battle??access.Runtime):access.CheckRead(battle??access.Runtime);
            if(!ready.IsSuccess)return ready;
            if(service.tools!=access||battle.HasValue&&battle.Value.Kind!=ScopeKind.Battle)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"需要本机战术工具和有效的战斗权限。");
            if(account&&service.Settings()==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,
                access.HasLocalPlayer?"无法读取战术方案，已保留原文件。":"请先载入本人档案。");
            return ready;
        }
        public Result<IReadOnlyDictionary<string,string>> Careers()
        {
            var ok=Check(account:false);
            return ok.IsSuccess?Result<IReadOnlyDictionary<string,string>>.Success(service.CareerNames()):
                Result<IReadOnlyDictionary<string,string>>.Failure(ok.Error);
        }
        public Result<TacticalOptions> Load()
        {
            var ok=Check();if(!ok.IsSuccess)return Result<TacticalOptions>.Failure(ok.Error);
            var item=TacticalProfiles.Copy(service.options!);item.Editor=service.adviceEditor;
            return Result<TacticalOptions>.Success(item);
        }
        public string ProjectionProvider=>ProjectionAvailable?service.Knowledge.ProjectionProvider:"";
        public bool ProjectionAvailable=>Check(account:false).IsSuccess&&service.Knowledge.HasProjection;
        private Result<Unit> CheckSeat(ScopeRef? scope=null,bool write=false)
        {
            var ok=Check(scope,write,account:false);if(!ok.IsSuccess)return ok;
            if(!access.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
            service.Settings();
            if(service.projection==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法读取投影配置，已保留原文件。");
            return service.Knowledge.HasProjection?ok:Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"投影来源已退出。");
        }
        public Result<ProjectionOptions> LoadProjection()
        {
            var ok=CheckSeat();
            if(!ok.IsSuccess)return Result<ProjectionOptions>.Failure(ok.Error);
            var item=TacticalProfiles.Copy(service.projection!);item.Editor=service.seatEditor;
            return Result<ProjectionOptions>.Success(item);
        }
        public Result<TacticalPlan> ProjectionTemporary(ScopeRef battle)
        {
            var ok=CheckSeat(battle);
            return ok.IsSuccess?Result<TacticalPlan>.Success(TacticalProfiles.Copy(service.Scene(battle).AutoTemporary)):Result<TacticalPlan>.Failure(ok.Error);
        }
        public Result<string> ProjectionStatus(ScopeRef battle)
        {
            var ok=CheckSeat(battle);if(!ok.IsSuccess)return Result<string>.Failure(ok.Error);
            var scene=service.Scene(battle);var cfg=service.projection!;
            string state=!cfg.Projection?"沿用默认自动战斗":!service.scopes.IsAuthority?"客机缺少投影牌组，沿用默认自动战斗":
                scene.Projection.Length==0?"等待本人投影行动":scene.Projection;
            var usage=scene.Auto.Usage.Read();
            return Result<string>.Success(scene.AutoCount==0&&(!cfg.Projection||cfg.Mode==TacticalMode.Offline||cfg.AutoModel<0)?state:
                $"{state} · 本场模型调用 {scene.AutoCount}/{cfg.AutomaticLimit} · 已回报 {usage.Used} 词元 · 出站 {usage.Sent} 次 · 用量未确认 {usage.Unknown} 次");
        }
        public Result<Unit> ApplyProjection(ProjectionOptions draft,ScopeRef? battle=null,TacticalPlan? temporary=null,bool cancelAnalysis=false)=>
            Persist(draft,battle,temporary,true,cancelAnalysis);
        public Result<Unit> Apply(TacticalOptions draft,ScopeRef? battle=null,TacticalPlan? temporary=null,bool cancelAnalysis=false)=>
            Persist(draft,battle,temporary,false,cancelAnalysis);
        private Result<Unit> Persist(TacticalSetup draft,ScopeRef? battle,TacticalPlan? temporary,bool seat,bool cancelAnalysis)
        {
            var ok=seat?CheckSeat(battle,true):Check(battle,write:true);if(!ok.IsSuccess)return ok;
            if(battle.HasValue!=(temporary!=null)||temporary!=null&&!TacticalProfiles.Valid(temporary))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请检查本场临时原则。");
            if(draft==null||!TacticalProfiles.Valid(draft))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请检查方案名称、条件、模型地址和用量上限。");
            if(!seat&&(draft.Plans.Any(p=>p.Rules.Any(r=>r.When.RequiresHistory()))||temporary?.Rules.Any(r=>r.When.RequiresHistory())==true))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请移除依赖上次自动行动的条件。");
            var advisor=service.options!;var auto=service.projection!;
            if(!ReferenceEquals(draft.Editor,seat?service.seatEditor:service.adviceEditor)||draft.Revision!=(seat?auto.Revision:advisor.Revision))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"方案已更新，请重新打开。");
            // Confirmation must not depend on obtaining a fresh hand snapshot during a game transition.
            if(!seat&&!cancelAnalysis&&service.current is {} active)
            {
                if(active.Advice.Pending!=null)
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"应用会停止分析，已发送的请求仍可能计费。继续应用吗？");
            }
            if(seat&&!cancelAnalysis&&service.current?.Auto.Pending!=null)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"投影正在分析。现在应用会停止分析，本次行动按本地规则决定。已发送的请求仍可能计费。");
            if(seat){auto=TacticalProfiles.Copy((ProjectionOptions)draft);auto.Revision++;}
            else
            {
                advisor=TacticalProfiles.Copy((TacticalOptions)draft);advisor.Revision++;
                if(advisor.Libraries.Any(c=>c.Key.StartsWith("Personal/",StringComparison.Ordinal)))
                {
                    var installed=service.Shelf().Where(v=>v.Personal).ToDictionary(v=>v.Key);
                    advisor.Libraries.RemoveAll(c=>c.Key.StartsWith("Personal/",StringComparison.Ordinal)&&
                        (!installed.TryGetValue(c.Key,out var v)||v.Edition!=c.Edition));
                }
            }
            var scenePlan=temporary==null?null:TacticalProfiles.Copy(temporary);
            try
            {
                service.WriteSettings(advisor,auto);
                service.options=advisor;service.projection=auto;
                if(battle is {} b&&scenePlan!=null)
                {
                    var scene=service.Scene(b);
                    if(seat)scene.AutoTemporary=scenePlan;else scene.Temporary=scenePlan;
                }
                if(seat)service.current?.InvalidateProjection();
                else if(service.current is {} encounter){encounter.EndDeck();encounter.InvalidateAdvice();service.SetTrace(encounter);}
                return ok;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
            {return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"战术方案保存失败，请检查存储空间及写入权限。");}
        }
        public Result<Unit> SetTemporary(ScopeRef battle,TacticalPlan temporary)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            if(!TacticalProfiles.Valid(temporary)||temporary.Rules.Any(r=>r.When.RequiresHistory()))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请检查临时规则。");
            var scene=service.Scene(battle);
            if(scene.Advice.Pending!=null)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先处理当前分析。");
            scene.Temporary=TacticalProfiles.Copy(temporary);scene.InvalidateAdvice();return ok;
        }
        public Result<TacticalPlan> Temporary(ScopeRef battle)
        {
            var ok=Check(battle);
            return ok.IsSuccess?Result<TacticalPlan>.Success(TacticalProfiles.Copy(service.Scene(battle).Temporary)):Result<TacticalPlan>.Failure(ok.Error);
        }
        public Result<TacticalReport> Inspect(ScopeRef battle,bool deep=false)
        {
            var ok=Check(battle);if(!ok.IsSuccess)return Result<TacticalReport>.Failure(ok.Error);
            return service.Inspect(simulations,battle,deep);
        }
        public Result<Unit> Ask(ScopeRef battle,string text,bool deep=false,string stateKey="")
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            return service.Ask(simulations,battle,text,deep,stateKey);
        }
        public Result<Unit> Cancel(ScopeRef battle,bool clear)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            var scene=service.Scene(battle);
            scene.CancelAdvice();
            if(clear)scene.Clear();
            return ok;
        }
        public Result<IDisposable> Observe(Action listener)
        {
            var ok=Check(account:false);if(!ok.IsSuccess)return Result<IDisposable>.Failure(ok.Error);
            service.changed+=listener;
            // A newly attached HUD needs its initial report even on a stable board.
            if(service.current!=null)service.current.Notified=default;
            var watch=new ReleaseAction(()=>service.changed-=listener);
            access.OnClose(watch.Dispose);return Result<IDisposable>.Success(watch);
        }
        public Result<Unit> Export(TacticalPlan plan)
        {
            var ok=Check(write:true,account:false);if(!ok.IsSuccess)return ok;
            if(!access.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
            if(!TacticalProfiles.Valid(plan))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"无法导出无效方案。");
            try{TacticalProfiles.Write(service.SharedPlan,plan);return ok;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
            {return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"写入分享文件失败。");}
        }
        public Result<TacticalPlan> Import()
        {
            var ok=Check(account:false);if(!ok.IsSuccess)return Result<TacticalPlan>.Failure(ok.Error);
            if(!access.HasLocalPlayer)return Result<TacticalPlan>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
            try
            {
                var plan=TacticalProfiles.Load<TacticalPlan>(service.SharedPlan);
                if(TacticalProfiles.Valid(plan))return Result<TacticalPlan>.Success(plan);
            }
            catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException){}
            return Result<TacticalPlan>.Failure(CoreErrorCode.InvalidInput,"未找到有效的分享方案。");
        }
    }
}
