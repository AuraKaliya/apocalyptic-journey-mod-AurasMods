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
        detailPages.Add("page:records",("数据记录",false,RecordingRows,null));
        detailPages.Add("page:logs",("文件日志",false,LogRows,OpenLogForm));
    }
    private IGuiSettingsDirectory directory=null!;
    private IDisposable? menuWatch;
    private bool homeVisible;
    private string category="",searchText="",focusItem="",detailId="";
    private ScopeRef? fieldChoice;
    private IDisposable? choiceLifetime;
    private IReadOnlyList<SettingSnapshot> settingsSnapshot=Array.Empty<SettingSnapshot>();
    private PresetData? requestedField;
    private readonly GuiPicker fields=new();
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
        if(resetCategory){category=layout.Initial;query=sourceOwner="";sourcePage=sourceKind=0;expanded.Clear();}
        LeaveDetail();
        fields.Close();searchText=focusItem=categoryFocus="";searchExpanded.Clear();searchCollapsed.Clear();displayedFields.Clear();menuItems.Clear();
    }
    private void LeaveDetail()
    {
        fields.Close();
        if(fieldChoice.HasValue)
        {
            fieldChoice=null;
            choiceLifetime?.Dispose();choiceLifetime=null;
        }
        LeavePresets();
        directory?.ReturnFromTool();
        detailId="";resourceEditor=null;materials=null;StopMedia();ResetPlan();
    }
    private ViewComponent RenderDirectory(ViewContext ctx)
    {
        if(!homeVisible||!open)return new ViewComponent("Hidden",ComponentKind.Hidden);
        fields.BeginFrame();language=ctx.Language;
        menuItems.Clear();displayedFields.Clear();tagActions.Clear();displayedResources.Clear();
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
        if(materials!=null)return DrawMaterials(right,ctx.DetailPageSize(GuiDetailLayout.Resources));
        if(external!=null)
        {
            // Core hosts the inline tool independently. Keep the directory route active until it returns.
            right.Add(Button("Back",T("返回","返回","Back","戻る")));
            return GuiControls.SettingsColumns(new ViewComponent("Rail",ComponentKind.Column,children:rail),
                new ViewComponent("Content",ComponentKind.Column,children:right),"Back");
        }
        if(detail!=null||detailId=="page:shared")return RenderDetail(MenuText(detail?.Title??"向主机申请"));
        string title=MenuText(searchText.Length!=0?"搜索结果":active.Title);
        var activeScopes=SceneScopes();
        if(activeScopes.IsSuccess&&activeScopes.Value.Count>1)
        {
            right.Add(GuiControls.TableRow("Header",GuiControls.Heading("PageTitle",title),
                fields.Field("ShowScopes",ScopeTitle(context.Kind),()=>activeScopes.Value.Select(s=>
                    GuiControls.Choice("Scope/"+s.Kind,ScopeTitle(s.Kind),s.Equals(context))),language:language)));
        }
        else right.Add(GuiControls.Heading("PageTitle",title));
        right.Add(GuiControls.Search("DirectorySearch",searchText,T("搜索全部分类","搜尋全部分類","Search all categories","すべてのカテゴリを検索"),searchSession));
        var rows=new List<ViewComponent>();
        DrawModules(rows,active);
        string scrollKey=searchText.Length!=0?"SearchResults":"CategoryItems/"+active.Id;
        string focus=focusItem.Length==0?"":"Row/"+focusItem;
        if(menuItems.TryGetValue(focusItem,out var target)&&(focusItem==target.Position.Group.Entry||focusItem==target.Position.Group.Toggle))
            focus=focusItem==target.Position.Group.Entry?"Open/"+focusItem:"Module/"+ModuleId(target);
        if(focusItem.StartsWith("Fold/",StringComparison.Ordinal))focus=focusItem;
        if(focusItem==resourceReturnField&&focusItem.StartsWith("field:",StringComparison.Ordinal))
            focus=displayedFields.Keys.FirstOrDefault(k=>k.StartsWith("Select/"+focusItem.Substring(6)+"@",StringComparison.Ordinal))??focus;
        right.Add(new ViewComponent(scrollKey,ComponentKind.Scroll,children:rows,resource:focus));
        string? back=fields.EndFrame()??(searchText.Length!=0?"DirectorySearch":null);
        right.Add(Label("ReturnHint",status.Length>0?status:"Esc  "+(back!=null?T("返回","返回","Back","戻る"):T("关闭设置","關閉設定","Close settings","設定を閉じる"))));
        return GuiControls.SettingsColumns(new ViewComponent("Rail",ComponentKind.Column,children:rail),
            new ViewComponent("Content",ComponentKind.Column,children:right),back);
    }

    private ViewComponent RenderDetail(string title)
    {
        var content=new List<ViewComponent>();
        if(detailPages.TryGetValue(detailId,out var controller))controller.Draw(content);
        else if(detailId=="page:shared")Presets(content);
        bool library=detailId=="page:presets",nested=library&&presetPage!=PresetPage.Library;
        var commands=content.FirstOrDefault(c=>c.Key is "NameActions" or "PresetActions");
        if(commands!=null)content.Remove(commands);
        var close=Button(nested?"CloseDetail":"Back",T("关闭","關閉","Close","閉じる"));
        ViewComponent? back=nested?Button("Back",T("返回","返回","Back","戻る")):null;
        if(commands?.Key=="NameActions")
        {
            back=commands.Children.First(c=>c.Key=="Back");
            commands=GuiControls.TableRow("NameActions",commands.Children.Where(c=>c.Key!="Back").ToArray());
        }
        var caption=GuiControls.Heading("PageTitle",title);
        if(detailId is "page:records" or "page:logs")caption=FormTitle(caption);
        var heading=GuiControls.DetailHeader("DetailHeader",caption,close,back);
        ViewComponent header=heading;
        string backKey="Back";
        bool browser=library&&presetPage is (PresetPage.Library or PresetPage.Selected)&&presets.CanManagePresets&&
            tools.On(context,"Presets")&&scopes.HasLocalPlayer&&!listError.HasValue;
        if(browser)
        {
            var prompt=T("搜索预设名称","搜尋預設名稱","Search presets","プリセットを検索");
            var count=GuiDirectory.Filter(presetEntries,presetQuery,item=>item.Document).Length;
            header=GuiControls.DetailBlock("PresetHeader","detail.header",heading,
                GuiControls.DetailLine("PresetFilters","detail.filters",GuiControls.Search("PresetQuery",presetQuery,prompt,searchSession),
                    GuiControls.Label("PresetCount",count+" / "+presetEntries.Count)));
            if(presetQuery.Length>0)backKey="PresetQuery";
        }
        if(detailId=="page:sources"&&content.Count>0&&content[0].Kind==ComponentKind.Search)
        {
            var search=content[0];content.RemoveAt(0);
            header=GuiControls.DetailBlock("SourcesHeader","detail.header",heading,
                GuiControls.DetailLine("SourcesFilter","detail.filters",search,Button("BrowseMaterials",MenuText("创作素材"))));
            if(search.Text.Length!=0)backKey=search.Key;
        }
        var layoutKind=detailId switch
        {
            "page:shared" or "page:import"=>GuiDetailLayout.Comparison,
            "page:presets" when presetPage==PresetPage.Preview=>GuiDetailLayout.Comparison,
            "page:presets" when browser=>GuiDetailLayout.Objects,
            "page:sources"=>GuiDetailLayout.Resources,
            _=>GuiDetailLayout.Form
        };
        var body=detailId switch
        {
            "page:records"=>GuiControls.List("Detail/page:records",new[]{GuiControls.DetailBlock("RecordSheet","detail.sheet",content.ToArray())}),
            "page:logs"=>LogBody(content),
            "page:presets" when browser=>PresetBrowser(content),
            _=>new ViewComponent("Detail/"+detailId+(library?"/"+presetPage:""),ComponentKind.Scroll,
                children:content,resource:library?presetFocus:"")
        };
        if(status.Length>0)commands=new ViewComponent("DetailFooter",ComponentKind.Column,
            children:commands==null?new[]{Label("Notice",status)}:new[]{Label("Notice",status),commands});
        return GuiControls.Detail("SettingsDetail/"+detailId,layoutKind,header,body,commands,fields.EndFrame()??backKey,
            fields.Trigger!=null?T("收起选项","收合選項","Close menu","メニューを閉じる"):backKey!="Back"?T("清空搜索","清空搜尋","Clear search","検索をクリア"):
            nested?null:T("返回妙妙工具","返回妙妙工具","Back to tools","ツールに戻る"));
    }
    private bool Matches(MenuItem i)=>SettingsDirectory.Matches(searchText,MenuText(i.Title),MenuHint(i),MenuText(i.Position.Category.Title),MenuText(i.Position.Group.Title),i.Key,i.Title,i.Hint,i.Position.Item.Terms,
        i.Position.Category.Title,i.Position.Group.Title,i.Field?.Title,i.Tool?.Title,
        i.Key=="page:sources"?"创作素材 "+MenuText("创作素材"):null,
        i.Position.Group.Entry=="page:logs"&&i.Key!="page:logs"&&i.Key!=i.Position.Group.Toggle?LogGroupTitle(LogGroup(i)):null,
        i.Field is {} field?string.Join(" ",field.Choices.Select(choice=>choice+" "+ChoiceTitle(field,choice))):null);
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
        bool sheet=detailId is "page:records" or "page:logs";
        string label=sheet?FormCaption(item):Caption(item);
        if(shared)label+="\n"+(request?MenuText("向主机申请"):T("主机共享","主機共用","Shared by host","ホストが共有"));
        if(field.Kind==SettingValueKind.Resource)
        {
            ResourceRow(rows,item,label,Key,edit);
            return;
        }
        if(!field.DeclarationAvailable||!field.SelectedSourceAvailable)label+="\n"+SourceUnavailable;
        bool mediaSetting=MediaSetting(field,out var slot);
        if(mediaSetting&&field.EffectiveJson!=null)label+="\n"+MediaSummary(field.Key,slot,value);
        ViewComponent Restore()=>GuiControls.ToolRestore(Button(Key("Reset"),ResetText+" · "+MenuText(item.Title),edit));
        if(IsEngineType(item))
        {
            var option=GuiControls.CheckBox(Key("Toggle"),label,value=="true",edit);
            if(sheet)rows.Add(field.PlayerJson==null?option:GuiControls.DetailLine("Row/"+item.Key,"detail.check",option,Restore()));
            else rows.Add(GuiControls.SettingsRow("Row/"+item.Key,field.PlayerJson==null?new[]{option}:new[]{option,Restore()}));
            return;
        }
        if(detailId=="page:logs"&&TagField(rows,field,item,label,value,edit,Key,Restore))return;
        var line=new List<ViewComponent>{GuiControls.SettingsLabel("Name/"+item.Key,label)};
        if(mediaSetting)line.Add(Button(Key("Manage"),T("管理","管理","Manage","管理"),edit&&MediaTool()!=null));
        else if(field.Kind==SettingValueKind.Boolean)line.Add(GuiControls.Switch(Key("Toggle"),SettingValue(field.Key,field.EffectiveJson),value=="true",edit));
        else if(field.Choices.Count==2||field.Choices.Count==3&&field.Key is ("Core/Records.Detail" or "Core/Diagnostics.Mode"))
            line.Add(GuiControls.Segments("Options/"+item.Key,field.Choices.Select((choice,index)=>
                GuiControls.Choice(Key("Option"+index),ChoiceTitle(field,choice),field.SelectedSourceAvailable&&value==choice,edit)).ToArray()));
        else if(field.Choices.Count!=0)
            line.Add(fields.Field(Key("Select"),ChoiceTitle(field,value),()=>field.Choices.Select((choice,index)=>
                GuiControls.Choice(Key("Option"+index),ChoiceTitle(field,choice),field.SelectedSourceAvailable&&value==choice)),edit,language));
        else if(BoundedInteger(field))
            line.Add(NumberField(field,Key,value,edit));
        else line.Add(new ViewComponent(Key("Edit"),ComponentKind.ConfirmedInput,value,enabled:edit,accessibleName:MenuText(item.Title)));
        if(sheet&&FormAside(field) is {} aside)
        {
            if(field.Kind==SettingValueKind.Boolean)
                line[0]=GuiControls.DetailBlock("Caption/"+item.Key,"detail.preference",line[0],aside);
            else line.Add(aside);
        }
        if(field.PlayerJson!=null)line.Add(Restore());
        rows.Add(GuiControls.SettingsRow("Row/"+item.Key,line.ToArray()));
    }
    internal Func<Func<Result<Unit>>,Result<Unit>>? GuardDetailExit;
    private Result<Unit> DirectoryClick(ViewContext ctx,ViewAction action)
    {
        string key=action.Key;
        if(GuardDetailExit!=null&&(key is "Back" or "CloseDetail" or "DirectorySearch"||
            key.StartsWith("Category/",StringComparison.Ordinal)||key.StartsWith("Scope/",StringComparison.Ordinal)||
            key.StartsWith("Open/",StringComparison.Ordinal)))
            return GuardDetailExit(()=>Navigate(ctx,action));
        return Navigate(ctx,action);
    }
    private Result<Unit> Navigate(ViewContext ctx,ViewAction action)
    {
        if(!open||!homeVisible||choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请先完成当前输入。");
        if(!Nullable.Equals(displayedPlayer,scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前玩家已切换，请重新确认。");
        string key=action.Key;
        if(resourceEditor==null&&detailId!="page:shared")resourceReturnField=null;
        if(fields.Handle(key,action.Value))return Refresh();
        if(tagActions.TryGetValue(key,out var tags))return tags(action.Value);
        if(key.StartsWith("Fold/",StringComparison.Ordinal))
        {
            string id=key.Substring(5);
            if(!menuItems.Values.Any(i=>ModuleId(i)==id))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该工具已退出。");
            StopMedia();string fold=category+"/"+id;
            if(searchText.Length==0)
            {
                if(!expanded.Add(fold))expanded.Remove(fold);
            }
            else
            {
                bool wasOpen=visibleSearchDetails.Contains(id);
                if(wasOpen){searchExpanded.Remove(id);searchCollapsed.Add(id);}
                else {searchCollapsed.Remove(id);searchExpanded.Add(id);}
            }
            focusItem=key;return Refresh();
        }
        if(key.StartsWith("Scope/",StringComparison.Ordinal)){searchSession++;return Click(ctx,action);}
        if(key.StartsWith("Category/",StringComparison.Ordinal))
        {
            searchSession++;LeaveDetail();category=key.Substring(9);focusItem=searchText=categoryFocus=status="";searchExpanded.Clear();searchCollapsed.Clear();return Refresh();
        }
        if(resourceEditor!=null)return ResourceInput(resourceEditor,action);
        if(materials!=null)
        {
            if(key=="CloseMaterials"){LeaveDetail();status="";return Refresh();}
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
        {
            StopMedia();
            string next=action.Value??"";
            if(searchText.Length==0&&next.Length!=0)categoryFocus=focusItem;
            if(next!=searchText){searchExpanded.Clear();searchCollapsed.Clear();}
            searchText=next;
            focusItem=next.Length==0?categoryFocus:"";status="";
            return Refresh();
        }
        if(key=="Back"&&detailId=="page:presets"&&presetPage!=PresetPage.Library)return PresetBack();
        if(key is "Back" or "CloseDetail"){LeaveDetail();status="";return Refresh();}
        if(key.StartsWith("LogGroup/",StringComparison.Ordinal))return SwitchLogGroup(key.Substring(9));
        if(key.StartsWith("Open/",StringComparison.Ordinal))
        {
            if(!menuItems.TryGetValue(key.Substring(5),out var item))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"工具目录已更新。");
            StopMedia();status="";
            if(detailId=="page:logs"&&item.Tool!=null)logFocus=item.Key;
            else focusItem=item.Key;
            if(item.Tool!=null&&MediaEditor!=null&&(item.Key=="tool:AuraTools/Media"||
                item.Position.Category.Id=="media"&&item.Key.StartsWith("tool:AuraTools/Media.",StringComparison.Ordinal)))
                return MediaEditor.OpenFromSetting(directory,item.Tool,context,null);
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
           key.StartsWith("Decrease/",StringComparison.Ordinal)||key.StartsWith("Increase/",StringComparison.Ordinal)||
           key.StartsWith("Unlimited/",StringComparison.Ordinal)||key.StartsWith("Option",StringComparison.Ordinal)||
           key.StartsWith("Manage/",StringComparison.Ordinal)||
           key.StartsWith("Select/",StringComparison.Ordinal)||key.StartsWith("Preview/",StringComparison.Ordinal)||key.StartsWith("Reset/",StringComparison.Ordinal))
        {
            if(!displayedFields.TryGetValue(key,out var field))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置已更新，请重新确认。");
            if(key.StartsWith("Manage/",StringComparison.Ordinal))return ManageMedia(field);
            if(detailId=="page:logs"&&menuItems.TryGetValue("field:"+field.Key,out var target)&&IsEngineType(target))logFocus=target.Key;
            status="";
            var result=EditField(key.Substring(0,key.IndexOf('/')),field,action.Value);
            if(!result.IsSuccess&&status.Length==0)
            {
                status=ApplyError(result.Error.Code);
                Refresh();
            }
            return result;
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
