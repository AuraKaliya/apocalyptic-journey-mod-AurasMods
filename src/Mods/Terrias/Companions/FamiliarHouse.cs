using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

/// <summary>Personal training in the main scene. Departure and its frozen run snapshot remain owned by preparation.</summary>
internal sealed partial class FamiliarHouse
{
    internal const string Bundle="familiarhouse.bundle",Prefab="Assets/Terrias/GUI/FamiliarHouse/FamiliarHouse.prefab";
    private const string Palette="Assets/FamiliarHousePalette.asset",Plan="Terrias/Familiars";
    private const string Gold="FFE2A0",Ivory="FFF5E2",Muted="C0BFD6",Green="8DEBD5",Red="FFAA9C";
    private static readonly string[] Tabs={"Overview","Growth","Blessings","Rebirth"};
    private static readonly string[] Titles={"使魔名录","成长路线","本轮祝福","使魔重生"};
    private static readonly string[] Tips={
        "点选使魔查看资料，出战使魔在战备中选择","点选成长节点查看解锁条件与效果",
        "本轮选定后无法更换，已出发的冒险不受影响","重生会清除本轮经验与祝福，往轮记录可随时查阅"};
    private readonly ScopeRef scope;
    private readonly IFamiliarTrainingApi training;
    private readonly IContentApi catalog;
    private readonly IResourceApi resources;
    private readonly Func<string,CharacterAppearance> portrait;
    private IViewApi views=null!;
    private IScopeLifecycle scopes=null!;
    private IChoiceApi choices=null!;
    private ViewRegistration window=null!;
    private OwnerRef player;
    internal bool Visible {get;private set;}
    private readonly Dictionary<string,Action> commands=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Action<string>> fields=new(StringComparer.Ordinal);
    private readonly Dictionary<string,CharacterAppearance> portraits=new(StringComparer.Ordinal);
    private readonly Dictionary<string,ContentSnapshot?> profiles=new(StringComparer.Ordinal);
    private PanelSheet panel=null!;
    private ArchiveText text=null!;
    private FamiliarRosterSnapshot? roster;
    private string selected="",search="",option="",notice="";
    private bool cards,retain;
    private int chapter,stage,filter,sort;
    private Action? dialog;

    internal FamiliarHouse(ScopeRef scope,IFamiliarTrainingApi training,IContentApi catalog,IResourceApi resources,Func<string,CharacterAppearance> portrait)
    {this.scope=scope;this.training=training;this.catalog=catalog;this.resources=resources;this.portrait=portrait;}

    internal Result<Unit> Register(ICoreSession session)
    {
        var host=session.GetService<IViewApi>();if(!host.IsSuccess)return Result<Unit>.Failure(host.Error);
        var life=session.GetService<IScopeLifecycle>();if(!life.IsSuccess)return Result<Unit>.Failure(life.Error);
        var input=session.GetService<IChoiceApi>();if(!input.IsSuccess)return Result<Unit>.Failure(input.Error);
        views=host.Value;scopes=life.Value;choices=input.Value;
        var registration=views.RegisterView(new ViewDefinition("FamiliarHouse","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.MapTheme,GuiWindowKind.Modal,"Back"),View,Input);
        if(!registration.IsSuccess)return Result<Unit>.Failure(registration.Error);
        window=registration.Value;
        var watch=scopes.Observe(change=>{
            if(Visible&&((change.Kind==ScopeChangeKind.Closed&&change.Scope.Equals(scope))||
                (change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind is ScopeKind.Adventure or ScopeKind.Battle)))Dismiss();
        });
        return watch.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(watch.Error);
    }
    internal Result<Unit> Open()
    {
        if(!scopes.HasLocalPlayer||choices.HasPendingInput)
            return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
        Reset();player=scopes.LocalPlayer;
        Visible=true;
        var opened=views.Refresh(window);
        if(!opened.IsSuccess)Reset();
        return opened;
    }
    internal void Dismiss(){Reset();views.Refresh(window);}
    private void Reset()
    {
        Visible=false;ClearBindings();roster=null;dialog=null;
        selected=search=option=notice="";cards=retain=false;chapter=stage=filter=sort=0;
    }
    private void ClearBindings(){commands.Clear();fields.Clear();portraits.Clear();profiles.Clear();resolvedIcons.Clear();}
    private bool Owns(ViewContext context)=>Visible&&scope.Equals(context.Scope)&&scopes.HasLocalPlayer&&scopes.LocalPlayer.Equals(player);
    private void Back(){if(dialog!=null)dialog=null;else Reset();}
    private void Select(TrainedFamiliar m)
    {
        selected=m.Partner;option="";stage=Math.Min(3,m.Blessings.Count);dialog=null;
    }
    private void Navigate(int page){chapter=(page+4)%4;option="";dialog=null;}
    private void Save(Result<Unit> result,string message)
    {
        // The callback was built from the displayed snapshot, never substitute a fresh revision for it.
        dialog=null;option="";roster=null;
        Read(result);
        notice=message;retain=true;
    }
    private Result<Unit> Input(ViewContext context,ViewAction action)
    {
        if(!Owns(context)||choices.HasPendingInput)
            return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"使魔小屋已关闭或正在等待选择。");
        commands.TryGetValue(action.Key,out var run);
        fields.TryGetValue(action.Key,out var edit);
        if(run==null&&(edit==null||action.Value==null))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择当前操作。");
        commands.Clear();fields.Clear();notice="";
        try
        {
            if(edit!=null)edit(action.Value!);
            else run!();
        }
        catch(InvalidOperationException e){dialog=null;option="";notice=e.Message;}
        return views.Refresh(window);
    }
    private void Button(string path,string key,string label,Action action,bool enabled=true)
    {
        panel.Button(path,key,label,enabled);
        if(enabled)commands.Add(key,action);
    }
    private void Shortcut(string key,string label,Action action)
    {panel.Shortcut(key,label);commands.Add(key,action);}
    private void Style(string path,bool active)
    {
        panel.Image(path,active?"SegmentSelected":"ButtonFace");
        panel.Image(path+"/Rim",active?"PrimaryRim":"ButtonRim");
    }
    private void Caption(string path,string label,int mark,int width,bool enabled=true)
    {
        int size=Math.Min(24,(width-43)/label.Length);
        int offset=(width-label.Length*size-37)/2;
        panel.Image(path+"/Icon","Mark"+mark);
        panel.Rect(path+"/Icon",x:offset);
        panel.Rect(path+"/Label",x:offset+31,width:size*label.Length+13);
        panel.Text(path+"/Label",label,enabled?Gold:Muted);
    }
    private void Portrait(string path,TrainedFamiliar m,int width,int height)
    {
        if(!portraits.ContainsKey(m.Partner))portraits.Add(m.Partner,portrait(m.Partner));
        panel.Portrait(path,m.Partner,width,height);
    }
    private PanelSheet NewPanel()=>new(Bundle,Prefab,Palette);
    private ViewComponent View(ViewContext context)
    {
        ClearBindings();
        if(!Owns(context)){Reset();return new ViewComponent("Hidden",ComponentKind.Hidden);}
        try
        {
            var current=Read(training.GetOwnRoster(scope,Plan));
            if(roster!=null&&!roster.Revision.Equals(current.Revision))
            {
                option="";dialog=null;notice="使魔资料已更新，请重新确认。";
            }
            roster=current;
            text=new ArchiveText(catalog,scope);
            panel=NewPanel();
            panel.Visible("Selection",true);panel.Visible("Split",true);panel.Rect("Hint",x:1077);
            panel.Text("Hint","选中使魔后查看资料");
            Button("Title/Close","Close","关闭",Back);
            for(int i=0;i<Tabs.Length;i++)
            {
                int index=i;string tab="Title/Tab"+i;
                panel.Visible(tab,true);
                Caption(tab,Titles[i],i,206);Style(tab,i==chapter);
                Button(tab,"Tab"+i,Titles[i],()=>Navigate(index));
            }
            var member=Selection(current.Members);
            panel.Visible("Hint",member==null);panel.Visible("Detail",member!=null);
            if(member!=null)Detail(member,current.Revision);
            bool modal=dialog!=null;
            panel.Text("Footer/Hint",notice.Length==0?Tips[chapter]:notice,notice.Length==0?Muted:Gold);
            panel.Text("Footer/Keys",modal?"Esc　返回":(member==null?"":"← →   切换使魔　　 ")+"Q  E   切换分页　　 Esc   关闭");
            foreach(string region in new[]{"Title","Selection","Detail"})panel.Group(region,!modal);
            panel.Visible("Overlay",modal);
            if(modal)
            {
                commands.Clear();fields.Clear();
                dialog!();commands["Close"]=Back;
            }
            else
            {
                Shortcut("PrevPage","上一分页",()=>Navigate(chapter-1));
                Shortcut("NextPage","下一分页",()=>Navigate(chapter+1));
            }
        }
        catch(InvalidOperationException e)
        {
            ClearBindings();dialog=null;option="";roster=null;
            panel=NewPanel();
            foreach(string path in new[]{"Selection","Detail","Split","Overlay","Title/Tab0","Title/Tab1","Title/Tab2","Title/Tab3"})
                panel.Visible(path,false);
            panel.Group("Title",true);panel.Visible("Hint",true);panel.Rect("Hint",x:552);
            panel.Text("Footer/Keys","Esc　关闭");
            panel.Text("Hint","使魔资料暂不可用\n"+e.Message);panel.Text("Footer/Hint","请检查资料来源后重新打开。");
            Button("Title/Close","Close","关闭",Reset);
        }
        Shortcut("Back",dialog==null?"关闭":"返回",Back);
        return ViewComponent.PanelWindow(panel,portraits,Reset);
    }
}
