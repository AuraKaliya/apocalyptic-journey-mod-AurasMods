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
        detailPages.Add("page:presets",("预设库",false,Presets,ReadLibrary));
        detailPages.Add("page:import",("导入预设",true,Presets,()=>PresetAction("ChoosePreset")));
        detailPages.Add("page:sources",("来源查询",false,rows=>Sources(rows,context,query),null));
        detailPages.Add("page:unavailable",("失效的设置",false,UnavailableFields,null));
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
    private long editGeneration,searchSession;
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
        searchSession++;
        if(resetCategory){category=layout.Initial;query="";expanded.Clear();}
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
        LeavePresets();
        directory?.ReturnFromTool();
        detailId="";resourceEditor=null;materials=null;StopMedia();ResetPlan();
    }
    private ViewComponent RenderDirectory(ViewContext ctx)
    {
        if(!homeVisible||!open)return new ViewComponent("Hidden",ComponentKind.Hidden);
        language=ctx.Language;
        menuItems.Clear();displayedFields.Clear();displayedResources.Clear();
        void Add(MenuItem row)=>menuItems.Add(row.Key,row);
        foreach(var p in detailPages)
            if(p.Key!="page:unavailable"||detailId==p.Key||settingsSnapshot.Any(Orphan))
                Add(new MenuItem(layout,p.Key,p.Value.Title));
        foreach(var field in settingsSnapshot.Where(field=>field.DeclarationAvailable&&
            !(field.Key.StartsWith("Core/Media.",StringComparison.Ordinal)&&field.Key.EndsWith(".Sync",StringComparison.Ordinal))))Add(new MenuItem(layout,"field:"+field.Key,field.Title,field));
        foreach(var tool in directory.SettingsTools())Add(new MenuItem(layout,"tool:"+tool.Key,tool.Title,tool:tool));
        var categories=layout.Categories;
        var active=categories.FirstOrDefault(c=>c.Id==category)??categories.First(c=>c.Id==layout.Initial);
        category=active.Id;
        var rail=new List<ViewComponent>{GuiControls.Heading("CategoriesTitle",T("工具分类","工具分類","Categories","カテゴリ"))};
        rail.AddRange(categories.Select(c=>GuiControls.Category("Category/"+c.Id,MenuText(c.Title)+"  "+ModuleCount(c),searchText.Length==0&&c==active,c.Icon??"")));
        var right=new List<ViewComponent>();
        var external=directory.CurrentTool is string route && menuItems.TryGetValue("tool:"+route,out var launched)&&launched.Tool?.Inline==true?launched:null;
        menuItems.TryGetValue(detailId,out var detail);
        if(resourceEditor!=null)return ResourcePage(rail,resourceEditor);
        if(materials!=null)
        {
            DrawMaterials(right);
            return GuiControls.SettingsColumns(new ViewComponent("Rail",ComponentKind.Column,children:rail),
                new ViewComponent("Content",ComponentKind.Column,children:right),materials.Query.Length==0?"Back":"ResourceSearch");
        }
        bool detailOpen=external!=null||detail!=null||detailId=="page:shared";
        string title=external?.Title??detail?.Title??(detailId=="page:shared"?"向主机申请":searchText.Length!=0?"搜索结果":active.Title);
        title=MenuText(title);
        var activeScopes=SceneScopes();
        if(!detailOpen&&activeScopes.IsSuccess&&activeScopes.Value.Count>1)
        {
            right.Add(Row("Header",GuiControls.Heading("PageTitle",title),Button("ShowScopes",ScopeTitle(context.Kind)+"  ▾")));
            if(chooseContext)right.Add(GuiControls.Segments("ScopeOptions",activeScopes.Value.Select(s=>
                GuiControls.Choice("Scope/"+s.Kind,ScopeTitle(s.Kind),s.Equals(context),!s.Equals(context))).ToArray()));
        }
        else right.Add(GuiControls.Heading("PageTitle",title));
        if(detailOpen)
        {
            bool nested=detailId=="page:presets"&&presetPage!=PresetPage.Library;
            string parent=nested?MenuText("预设库"):MenuText(active.Title);
            if(nested&&presetPage==PresetPage.Preview&&presetTarget!=null)parent=presetTarget.Document;
            var backButton=Button("Back","‹  "+T("返回"+parent,"返回"+parent,"Back to "+parent,parent+"に戻る"));
            if(external!=null)right.Add(backButton);
            if(external==null)
            {
                var content=new List<ViewComponent>();
                if(detailPages.TryGetValue(detailId,out var controller))controller.Draw(content);
                else if(detailId=="page:shared")Presets(content);
                if(detailId=="page:sources"&&content.Count>0&&content[0].Kind==ComponentKind.Search)
                {right.Add(content[0]);content.RemoveAt(0);}
                if(detailId=="page:sources")content.Insert(0,Button("BrowseMaterials",MenuText("创作素材")));
                if(status.Length>0)content.Insert(0,Label("Notice",status));
                if(!content.Any(row=>row.Key=="NameActions"))right.Add(backButton);
                if(detailId=="page:presets")
                {
                    var commands=content.FirstOrDefault(c=>c.Key is "NameActions" or "PresetActions");
                    if(commands!=null)content.Remove(commands);
                    right.Add(new ViewComponent("Detail/"+detailId+"/"+presetPage,ComponentKind.Scroll,children:content,resource:presetFocus));
                    if(commands!=null)right.Add(commands);
                }
                else right.Add(GuiControls.List("Detail/"+detailId,content));
            }
        }
        else
        {
            right.Add(GuiControls.Search("DirectorySearch",searchText,T("搜索全部分类","搜尋全部分類","Search all categories","すべてのカテゴリを検索"),searchSession));
            var rows=new List<ViewComponent>();
            if(status.Length>0)rows.Add(Label("Notice",status));
            if(searchText.Length==0&&returnQuery.Length!=0)rows.Add(Button("Results","‹  "+T("返回搜索结果","返回搜尋結果","Back to results","検索結果に戻る")));
            if(searchText.Length==0)DrawModules(rows,active);
            else
            {
                var results=menuItems.Values.Where(Matches).OrderBy(i=>i.Position.Order).ThenBy(i=>i.Title,StringComparer.Ordinal).ToArray();
                var modules=new HashSet<string>(StringComparer.Ordinal);
                foreach(var item in results)
                {
                    var group=item.Position.Group;
                    if((item.Key==group.Entry||item.Key==group.Toggle)&&!modules.Add(ModuleId(item)))continue;
                    string caption=MenuText(group.Title);
                    if(item.Key!=group.Entry&&item.Key!=group.Toggle)caption+="  ›  "+MenuText(item.Title);
                    rows.Add(Button("Find/"+item.Key,caption+"  ›"));
                }
                if(results.Length==0)rows.Add(Label("Empty",T("全部分类中没有匹配项。","所有分類都沒有相符項目。","No matching settings.","該当する設定はありません。")));
            }
            string scrollKey=searchText.Length!=0?"SearchResults":"CategoryItems/"+active.Id;
            string focus=focusItem.Length==0?"":"Row/"+focusItem;
            if(menuItems.TryGetValue(focusItem,out var target)&&(focusItem==target.Position.Group.Entry||focusItem==target.Position.Group.Toggle))
                focus="Module/"+ModuleId(target);
            if(focusItem.StartsWith("Fold/",StringComparison.Ordinal))focus=focusItem;
            if(focusItem==resourceReturnField&&focusItem.StartsWith("field:",StringComparison.Ordinal))
                focus=displayedFields.Keys.FirstOrDefault(k=>k.StartsWith("Select/"+focusItem.Substring(6)+"@",StringComparison.Ordinal))??focus;
            right.Add(new ViewComponent(scrollKey,ComponentKind.Scroll,children:rows,resource:focus));
        }
        if(external==null)right.Add(Label("ReturnHint","Esc  "+(detailOpen||searchText.Length!=0||returnQuery.Length!=0?T("返回","返回","Back","戻る"):T("关闭设置","關閉設定","Close settings","設定を閉じる"))));
        string? back=detailOpen?"Back":chooseContext?"ShowScopes":searchText.Length!=0?"DirectorySearch":returnQuery.Length!=0?"Results":null;
        return GuiControls.SettingsColumns(new ViewComponent("Rail",ComponentKind.Column,children:rail),
            new ViewComponent("Content",ComponentKind.Column,children:right),back);
    }
    private bool Matches(MenuItem i)=>SettingsDirectory.Matches(searchText,MenuText(i.Title),MenuHint(i),MenuText(i.Position.Category.Title),MenuText(i.Position.Group.Title),i.Key,i.Title,i.Hint,i.Position.Item.Terms,
        i.Position.Category.Title,i.Position.Group.Title,i.Field?.Title,i.Tool?.Title,i.Field==null?null:string.Join(" ",i.Field.Choices));
    private string Caption(MenuItem item)=>item.Hint.Length==0?MenuText(item.Title):MenuText(item.Title)+"\n"+MenuHint(item);
    private string ScopeTitle(ScopeKind kind)=>kind switch
    {
        ScopeKind.Battle=>T("本场战斗","本場戰鬥","This battle","この戦闘"),
        ScopeKind.Adventure=>T("当前冒险","目前冒險","This adventure","この冒険"),
        ScopeKind.Lobby=>T("当前房间","目前房間","This room","このルーム"),
        _=>T("本次运行","本次執行","This session","今回の起動中")
    };
    private static bool Orphan(SettingSnapshot field)=>!field.DeclarationAvailable&&field.PlayerJson!=null;
    private void UnavailableFields(List<ViewComponent> rows)
    {
        foreach(var field in settingsSnapshot.Where(Orphan))
        {
            string key="Reset/"+field.Key+"@"+editGeneration+"/"+field.Revision.Value+"/"+field.DeclarationRevision.Value;
            displayedFields.Add(key,field);
            rows.Add(GuiControls.SettingsRow("Row/"+field.Key,GuiControls.SettingsLabel("Name/"+field.Key,field.Title),
                Button(key,T("清除选择","清除選擇","Clear choice","選択を解除"),field.CanWrite)));
        }
        if(rows.Count==0)rows.Add(Label("EmptyUnavailable",T("没有失效的设置","沒有失效的設定","No unavailable settings","利用できない設定はありません")));
    }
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
        if(shared)label+="\n"+(request?MenuText("向主机申请"):T("主机共享","主機共用","Shared by host","ホストが共有"));
        if(field.Kind==SettingValueKind.Resource)
        {
            ResourceRow(rows,item,label,Key,edit);
            return;
        }
        if(!field.DeclarationAvailable||!field.SelectedSourceAvailable)label+="\n"+SourceUnavailable;
        bool mediaSetting=MediaSetting(field,out var slot);
        if(mediaSetting&&field.EffectiveJson!=null)label+="\n"+MediaSummary(field.Key,slot,value);
        var line=new List<ViewComponent>{GuiControls.SettingsLabel("Name/"+item.Key,label)};
        if(mediaSetting)line.Add(Button(Key("Manage"),T("管理","管理","Manage","管理"),edit&&MediaTool()!=null));
        else if(field.Kind==SettingValueKind.Boolean)line.Add(GuiControls.Switch(Key("Toggle"),SettingValue(field.Key,field.EffectiveJson),value=="true",edit));
        else if(field.Choices.Count==2)
            line.Add(GuiControls.Segments("Options/"+item.Key,field.Choices.Select((choice,index)=>
                GuiControls.Choice(Key("Option"+index),choice,field.SelectedSourceAvailable&&value==choice,edit)).ToArray()));
        else if(field.Choices.Count!=0)
            line.Add(Button(Key("Select"),value+"  ›",edit));
        else line.Add(new ViewComponent(Key("Edit"),ComponentKind.ConfirmedInput,value,enabled:edit,accessibleName:MenuText(item.Title)));
        rows.Add(GuiControls.SettingsRow("Row/"+item.Key,line.ToArray()));
        if(field.PlayerJson!=null)rows.Add(Button(Key("Reset"),ResetText+" · "+MenuText(item.Title),field.CanWrite||request));
    }
    internal Func<Func<Result<Unit>>,Result<Unit>>? GuardDetailExit;
    private Result<Unit> DirectoryClick(ViewContext ctx,ViewAction action)
    {
        string key=action.Key;
        if(GuardDetailExit!=null&&(key is "Back" or "DirectorySearch" or "Results"||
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
        if(resourceEditor==null&&detailId!="page:shared")resourceReturnField=null;
        if(key.StartsWith("Fold/",StringComparison.Ordinal))
        {
            string id=key.Substring(5);
            if(!menuItems.Values.Any(i=>ModuleId(i)==id))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该工具已退出。");
            StopMedia();string fold=category+"/"+id;
            if(!expanded.Add(fold))expanded.Remove(fold);
            focusItem=key;return Refresh();
        }
        if(key=="ShowScopes"){chooseContext=!chooseContext;return Refresh();}
        if(key.StartsWith("Scope/",StringComparison.Ordinal)){searchSession++;chooseContext=false;return Click(ctx,action);}
        if(key.StartsWith("Category/",StringComparison.Ordinal))
        {
            searchSession++;LeaveDetail();category=key.Substring(9);focusItem=searchText=returnQuery=status="";return Refresh();
        }
        if(resourceEditor!=null)return ResourceInput(resourceEditor,action);
        if(materials!=null)
        {
            if(key!="Back")return MaterialsInput(materials,action);
            StopMedia();materials=null;status="";editGeneration++;
            return Refresh();
        }
        if(key=="BrowseMaterials"&&detailId=="page:sources")
        {
            var loaded=LoadMaterials(false);
            return loaded.IsSuccess?Refresh():ResourceError(loaded.Error.Code);
        }
        if(key=="DirectorySearch")
        {StopMedia();if(detailId.Length>0)LeaveDetail();searchText=action.Value??"";focusItem=returnQuery=status="";return Refresh();}
        if(key=="Results"){searchSession++;StopMedia();searchText=returnQuery;returnQuery=focusItem="";return Refresh();}
        if(key=="Back"&&detailId=="page:presets"&&presetPage!=PresetPage.Library)return PresetBack();
        if(key=="Back"){LeaveDetail();status="";return Refresh();}
        if(key.StartsWith("Find/",StringComparison.Ordinal)||key.StartsWith("Open/",StringComparison.Ordinal))
        {
            if(!menuItems.TryGetValue(key.Substring(5),out var item))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"工具目录已更新。");
            StopMedia();focusItem=item.Key;status="";
            if(key.StartsWith("Find/",StringComparison.Ordinal))
            {
                searchSession++;category=item.Position.Category.Id;expanded.Add(category+"/"+ModuleId(item));
                returnQuery=searchText;searchText="";return Refresh();
            }
            if(item.Tool!=null)return directory.OpenTool(item.Tool);
            detailId=item.Key;
            if(detailPages.TryGetValue(detailId,out var controller)&&controller.Enter!=null&&(!controller.NeedsPresets||tools.On(context,"Presets")))
            {
                var opened=controller.Enter();
                if(!opened.IsSuccess){status=opened.Error.Message;Refresh();return opened;}
            }
            return Refresh();
        }
        if(key.StartsWith("Edit/",StringComparison.Ordinal)||key.StartsWith("Toggle/",StringComparison.Ordinal)||
           key.StartsWith("Manage/",StringComparison.Ordinal)||
           key.StartsWith("Option0/",StringComparison.Ordinal)||key.StartsWith("Option1/",StringComparison.Ordinal)||
           key.StartsWith("Select/",StringComparison.Ordinal)||key.StartsWith("Preview/",StringComparison.Ordinal)||key.StartsWith("Reset/",StringComparison.Ordinal))
        {
            if(!displayedFields.TryGetValue(key,out var field))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置已更新，请重新确认。");
            if(key.StartsWith("Manage/",StringComparison.Ordinal))return ManageMedia(field);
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
        ResetPlan();requestedField=data;
        previewPlan=plan.Value;RefreshPreviewChanges(plan.Value);
        focusItem="field:"+field.Key;detailId="page:shared";return Refresh();
    }
}
