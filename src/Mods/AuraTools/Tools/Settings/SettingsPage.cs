using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Tools.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private sealed class MenuItem
    {
        internal readonly string Key,Title,Hint;
        internal readonly SettingsDirectory.Position Position;
        internal readonly SettingSnapshot? Field;
        internal readonly GuiSettingsTool? Tool;
        internal MenuItem(SettingsDirectory spec,string key,string title,SettingSnapshot? field=null,GuiSettingsTool? tool=null)
        {
            Key=key;Field=field;Tool=tool;Position=spec.Locate(key);
            Title=Position.Item.Title??title;Hint=Position.Item.Hint??"";
        }
    }
    private readonly SettingsDirectory layout=SettingsDirectory.Load();
    private readonly Dictionary<string,(string Title,bool NeedsPresets,Action<List<ViewComponent>> Draw,Func<Result<Unit>>? Enter)> detailPages=new(StringComparer.Ordinal);
    private void RegisterDetails()
    {
        detailPages.Add("page:presets",("预设库",true,Presets,null));
        detailPages.Add("page:import",("导入预设",true,Presets,()=>PresetAction("ChoosePreset")));
        detailPages.Add("page:sources",("来源查询",false,rows=>Sources(rows,context,query),null));
    }
    private IGuiSettingsDirectory directory=null!;
    private ViewRegistration? inspectorPanel;
    private IDisposable? menuWatch;
    private bool homeVisible;
    private string category="",searchText="",returnQuery="",focusItem="",detailId="";
    private ScopeRef? fieldChoice;
    private IDisposable? choiceLifetime;
    private IReadOnlyList<SettingSnapshot> settingsSnapshot=Array.Empty<SettingSnapshot>();
    private PresetData? requestedField;
    private bool chooseContext;
    private long editGeneration;
    private readonly Dictionary<string,MenuItem> menuItems=new(StringComparer.Ordinal);
    private readonly Dictionary<string,SettingSnapshot> displayedFields=new(StringComparer.Ordinal);

    private void LeaveHome(bool end)
    {
        homeVisible=false;ClearDirectory(end);
        Close();
        Refresh();
    }
    private void ClearDirectory(bool resetCategory)
    {
        if(resetCategory){category=layout.Initial;query="";presetName="Default";}
        LeaveDetail();
        chooseContext=false;searchText=returnQuery=focusItem="";displayedFields.Clear();menuItems.Clear();
    }
    private void LeaveDetail()
    {
        if(fieldChoice.HasValue)
        {
            var request=fieldChoice.Value;fieldChoice=null;
            if(inspected.Equals(request))CloseInspection();
            choiceLifetime?.Dispose();choiceLifetime=null;
        }
        CancelPresetDelete();
        directory?.ReturnFromTool();
        detailId="";StopMedia();ResetPlan();
    }
    private ViewComponent RenderDirectory(ViewContext ctx)
    {
        if(!homeVisible||!open)return new ViewComponent("Hidden",ComponentKind.Hidden);
        menuItems.Clear();displayedFields.Clear();
        void Add(MenuItem row)=>menuItems.Add(row.Key,row);
        foreach(var p in detailPages)Add(new MenuItem(layout,p.Key,p.Value.Title));
        foreach(var field in settingsSnapshot)Add(new MenuItem(layout,"field:"+field.Key,field.Title,field));
        foreach(var tool in directory.SettingsTools())Add(new MenuItem(layout,"tool:"+tool.Key,tool.Title,tool:tool));
        var categories=layout.Categories.Where(c=>c.Id!=layout.Fallback||menuItems.Values.Any(i=>i.Position.Category==c)).ToArray();
        var active=categories.FirstOrDefault(c=>c.Id==category)??categories.First(c=>c.Id==layout.Initial);
        if(focusItem.Length>0 && menuItems.TryGetValue(focusItem,out var relocated)&&detailId.Length!=0)active=relocated.Position.Category;
        category=active.Id;
        var rail=new List<ViewComponent>{GuiControls.Section("CategoriesTitle","工具分类")};
        rail.AddRange(categories.Select(c=>GuiControls.Category("Category/"+c.Id,c.Title,searchText.Length==0&&c==active,c.Icon??"")));
        var right=new List<ViewComponent>();
        var external=directory.CurrentTool is string route && menuItems.TryGetValue("tool:"+route,out var launched)&&launched.Tool?.Inline==true?launched:null;
        menuItems.TryGetValue(detailId,out var detail);
        bool detailOpen=external!=null||detail!=null||detailId=="page:shared";
        string title=external?.Title??detail?.Title??(detailId=="page:shared"?"向主机申请":searchText.Length!=0?"搜索结果":active.Title);
        var activeScopes=SceneScopes();
        if(!detailOpen&&activeScopes.IsSuccess&&activeScopes.Value.Count>1)
        {
            right.Add(Row("Header",GuiControls.Heading("PageTitle",title),Button("ShowScopes",ScopeTitle(context.Kind)+"  ▾")));
            if(chooseContext)right.Add(Row("ScopeOptions",activeScopes.Value.Select(s=>Button("Scope/"+s.Kind,ScopeTitle(s.Kind),!s.Equals(context))).ToArray()));
        }
        else right.Add(GuiControls.Heading("PageTitle",title));
        if(detailOpen)
        {
            right.Add(Button("Back","‹  返回"+active.Title));
            if(external==null)
            {
                var content=new List<ViewComponent>();
                if(detailPages.TryGetValue(detailId,out var controller))controller.Draw(content);
                else if(detailId=="page:shared")Presets(content);
                if(status.Length>0)content.Insert(0,Label("Notice",status));
                right.Add(GuiControls.List("Detail/"+detailId,content));
            }
        }
        else
        {
            right.Add(GuiControls.SettingsRow("SearchBar",GuiControls.Search("DirectorySearch",searchText,"搜索全部分类"),
                searchText.Length==0?new ViewComponent("ClearSearch",ComponentKind.Hidden):Button("ClearSearch","清空")));
            var rows=new List<ViewComponent>();
            if(status.Length>0)rows.Add(Label("Notice",status));
            if(searchText.Length==0&&returnQuery.Length!=0)rows.Add(Button("Results","‹  返回搜索结果"));
            var visible=menuItems.Values.Where(i=>searchText.Length==0?i.Position.Category==active:Matches(i)).OrderBy(i=>Array.IndexOf(categories,i.Position.Category))
                .ThenBy(i=>i.Position.Order).ThenBy(i=>i.Position.Group.Id,StringComparer.Ordinal).ThenBy(i=>i.Key,StringComparer.Ordinal);
            string lastGroup="";
            foreach(var item in visible)
            {
                var group=item.Position.Group;
                string groupId=item.Position.Category.Id+"/"+group.Id;
                if(groupId!=lastGroup)
                {rows.Add(GuiControls.Section("Group/"+groupId,searchText.Length==0?group.Title:item.Position.Category.Title+" › "+group.Title));lastGroup=groupId;}
                if(searchText.Length>0)rows.Add(Button("Find/"+item.Key,item.Title+"   ›"));
                else if(item.Field!=null)FieldRow(rows,item);
                else
                {
                    string reason=item.Tool?.Unavailable??"";
                    bool enabled=reason.Length==0 && (!detailPages.TryGetValue(item.Key,out var controller)||!controller.NeedsPresets||tools.On(context,"Presets"));
                    rows.Add(GuiControls.SettingsRow("Row/"+item.Key,GuiControls.SettingsLabel("Name/"+item.Key,Caption(item)),Button("Open/"+item.Key,
                        !enabled?(reason.Length>0?reason:"预设库已停用"):item.Key=="page:import"?"预览  ›":"打开  ›",enabled)));
                }
            }
            if(!visible.Any())rows.Add(Label("Empty",searchText.Length==0?"当前分类没有可用工具。":"全部分类中没有匹配项。"));
            AddPreview(rows);
            string scrollKey=searchText.Length!=0?"SearchResults":"CategoryItems/"+active.Id;
            right.Add(new ViewComponent(scrollKey,ComponentKind.Scroll,children:rows,resource:focusItem.Length==0?"":"Row/"+focusItem));
        }
        if(external==null)right.Add(Label("ReturnHint",detailOpen||searchText.Length!=0||returnQuery.Length!=0?"Esc  返回":"Esc  关闭设置"));
        string? back=detailOpen?"Back":chooseContext?"ShowScopes":searchText.Length!=0?"ClearSearch":returnQuery.Length!=0?"Results":null;
        return GuiControls.SettingsColumns(new ViewComponent("Rail",ComponentKind.Column,children:rail),
            new ViewComponent("Content",ComponentKind.Column,children:right),back);
    }
    private bool Matches(MenuItem i)=>SettingsDirectory.Matches(searchText,i.Key,i.Title,i.Hint,i.Position.Item.Terms,
        i.Position.Category.Title,i.Position.Group.Title,i.Field?.Title,i.Tool?.Title,i.Field==null?null:string.Join(" ",i.Field.Choices));
    private static string Caption(MenuItem item)=>item.Hint.Length==0?item.Title:item.Title+"\n"+item.Hint;
    private static string ScopeTitle(ScopeKind kind)=>kind switch
    {ScopeKind.Battle=>"本场战斗",ScopeKind.Adventure=>"当前冒险",ScopeKind.Lobby=>"当前房间",_=>"本次运行"};
    private void FieldRow(List<ViewComponent> rows,MenuItem item)
    {
        var field=item.Field!;
        bool shared=field.Writer==SettingWriter.Host;
        bool request=field.CanRequestHostChange;
        bool edit=(field.CanWrite||request)&&field.DeclarationAvailable;
        string Key(string operation)
        {
            string key=operation+"/"+field.Key+"@"+editGeneration+"/"+field.Revision.Value+"/"+field.DeclarationRevision.Value;
            displayedFields.Add(key,field);return key;
        }
        string value=Display(field.EffectiveJson);
        string label=Caption(item);
        if(shared)label+=request?"\n向主机申请":"\n主机共享";
        if(!field.DeclarationAvailable||!field.SelectedSourceAvailable)label+="\n来源不可用　已选 "+Display(field.PlayerJson)+"　生效 "+value;
        var line=new List<ViewComponent>{GuiControls.SettingsLabel("Name/"+item.Key,label)};
        if(field.Kind==SettingValueKind.Boolean)line.Add(GuiControls.SettingsToggle(Key("Toggle"),value=="true",edit));
        else if(field.Kind==SettingValueKind.Resource||field.Choices.Count!=0)
            line.Add(Button(Key("Select"),value+"  ›",edit));
        else line.Add(new ViewComponent(Key("Edit"),ComponentKind.ConfirmedInput,value,enabled:edit,accessibleName:item.Title));
        rows.Add(GuiControls.SettingsRow("Row/"+item.Key,line.ToArray()));
        if(field.Kind==SettingValueKind.Resource&&field.EffectiveJson!=null)rows.Add(Button(Key("Preview"),"预览"+item.Title));
        if(field.PlayerJson!=null)rows.Add(Button(Key("Reset"),"恢复默认 · "+item.Title,field.CanWrite||request));
    }
    internal Func<Func<Result<Unit>>,Result<Unit>>? GuardDetailExit;
    private Result<Unit> DirectoryClick(ViewContext ctx,ViewAction action)
    {
        string key=action.Key;
        if(GuardDetailExit!=null&&(key is "Back" or "ClearSearch" or "DirectorySearch" or "Results"||
            key.StartsWith("Category/",StringComparison.Ordinal)||key.StartsWith("Scope/",StringComparison.Ordinal)||
            key.StartsWith("Open/",StringComparison.Ordinal)||key.StartsWith("Find/",StringComparison.Ordinal)))
            return GuardDetailExit(()=>Navigate(ctx,action));
        return Navigate(ctx,action);
    }
    private Result<Unit> Navigate(ViewContext ctx,ViewAction action)
    {
        if(!open||!homeVisible||readOnly!=null||choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请先完成当前输入。");
        if(!Nullable.Equals(displayedPlayer,scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前玩家已切换，请重新确认。");
        string key=action.Key;
        if(key=="ShowScopes"){chooseContext=!chooseContext;return Refresh();}
        if(key.StartsWith("Scope/",StringComparison.Ordinal)){chooseContext=false;return Click(ctx,action);}
        if(key.StartsWith("Category/",StringComparison.Ordinal))
        {
            LeaveDetail();category=key.Substring(9);focusItem=searchText=returnQuery=status="";return Refresh();
        }
        if(key=="DirectorySearch"||key=="ClearSearch")
        {StopMedia();if(detailId.Length>0)LeaveDetail();searchText=key=="ClearSearch"?"":action.Value??"";focusItem=returnQuery=status="";return Refresh();}
        if(key=="Results"){searchText=returnQuery;returnQuery=focusItem="";return Refresh();}
        if(key=="Back"){LeaveDetail();status="";return Refresh();}
        if(key.StartsWith("Find/",StringComparison.Ordinal)||key.StartsWith("Open/",StringComparison.Ordinal))
        {
            if(!menuItems.TryGetValue(key.Substring(5),out var item))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"工具目录已更新。");
            StopMedia();category=item.Position.Category.Id;focusItem=item.Key;status="";
            if(key.StartsWith("Find/",StringComparison.Ordinal)){returnQuery=searchText;searchText="";return Refresh();}
            if(item.Tool!=null)return directory.OpenTool(item.Tool);
            detailId=item.Key;
            if(detailPages.TryGetValue(detailId,out var controller)&&controller.Enter!=null)
            {
                var opened=controller.Enter();
                if(!opened.IsSuccess){status=opened.Error.Message;Refresh();return opened;}
            }
            return Refresh();
        }
        if(key.StartsWith("Edit/",StringComparison.Ordinal)||key.StartsWith("Toggle/",StringComparison.Ordinal)||
           key.StartsWith("Select/",StringComparison.Ordinal)||key.StartsWith("Preview/",StringComparison.Ordinal)||key.StartsWith("Reset/",StringComparison.Ordinal))
        {
            if(!displayedFields.TryGetValue(key,out var field))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置已更新，请重新确认。");
            return EditField(key.Substring(0,key.IndexOf('/')),field,action.Value);
        }
        return Click(ctx,action);
    }
    private Result<Unit> PrepareSharedField(SettingSnapshot field,string? json)
    {
        var data=new PresetData(new[]{new PresetChange(field.Key,json)});
        var plan=settings.PlanPresetImport(data,context);
        if(!plan.IsSuccess)return Result<Unit>.Failure(plan.Error);
        var row=plan.Value.Rows.Single();
        if(row.Blocked!=null||!row.RequiresHostRequest||!row.Revision.Equals(field.Revision))
        {
            plan.Value.Dispose();
            return row.Blocked!=null?Result<Unit>.Failure(row.Blocked):Result<Unit>.Failure(CoreErrorCode.StaleRevision,"共享设置已更新，请重新确认。");
        }
        ResetPlan();requestedField=data;previewPlan=plan.Value;selectedPreset.Add(field.Key);
        focusItem="field:"+field.Key;detailId="page:shared";return Refresh();
    }
}
