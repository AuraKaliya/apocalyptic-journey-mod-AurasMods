using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor:IDisposable
{
    private enum Page { Home,Plans,Models,Knowledge,Advice }
    private readonly ITacticalApi api;
    private readonly IViewApi views;
    private readonly IScopeLifecycle scopes;
    private readonly ScopeRef runtime;
    private readonly IGuiApi gui;
    private readonly PlayerWindowLifetime lifetime;
    private readonly Dictionary<string,Action<string?>> handlers=new();
    private IReadOnlyDictionary<string,string> careers=new Dictionary<string,string>();
    private readonly Dictionary<string,(string label,string value)> invalid=new();
    private (string text,Action accept)? confirmation;
    private readonly GuiPicker selectors=new();
    private bool limitsExpanded,promptExpanded;
    private string openChoice=>selectors.Trigger??"";
    private IDisposable? updates,chatLifetime;
    private ViewRegistration? advicePanel,projectionPanel,hud;
    private ViewRegistration? panel=>seat?projectionPanel:advicePanel;
    private GuiRegistration? entry,projectionEntry,workshopEntry;
    private bool provider,seat;
    private ScopeRef? battle;
    private OwnerRef owner;
    private TacticalSetup? edit;
    private TacticalOptions Draft=>(TacticalOptions)edit!;
    private ProjectionOptions Auto=>(ProjectionOptions)edit!;
    private TacticalSetup Library=>edit!;
    private int Binding
    {
        get=>seat?Auto.AutoPlan:Draft.AdvicePlan;
        set{if(seat)Auto.AutoPlan=value;else Draft.AdvicePlan=value;}
    }
    private TacticalPlan temporary=new(){Name="本场临时"};
    private TacticalReport? report;
    private int plan,model=-1,rule=-1,sequence;
    private bool manage,sharing,showForecast,showAlternatives,showHistory;
    private TacticalModel? newService;
    private IDisposable? connectionTest;
    private string connectionStatus="";
    private string liveState="";
    private bool deep,local,dirty,watchHud;
    private string status="",hint="",error="";
    private string question="";
    private Page page;

    internal TacticalAdvisor(ICoreSession session)
    {
        api=session.GetService<ITacticalApi>().Value;
        views=session.GetService<IViewApi>().Value;
        gui=((IGuiSource)views).Gui;
        scopes=session.GetService<IScopeLifecycle>().Value;
        runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        lifetime=new PlayerWindowLifetime(scopes,"TacticalAdvisor");
    }
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    internal Result<Unit> Register()
    {
        var detail=views.RegisterView(new ViewDefinition("TacticalAdvisor","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,G.DetailBounds),G.SettingsTheme,GuiWindowKind.Modal,"TacticBack"),
            ctx=>seat?Hidden():Render(ctx),Click);
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);advicePanel=detail.Value;
        var projection=views.RegisterView(new ViewDefinition("ProjectionStrategy","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,G.DetailBounds),G.SettingsTheme,GuiWindowKind.Modal,"TacticBack"),
            ctx=>seat&&api.ProjectionAvailable?Render(ctx):Hidden(),Click);
        if(!projection.IsSuccess)return Result<Unit>.Failure(projection.Error);projectionPanel=projection.Value;
        var button=views.RegisterView(new ViewDefinition("TacticalHint","1",ScopeKind.Battle,
            new MountSpec(ViewSurface.BattleHud,ViewRect.Fill),G.SettingsTheme,GuiWindowKind.Hud),
            Hint,ChatInput);
        if(!button.IsSuccess)return Result<Unit>.Failure(button.Error);hud=button.Value;
        var route=gui.Register(new GuiEntry("TacticalAdvisor","战术顾问",GuiArea.Settings,_=>{if(!seat)Close();},order:28,group:"妙妙工具"),
            _=>Open(FindBattle()),_=>scopes.HasLocalPlayer);
        if(!route.IsSuccess)return Result<Unit>.Failure(route.Error);entry=route.Value;
        var books=gui.Register(new GuiEntry("KnowledgeWorkshop","知识库工坊",GuiArea.Settings,_=>{if(inWorkshop)Close();},order:29,group:"妙妙工具"),
            _=>Open(FindBattle(),workshop:true),_=>scopes.HasLocalPlayer);
        if(!books.IsSuccess)return Result<Unit>.Failure(books.Error);
        workshopEntry=books.Value;
        provider=api.ProjectionAvailable;
        var extra=gui.Register(new GuiEntry("ProjectionStrategy","投影自动战斗",GuiArea.Settings,
            _=>{if(seat)Close();},order:45,group:"扩展工具"),_=>Open(FindBattle(),true),_=>scopes.HasLocalPlayer&&api.ProjectionAvailable);
        if(!extra.IsSuccess)return Result<Unit>.Failure(extra.Error);
        projectionEntry=extra.Value;
        var watch=lifetime.Observe(Close);
        if(!watch.IsSuccess)return watch;
        var sub=api.Observe(Changed);if(!sub.IsSuccess)return Result<Unit>.Failure(sub.Error);
        updates=sub.Value;
        var cleanup=scopes.Observe(c=>{if(c.Kind==ScopeChangeKind.Closed&&chatBattle?.Equals(c.Scope)==true)ResetChat();});
        if(!cleanup.IsSuccess)return Result<Unit>.Failure(cleanup.Error);
        chatLifetime=cleanup.Value;return Ok();
    }
    private ScopeRef? FindBattle()
    {
        var a=scopes.Find(ScopeKind.Adventure,runtime,OwnerRef.System);
        if(!a.IsSuccess||a.Value.Count!=1)return null;
        var b=scopes.Find(ScopeKind.Battle,a.Value[0],OwnerRef.System);
        return b.IsSuccess&&b.Value.Count==1?b.Value[0]:null;
    }
    private static ViewComponent Hidden()=>new("Off",ComponentKind.Hidden);
    private Result<Unit> Open(ScopeRef? scope,bool projection=false,bool workshop=false)
    {
        if(edit!=null)return seat==projection?Ok():Result<Unit>.Failure(CoreErrorCode.Conflict,"请先关闭当前设置。");
        TacticalSetup setup;
        if(projection)
        {
            var read=api.LoadProjection();if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
            setup=read.Value;
        }
        else
        {
            var read=api.Load();if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
            setup=read.Value;
        }
        var opened=lifetime.Open(scope??runtime);if(!opened.IsSuccess)return opened;
        owner=scopes.LocalPlayer;seat=projection;edit=setup;battle=scope;plan=Binding;model=rule=-1;
        page=Page.Home;manage=sharing=showForecast=showAlternatives=showHistory=false;
        if(!seat&&Draft.Preference.Length!=0)
        {
            Draft.Notes=Draft.Preference+(Draft.Notes.Length>0?"\n"+Draft.Notes:"");
            Draft.Preference="";
        }
        model=Library.Models.Count==0?-1:Math.Max(0,seat?Auto.AutoModel:Draft.AdviceModel);
        var available=api.Careers();
        careers=available.IsSuccess?available.Value:new Dictionary<string,string>();
        local=deep=dirty=preview=false;status=error="";question="";
        selectors.Close();limitsExpanded=promptExpanded=false;ruleFilter="";rulePage=0;connectionStatus="";history=historyPage=0;
        invalid.Clear();confirmation=null;
        libraryFilter="";libraryPage=0;
        if(workshop)StartWorkshop(true);
        if(battle is {} b)
        {
            var read=seat?api.ProjectionTemporary(b):api.Temporary(b);
            if(!read.IsSuccess){Close();return Result<Unit>.Failure(read.Error);}
            temporary=read.Value;
            if(!seat&&Draft.Advisor)ReadReport();
        }
        return views.Refresh(panel!);
    }
    private void Close()
    {
        ResetWorkshop();
        StopTest();edit=null;battle=null;report=null;newService=null;liveState="";handlers.Clear();question="";status="";confirmation=null;invalid.Clear();
        temporary=new TacticalPlan{Name="本场临时"};
        lifetime.Close();if(panel!=null)views.Refresh(panel);
    }
    private void ReadReport()
    {
        if(seat||battle is not {} b||!Draft.Advisor){report=null;return;}
        var read=api.Inspect(b,deep);report=read.IsSuccess?read.Value:null;error=read.IsSuccess?"":read.Error.Message;
    }
    private void Changed()
    {
        if(provider!=api.ProjectionAvailable)
        {
            provider=api.ProjectionAvailable;
            if(seat&&edit!=null&&!provider)Close();
            if(projectionEntry!=null)gui.Invalidate(projectionEntry);
        }
        if(!scopes.HasLocalPlayer||edit!=null&&!owner.Equals(scopes.LocalPlayer))
        {if(edit!=null)Close();ResetChat();return;}
        if(seat&&edit!=null&&battle is {} scene&&page==Page.Home&&selectors.Trigger==null&&confirmation==null)
        {
            var state=api.ProjectionStatus(scene);
            if(state.IsSuccess&&state.Value!=liveState)views.Refresh(panel!);
        }
        if(!inWorkshop&&!seat&&edit!=null&&battle.HasValue&&page is Page.Advice or Page.Knowledge)
        {
            var old=report;ReadReport();
            if(old?.Messages.LastOrDefault()!=report?.Messages.LastOrDefault())history=historyPage=0;
            if(old?.StateKey!=report?.StateKey||old?.Hint!=report?.Hint||old?.Pending!=report?.Pending||
               old?.Messages.LastOrDefault()!=report?.Messages.LastOrDefault()||old?.Preview!=report?.Preview)views.Refresh(panel!);
        }
        if(hud!=null&&watchHud&&edit==null&&FindBattle() is {} b)
        {
            var read=api.Inspect(b);
            if(hint!=ChatRevision(read))views.Refresh(hud);
        }
    }
    private void Save()
    {
        if(!dirty){status="没有待应用的修改。";return;}
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in Library.Plans)
            if(string.IsNullOrWhiteSpace(item.Name)||item.Name.Length>42||!names.Add(item.Name.Trim()))
            {status="方案名称需为 1 至 42 字，且不能重复。";return;}
        for(int i=0;i<Library.Models.Count;i++)
        {
            if(ValidModel(Library.Models[i]))continue;
            page=Page.Models;model=i;selectors.Close();limitsExpanded=true;return;
        }
        Commit();
    }
    private bool ValidModel(TacticalModel value)
    {
        status=value.ValidationError();
        if(status.Length==0&&Library.Models.Any(m=>m!=value&&m.Name.Trim().Equals(value.Name.Trim(),StringComparison.OrdinalIgnoreCase)))
            status="显示名称已使用，请换一个名称。";
        return status.Length==0;
    }
    private void Commit(bool cancelAnalysis=false)
    {
        var temp=battle.HasValue?temporary:null;
        var saved=seat?api.ApplyProjection(Auto,battle,temp,cancelAnalysis):api.Apply(Draft,battle,temp,cancelAnalysis);
        if(!saved.IsSuccess)
        {
            if(!cancelAnalysis&&saved.Error.Code==CoreErrorCode.Conflict)
                confirmation=(saved.Error.Message,()=>Commit(true));
            else status=saved.Error.Message;
            return;
        }
        StopTest();
        if(seat)edit=api.LoadProjection().Value;
        else{edit=api.Load().Value;if(battle.HasValue)ReadReport();views.Refresh(hud!);}
        status=seat?"已应用，下次决策生效。":"顾问设置已应用。";dirty=false;
    }
    private void Edit(Action action)
    {
        action();
        if(page==Page.Models)StopTest();
        status="有未应用的修改";dirty=true;
    }
    private ViewComponent Button(string key,string title,Action run,bool enabled=true,bool primary=false)
    {
        if(enabled)handlers.Add(key,_=>run());
        return primary?G.Primary(key,title,enabled):G.Action(key,title,enabled);
    }
    private ViewComponent Input(string key,string prompt,string value,Action<string> set,bool draft=true)
    {
        handlers.Add(key,v=>{if(draft)Edit(()=>set(v??""));else set(v??"");});
        return new ViewComponent(key,ComponentKind.Input,value,accessibleName:prompt);
    }
    private ViewComponent Row(params ViewComponent[] items)=>G.Row("Row"+sequence++,items);
    private ViewComponent Text(string value)=>G.Label("Text"+sequence++,value);
    private ViewComponent Title(string value)=>G.Section("Section"+sequence++,value);
    private ViewComponent Toggle(string key,string text,bool on,Action change)
    {
        handlers.Add(key,_=>Edit(change));
        return Setting(text,"",G.Switch(key,text,on));
    }
    private Result<Unit> Click(ViewContext context,ViewAction action)
    {
        if(edit==null||seat&&!api.ProjectionAvailable||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer)){Close();return Ok();}
        if(invalid.Count>0&&confirmation==null&&action.Key!="TacticBack"&&action.Key!="ExitTactics"&&action.Key!="RemoveModel"&&!action.Key.StartsWith("Input",StringComparison.Ordinal))
        {
            status=invalid.First().Value.label+" · 请输入有效整数";
            return views.Refresh(panel!);
        }
        if(action.Key!="TacticBack"&&selectors.Handle(action.Key,action.Value))return views.Refresh(panel!);
        if(!handlers.TryGetValue(action.Key,out var dispatch))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择。");
        dispatch(action.Value);
        if(edit==null||action.Value!=null&&action.Key.StartsWith("Input",StringComparison.Ordinal)&&action.Key!="InputNotes"&&!inWorkshop&&page!=Page.Models)return Ok();
        return views.Refresh(panel!);
    }
    public void Dispose()
    {
        StopWriting();StopTest();chatLifetime?.Dispose();ResetChat();updates?.Dispose();lifetime.Dispose();
        if(entry!=null)gui.Unregister(entry);
        if(workshopEntry!=null)gui.Unregister(workshopEntry);
        if(projectionEntry!=null)gui.Unregister(projectionEntry);
        if(advicePanel!=null)views.Unregister(advicePanel);
        if(projectionPanel!=null)views.Unregister(projectionPanel);
        if(hud!=null)views.Unregister(hud);
    }
}
