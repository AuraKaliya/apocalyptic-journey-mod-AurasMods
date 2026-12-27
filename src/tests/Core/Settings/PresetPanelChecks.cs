using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation;
using Aura.Core.State.Files;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class PresetPanelChecks
{
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
    private static void Require(bool value,string reason){if(!value)throw new InvalidOperationException(reason);}

    // Use the real fifth tab, its actual input bindings, and the same provider-bound file service as the module.
    internal static void Run(RoundServices world,ICoreSession ui,string root,Func<ViewHost.Instance> current)
    {
        Require(FileSelection.IsCancelled(new CoreError(CoreErrorCode.SourceUnavailable,"User cancelled","selection.cancelled",null,null))&&
            !FileSelection.IsCancelled(new CoreError(CoreErrorCode.SourceUnavailable,"已取消选择。")),
            "A translated cancellation must remain distinct from a file read error.");
        var runtime=world.Scopes.Root;
        var owner=world.Scopes.LocalPlayer;
        var manager=Ok(ui.GetService<ISystemFileManagementApi>());
        var settings=Ok(ui.GetService<ISettingsApi>());
        const string personal="AuraTools/ListPublishedResources";
        const string shared="Scopes/Runtime";
        SystemFileId Id(string name)=>new("Preset",name,owner);
        SystemFileEntry[] List()=>Ok(manager.ListSystemFiles(runtime,"Preset",owner)).ToArray();
        SystemFileEntry Entry(string name)=>List().Single(item=>item.Document==name);
        string PathFor(string name)=>Path.Combine(root,SystemFileStore.Relative("AuraTools",Id(name)));
        string? Value(string key)=>Ok(settings.GetEffectiveSetting(key,runtime)).PlayerJson;
        ViewComponent Node(string key)=>current().Components[key];
        void Press(string key,string? value=null,[System.Runtime.CompilerServices.CallerLineNumber]int number=0)
        {
            var action=world.Views.Input(current(),key,value);
            Require(action.IsSuccess,action.IsSuccess?"":number+" / "+key+" / "+action.Error.Message+" / "+string.Join(", ",current().Components.Keys.Where(k=>k.StartsWith("Preset"))));
            if(key.StartsWith("Category/",StringComparison.Ordinal))
                foreach(var k in current().Components.Keys.Where(k=>k.StartsWith("Fold/",StringComparison.Ordinal)).ToArray())
                    if(!current().Components[k].Selected)Ok(world.Views.Input(current(),k));
        }
        void Back(){Require(current().Root.DetailBackKey=="Back"&&current().Root.DetailLayout.HasValue&&!current().Components.ContainsKey("Rail"),"Preset page lost its native back target or retained the settings directory.");Press("Back");}
        void Open()=>Press("Open/page:presets");
        ViewComponent Row(string name)=>current().Components.Values.Single(c=>c.Resource=="detail.selection/Catalog"&&c.Text.Split('\n')[0]==name);
        void Select(string name)=>Press(Row(name).Key);
        void Copy(string name){Press("PresetManage");Press("PresetCopy");Press("CopyName",name);Press("ConfirmName");}
        void Recreate(string name,string from)
        {
            var old=Entry(name);var source=Entry(from);
            Ok(manager.DeleteSystemFile(runtime,Id(name),old.Revision,old.Digest));
            Ok(manager.DuplicateSystemFile(runtime,Id(from),source.Revision,source.Digest,name));
            Require(Entry(name).Revision.Equals(old.Revision)&&Entry(name).Digest!=old.Digest,"Recreation did not replace the original at the same revision.");
        }
        Press("Category/all");
        foreach(var (language,title,hint,prompt,empty) in new[]{
            ("en","All","Show the resource list on the sources page.","Search all categories","No matching settings."),
            ("ja","すべて","提供元のページに素材一覧を表示します。","すべてのカテゴリを検索","該当する設定はありません。"),
            ("zh-Hant","全部","在來源頁顯示資源清單。","搜尋全部分類","所有分類都沒有相符項目。"),
            ("zh-CN","全部","在来源页显示资源清单。","搜索全部分类","全部分类中没有匹配项。")})
        {
            world.Views.Language=language;
            Require(Node("PageTitle").Text==title&&Node("Name/field:"+personal+"/Hint").Text==hint&&Node("DirectorySearch").AccessibleName==prompt,
                "Home title, hint or search prompt did not follow the selected language.");
            Press("DirectorySearch","___no_match___");Require(Node("Empty").Text==empty,"Search retained a hard-coded message.");
            Require(current().Root.Resource=="DirectorySearch"&&!current().Components.ContainsKey("ClearSearch"),
                "The search clear action must belong to the search box.");
            Press("DirectorySearch","");
        }
        Open();
        Require(Node("SavePreset").ActionRole==GuiActionRole.Primary&&current().Components.ContainsKey("PresetLibraryEmpty"),
            "The library did not offer a named save in its empty state.");
        Press("SavePreset");Press("SaveName","轻装");
        world.Views.Language="en";
        Require(Node("SaveName").Text=="轻装"&&Node("ConfirmName").Text=="Confirm"&&Node("Back").Text=="Cancel",
            "Rebinding the form lost the typed name or the localized actions.");
        world.Views.Language="zh-CN";Press("ConfirmName");
        Require(Entry("轻装").IsReadable&&Row("轻装").Selected&&Node("Detail/page:presets/Library").Resource==Row("轻装").Key,
            "The newly saved preset was not selected and focused.");
        Require(!current().Components.ContainsKey("PresetDelete")&&!current().Components.ContainsKey("PresetName"),
            "The list exposed management actions or a shared editing field.");

        Press("PresetQuery","不匹配的方案");Require(current().Components.ContainsKey("PresetNoMatch")&&!current().Components.Values.Any(c=>c.Resource=="detail.selection/Catalog"),"Empty search exposed a stale preset.");
        Press("PresetQuery","轻");Require(Row("轻装").Selected&&current().Root.DetailBackKey=="PresetQuery","Search lost selection or clear action.");
        Press("PresetQuery","");
        Select("轻装");
        Require(current().Components.ContainsKey("PresetManage")&&!current().Components.ContainsKey("PresetDelete"),"Preset selection exposed deletion.");
        Press("PresetManage");
        CardStudioChecks.Capture(current().Root,"PresetMenu");
        Require(Node("SelectedName").Text=="轻装"&&Node("PresetDelete").ActionRole==GuiActionRole.Danger,
            "The selected original is not named on its management page.");
        Press("PresetRename");
        var edit=current();var draft=new DraftInput(Node("RenameName").Text);
        void Blur(string value)
        {
            Require(draft.Changed(value),"A second end-edit restoring the initial value was lost.");
            Ok(world.Views.Input(edit,"RenameName",value));draft.Accept(value);
        }
        Blur("未提交");Blur("轻装");
        var same=world.Views.Input(edit,"ConfirmName");
        Require(!same.IsSuccess&&same.Error.Code==CoreErrorCode.InvalidInput&&Node("RenameName").Text=="轻装"&&Entry("轻装").IsReadable,
            "The first draft was committed after the second edit restored the original.");
        Press("RenameName","取消的名称");Back();
        Require(Node("Detail/page:presets/Selected").Resource=="PresetManage"&&List().Length==1&&Entry("轻装").IsReadable,
            "Back committed a rename or lost the triggering action.");
        Press("PresetManage");Press("PresetCopy");Require(Node("CopyName").Text=="","Copy inherited a rename draft.");
        Press("CopyName","备用");Press("ConfirmName");Select("备用");Press("PresetLoad");Back();Press("PresetManage");Press("PresetRename");Press("RenameName","轻装");
        var duplicate=world.Views.Input(current(),"ConfirmName");
        Require(!duplicate.IsSuccess&&duplicate.Error.Code==CoreErrorCode.Conflict&&List().Length==2&&Node("RenameName").Text=="轻装",
            "A conflicting rename overwrote a preset or discarded the draft.");
        Press("RenameName","出发");Press("ConfirmName");
        Require(Entry("出发").IsReadable&&!List().Any(e=>e.Document=="备用")&&!current().Components.ContainsKey("ResumePreview"),
            "Rename did not move the selected original or left an obsolete preview.");

        Back();
        // Use the real saved settings. A proposed reset may resolve to a lower layered default.
        const string logs="Core/Diagnostics.Retained",replays="Core/Records.MaxReplays",queue="Core/Diagnostics.Capacity";
        Write(ui,runtime,owner,(logs,"11"),(replays,"21"),(queue,"128"));
        Open();Press("SavePreset");Press("SaveName","保留数量");Press("ConfirmName");Back();
        Write(ui,runtime,owner,(logs,"12"),(replays,"20"),(queue,"1024"));
        Open();Select("保留数量");Press("PresetLoad");
        Require(Node("LogRetentionWarning").Text.Contains("历史日志")&&!current().Components.ContainsKey("RetentionWarning")&&
            Node("Pick/"+queue).Selected&&Value(logs)=="12","A preset mixed up queue changes, log loss and higher replay limits.");
        Press("Pick/"+logs);
        Require(!current().Components.ContainsKey("LogRetentionWarning")&&Node("Apply/Personal").Enabled,
            "An unselected log limit or a lower queue capacity still warned of file cleanup.");
        Press("Pick/"+logs);Press("Apply/Personal");
        Require(!world.Choices.Pending&&Value(logs)=="11"&&Value(replays)=="21"&&!current().Components.ContainsKey("LogRetentionWarning"),
            "The existing preset confirmation did not apply the selected log limit exactly once.");
        Press("CloseDetail");
        Open();Select("轻装");Press("PresetLoad");
        Require(Node("LogRetentionWarning").Resource=="detail.warning"&&Node("RetentionWarning").Text.Contains("回放"),
            "Layered resets of both kinds of retention limit lacked separate consequences.");
        Press("Pick/"+replays);
        Require(!current().Components.ContainsKey("RetentionWarning")&&current().Components.ContainsKey("LogRetentionWarning"),
            "Unchecking replay cleanup also cleared the log loss warning.");
        Press("Pick/"+replays);Press("Apply/Personal");Press("CloseDetail");
        Require(!world.Choices.Pending&&Value(logs)==null&&Value(replays)==null&&Value(queue)==null,
            "Restoring retention defaults changed the preset confirmation workflow.");
        Open();Select("保留数量");Press("PresetManage");Press("PresetDelete");Ok(world.Choices.Input(world.Choices.Active!,"delete"));Back();
        Press(current().Components.Keys.Single(k=>k.StartsWith("Toggle/"+personal+"@",StringComparison.Ordinal)));
        Press("Category/extensions");
        Press(current().Components.Keys.Single(k=>k.StartsWith("Edit/"+shared+"@",StringComparison.Ordinal)),"7");
        Press("Category/system");Open();Select("轻装");Press("PresetLoad");
        Require(Value(personal)=="false"&&Value(shared)=="7"&&Node("Pick/"+personal).Selected&&Node("Pick/"+shared).Selected&&
            Node("Pick/"+personal).ActionRole==GuiActionRole.CheckBox&&Node("Pick/"+shared).ActionRole==GuiActionRole.CheckBox,
            "Loading mutated live settings before confirmation or skipped a change.");
        string digest=Entry("轻装").Digest;
        foreach(var (language,title,reset) in new[]{("en","Preset library","Default"),("ja","プリセット一覧","既定値"),("zh-Hant","預設庫","預設"),("zh-CN","预设库","默认")})
        {
            world.Views.Language=language;
            Require(Node("PageTitle").Text==title&&Node("Pick/"+personal).Text.Contains(reset)&&
                !current().Components.Values.Any(c=>c.Text.Contains(personal)||c.Text.Contains(shared)||c.Text.Contains("修订")||c.Text.Contains(digest)),
                "A localized change preview leaked a key or file credential.");
        }
        Press("Pick/"+personal);
        Require(!Node("Apply/Personal").Enabled&&!world.Views.Input(current(),"Apply/Personal").IsSuccess,"An empty group could be applied.");
        Back();Back();Press("ResumePreview");
        Require(!Node("Pick/"+personal).Selected&&Node("Pick/"+shared).Selected,"Resume replaced the preview selection.");
        Press("Pick/"+personal);Press("Apply/Personal");
        Require(Value(personal)==null&&Value(shared)=="7"&&current().Components.ContainsKey("Result/Personal"),
            "Personal confirmation changed another group or lost its receipt.");
        Back();
        Require(Node("Detail/page:presets/Library").Resource=="ResumePreview","Resumed preview returned to a different preset.");
        Select("出发");Press("PresetManage");Press("PresetRename");Back();Back();Press("ResumePreview");
        Require(current().Components.ContainsKey("Result/Personal")&&!current().Components.ContainsKey("Pick/"+personal),
            "Opening a naming form cleared a committed group or made it writable again.");
        Press("Apply/Host");Require(Value(shared)==null,"Host confirmation did not apply the original reset.");
        Back();Back();
        Press(current().Components.Keys.Single(k=>k.StartsWith("Toggle/"+personal+"@",StringComparison.Ordinal)));
        Open();Select("出发");Press("PresetLoad");Recreate("出发","轻装");
        var stalePreview=world.Views.Input(current(),"Apply/Personal");
        Require(!stalePreview.IsSuccess&&stalePreview.Error.Code==CoreErrorCode.StaleRevision&&Value(personal)=="false",
            "An outdated preview applied settings from a replaced file.");
        Back();
        Require(current().Components.ContainsKey("SavePreset")&&!current().Components.ContainsKey("ResumePreview"),
            "Leaving an expired preview re-opened the invalid original.");
        Select("出发");Press("PresetLoad");Back();Back();Recreate("出发","轻装");
        world.Views.Language="en";
        Require(current().Components.ContainsKey("ResumePreview"),"Language-only rendering read a different file snapshot.");
        var resume=world.Views.Input(current(),"ResumePreview");
        Require(!resume.IsSuccess&&resume.Error.Code==CoreErrorCode.StaleRevision&&!current().Components.ContainsKey("ResumePreview"),
            "Resume silently rebound an obsolete preview to a file with the same name.");
        world.Views.Language="zh-CN";

        Select("出发");Press("PresetManage");Press("PresetCopy");Press("CopyName","过期副本");Recreate("出发","轻装");
        world.Views.Language="en";
        var staleCopy=world.Views.Input(current(),"ConfirmName");
        Require(!staleCopy.IsSuccess&&staleCopy.Error.Code==CoreErrorCode.StaleRevision&&!List().Any(i=>i.Document=="过期副本"),
            "A re-render silently rebound the copy to another original.");
        world.Views.Language="zh-CN";Back();Back();
        Press("SavePreset");Press("SaveName","出发");Press("ConfirmName");
        var update=world.Choices.Active!;Recreate("出发","轻装");
        var staleUpdate=world.Choices.Input(update,"update");
        Require(!staleUpdate.IsSuccess&&staleUpdate.Error.Code==CoreErrorCode.StaleRevision&&Entry("出发").Revision.Value==1,
            "A stale overwrite confirmation updated the replacement file.");
        Back();Select("出发");Press("PresetManage");Press("PresetDelete");
        var dialog=world.Choices.Active!;
        Require(dialog.Definition.Destructive&&dialog.Definition.DialogMessage!.Contains("出发")&&
            !dialog.Definition.AllowInspection&&!dialog.Definition.AllowReselect&&dialog.Definition.CanCancel&&
            dialog.Definition.Options.Select(o=>o.Id).SequenceEqual(new[]{"cancel","delete"}),
            "Delete did not offer one safe default followed by the destructive action.");
        Ok(world.Choices.Input(dialog,null));
        Press("PresetManage");Press("PresetDelete");Ok(world.Choices.Input(world.Choices.Active!,"cancel"));
        Require(Entry("出发").IsReadable,"Cancel or native back deleted a preset.");
        Press("PresetManage");Press("PresetDelete");dialog=world.Choices.Active!;Recreate("出发","轻装");
        var staleDelete=world.Choices.Input(dialog,"delete");
        Require(!staleDelete.IsSuccess&&staleDelete.Error.Code==CoreErrorCode.StaleRevision&&Entry("出发").IsReadable,
            "A stale delete removed a rebuilt file.");
        Back();Select("出发");Press("PresetManage");Press("PresetDelete");dialog=world.Choices.Active!;
        world.Views.Navigation!.HideSettings();world.Choices.Tick();
        Require(!world.Choices.Pending&&!world.Choices.Input(dialog,"delete").IsSuccess&&Entry("出发").IsReadable,
            "A closed page retained a destructive confirmation.");

        // Seed a future envelope and an unknown module in this test's own profile.
        var future=JObject.Parse(File.ReadAllText(PathFor("出发")));future["schemaVersion"]=99;
        File.WriteAllText(PathFor("出发"),future.ToString());
        var known=JObject.Parse(File.ReadAllText(PathFor("轻装")));
        ((JArray)known["payload"]!["modules"]!).Add(new JObject{["moduleId"]="Other",["payload"]=new JObject{["stamp"]=42}});
        File.WriteAllText(PathFor("轻装"),known.ToString());
        Ok(world.Views.Navigation.Settings());Open();
        Press(current().Components.Values.Single(c=>c.Resource=="detail.selection/Catalog"&&c.Text.StartsWith("出发",StringComparison.Ordinal)).Key);
        Require(current().Components.ContainsKey("Unreadable")&&!current().Components.ContainsKey("PresetLoad")&&
            !current().Components.ContainsKey("PresetRename")&&!current().Components.ContainsKey("PresetCopy"),
            "Unreadable presets could be loaded or copied.");
        Press("PresetDelete");Ok(world.Choices.Input(world.Choices.Active!,"delete"));
        Require(List().Length==1&&!File.Exists(PathFor("出发"))&&Entry("轻装").IsReadable,"Confirmed deletion targeted the wrong original.");
        Select("轻装");Press("PresetLoad");Back();Back();
        Press("SavePreset");Press("SaveName","轻装");Press("ConfirmName");Ok(world.Choices.Input(world.Choices.Active!,"update"));
        Require(!current().Components.ContainsKey("ResumePreview"),"Same-name update retained a stale preview.");
        Select("轻装");Copy("保留模块");
        foreach(string name in new[]{"轻装","保留模块"})
            Require((int?)JObject.Parse(File.ReadAllText(PathFor(name)))["payload"]!["modules"]![1]!["payload"]!["stamp"]==42,
                "Updating or duplicating a preset stripped the other module.");
        Select("保留模块");Press("PresetLoad");Back();Press("PresetManage");Press("PresetDelete");Ok(world.Choices.Input(world.Choices.Active!,"delete"));
        Require(!current().Components.ContainsKey("ResumePreview"),"Deleted original could still be previewed.");
        Back();
        void ToggleLibrary()=>Press(current().Components.Keys.Single(k=>k.StartsWith("Toggle/AuraTools/Tools.Presets@",StringComparison.Ordinal)));
        ToggleLibrary();
        Require(Node("Open/page:presets").Enabled,"Disabling a module should retain its settings route.");
        Open();
        Require(current().Components.ContainsKey("DisabledPresets")&&!current().Components.ContainsKey("SavePreset"),"An inactive library cannot apply a preset.");
        Require(current().Components.Values.Any(row=>row.Key.StartsWith("SavedPreset/",StringComparison.Ordinal)&&row.Text=="轻装"),
            "disabling the library hid existing personal presets");
        Back();
        ToggleLibrary();
        CheckMedia(world,ui,root,current);
        CheckShared(world,ui,root,current);
    }

    private static void Write(ICoreSession session,ScopeRef scope,OwnerRef owner,params (string Key,string Json)[] changes)
    {
        var api=Ok(session.GetService<ISettingsApi>());
        var operations=Ok(session.GetService<IOperationApi>());
        var tx=Ok(operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),owner,"PresetSettings"))).Transaction!;
        foreach(var pair in changes)
            Ok(api.SetPlayerOverride(tx,pair.Key,Ok(api.GetEffectiveSetting(pair.Key,scope)).Revision,pair.Json));
        var receipt=Ok(operations.Commit(tx));
        Require(receipt.Status==OperationStatus.Committed,"Fixture settings did not commit. "+receipt.Reason);
    }

    private static void CheckMedia(RoundServices world,ICoreSession ui,string root,Func<ViewHost.Instance> current)
    {
        // This runner loads AuraTools.Runtime, unlike the Core-only view contracts.
        MediaRestorationChecks.CheckMediaPanel(Path.Combine(root,"MediaDetail"));
        var artist=world.Bind("PresetArt","Portraits");
        var version=new Version(1,0,0);
        var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
        var directory=Path.Combine(root,"PresetArt");
        foreach(var id in new[]{"First","Second"})
        {
            string path="Resources/"+id+".bin",file=Path.Combine(directory,path);
            var bytes=AtomicFileStore.Utf8(id);
            AtomicFileStore.Write(file,bytes);
            files.Add(path,new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes)));
        }
        world.Content.AddPackage("PresetArt",version,directory,files);
        var presentation=Ok(artist.GetService<IPresentationApi>());
        var api=Ok(artist.GetService<ISettingsApi>());
        var resources=Ok(artist.GetService<IResourceApi>());
        foreach(var pair in new[]{("First","初雪"),("Second","春日")})
        {
            string path="Resources/"+pair.Item1+".bin";
            Ok(resources.RegisterResource(new ResourceDescriptor(pair.Item1,ResourceKind.Skin,version,path,files[path].Digest,ResourceSyncPolicy.SyncFromHost)
                .WithUsage(ResourceUse.RoleSkin)));
            Ok(presentation.RegisterPresentation(new PresentationDefinition(pair.Item1,pair.Item2,PresentationSlot.RoleSkin,"hero","PresetArt/"+pair.Item1)));
        }
        string Quote(string text)=>new JValue(text).ToString(Formatting.None);
        string art=Ok(api.RegisterSetting(new SettingSpec("Portrait","立绘",SettingValueKind.Resource,Quote("PresetArt/First"),
            resourceKinds:new[]{ResourceKind.Skin},resourceTarget:new ResourceTarget(ResourceUse.RoleSkin,"hero"))));
        string note=Ok(api.RegisterSetting(new SettingSpec("Note","留言",SettingValueKind.Text,Quote(""))));
        const string subjects="Core/Media.Subjects.RoleSkin",parameters="Core/Media.CardMaterial.Parameters";
        using(var malformed=Ok(api.PlanPresetImport(new PresetData(new[]{
            new PresetChange(subjects,Quote("{bad")),new PresetChange(parameters,Quote("{\"shape\": 5}")),
            new PresetChange(note,Quote("{bad"))}),world.Scopes.Root)))
            Require(malformed.Rows.All(r=>r.Key==note?r.Blocked==null:r.Blocked?.Code==CoreErrorCode.InvalidInput),
                "Malformed media maps must be blocked before applying without interfering with free text.");
        string message=new JObject{["备注"]="我的留言"}.ToString(Formatting.None);
        Write(ui,world.Scopes.Root,world.Scopes.LocalPlayer,(art,Quote("PresetArt/Second")),(note,Quote(message)),
            (subjects,Quote(new JObject{["hero"]="PresetArt/Second"}.ToString(Formatting.None))),
            (parameters,Quote(new JObject{["internal-style"]=new JObject{["hero"]=new JObject{["_Glow"]=3}}}.ToString(Formatting.None))));
        void Press(string key,string? value=null)
        {
            Ok(world.Views.Input(current(),key,value));
            if(key.StartsWith("Category/",StringComparison.Ordinal))
                foreach(var k in current().Components.Keys.Where(k=>k.StartsWith("Fold/",StringComparison.Ordinal)).ToArray())
                    if(!current().Components[k].Selected)Ok(world.Views.Input(current(),k));
        }
        string Field(string command,string id)=>current().Components.Keys.Single(k=>k.StartsWith(command+"/"+id+"@",StringComparison.Ordinal));
        Press("Category/extensions");
        Require(current().Components[Field("Edit",note)].Text==message,"An ordinary text setting that resembles JSON lost its editor.");
        Press("Category/media");
        Require(!current().Components.Keys.Any(k=>k.StartsWith("Fold/media/",StringComparison.Ordinal)),
            "An editor with its own window also expanded a second list of media fields.");
        Press("Open/tool:AuraTools/Media.Skin");
        var gallery=Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="MediaSettings"),world.Scopes.Root));
        Require(gallery.Components.ContainsKey("RoleGrid")&&gallery.Components["RoleImage/hero"].Resource=="PresetArt/Second",
            "The skin gear did not open the role gallery.");
        Ok(world.Views.Input(gallery,"Close"));
        Require(current().Components["CategoryItems/media"].Resource=="Open/tool:AuraTools/Media.Skin","Gear return lost focus.");
        Press("Category/system");
        Press("Open/tool:AuraTools/Media");
        ViewHost.Instance MediaView()=>Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="MediaSettings"),world.Scopes.Root));
        Ok(world.Views.Input(MediaView(),"SlotRoleSkin"));
        Require(MediaView().Root.DetailBackKey=="Back","The collection must return to its own categories.");
        Ok(world.Views.Input(MediaView(),"Back"));
        Require(MediaView().Components.ContainsKey("MediaModules"),"Back closed the full media collection.");
        Ok(world.Views.Input(MediaView(),"Close"));
        Press("Category/media");
        Press("DirectorySearch","Core/Media.");
        Require(current().Components["Name/field:"+subjects+"/Hint"].Text=="1 个对象"&&
            current().Components["Name/field:"+parameters+"/Hint"].Text=="1 个参数"&&
            !current().Components.Values.Any(c=>c.Text.Contains("_Glow")||c.Text.Contains("PresetArt/Second")),
            "Settings directory leaked a media preference map.");
        foreach(var (key,summary) in new[]{(subjects,"1 个对象"),(parameters,"1 个参数")})
        {
            var before=Ok(api.GetEffectiveSetting(key,world.Scopes.Root));
            Press(Field("Reset",key));
            var confirm=world.Choices.Active!;
            Require(confirm!=null&&confirm.Definition.Destructive&&confirm.Definition.DialogMessage!.Contains(summary)&&
                !confirm.Definition.DialogMessage.Contains("_Glow")&&!confirm.Definition.DialogMessage.Contains("PresetArt/")&&
                confirm.Definition.Options.Select(x=>x.Id).SequenceEqual(new[]{"cancel","apply"}),
                "A whole-group reset must identify the scope of the change and offer cancellation.");
            Ok(world.Choices.Input(confirm!,"cancel"));
            Require(Ok(api.GetEffectiveSetting(key,world.Scopes.Root)).Revision.Equals(before.Revision),
                "Cancelling a media reset changed an override.");
        }
        world.MediaSignals.Actual(world.Scopes.Root,PresentationSlot.RoleSkin,"*","resource:PresetArt/First · 1.0.0");
        world.MediaSignals.Actual(world.Scopes.Root,PresentationSlot.Voice,"*","resource:PresetArt/Unknown · 4.0.0");
        foreach(var (key,title) in new[]{(subjects,"角色皮肤"),(parameters,"卡牌视觉"),("Core/Media.Voice","角色语音"),("Core/Media.GuiEntryIcon","工具栏图标")})
        {
            string category=key=="Core/Media.GuiEntryIcon"?"extensions":"media";
            Press("Category/"+category);
            if(category=="media")Press("DirectorySearch",key);
            Press(Field("Manage",key));
            var tool=Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="MediaSettings"),world.Scopes.Root));
            Require(tool.Root.DetailBackKey==null&&tool.Components.ContainsKey("Close")&&!tool.Components.ContainsKey("Back"),
                "A direct media shortcut needs a single return to its origin.");
            if(key==subjects)
                Require(tool.Root.DetailLayout==GuiDetailLayout.Objects&&tool.Components["RoleGrid"].GridColumns==3&&
                    tool.Components["Subject"].Text=="通用外观　原版"&&tool.Components["Subject"].Kind==ComponentKind.Button&&
                    tool.Components["RoleImage/hero"].Resource=="PresetArt/Second",
                    "The role gallery must use the current role skin instead of an unrelated portrait.");
            else if(key==parameters)Require(tool.Root.Key=="CardVisual"&&tool.Components["SubSlot.CardMaterial"].Selected&&tool.Components.ContainsKey("CardDirectory")&&tool.Components.ContainsKey("VisualControls"),"The parameter shortcut did not open the visual editor on its material layer.");
            else if(key=="Core/Media.Voice")Require(tool.Root.DetailLayout==GuiDetailLayout.Resources&&
                tool.Components["MediaBody"].Kind==ComponentKind.SplitColumns&&tool.Components["Candidates"].Kind==ComponentKind.Scroll&&
                tool.Components["PreviewPane"].Resource=="detail.media-stage"&&tool.Components["Effective"].Text.Length!=0&&
                !tool.Components.ContainsKey("Objects")&&!tool.Components.ContainsKey("United")&&!tool.Components.ContainsKey("Save"),
                "An empty voice library should expose its state without fake targets or actions.");
            else Require(tool.Root.DetailLayout==GuiDetailLayout.Resources&&tool.Components["Compare"].Kind==ComponentKind.SplitColumns&&
                tool.Components["Subject"].Text=="通用"&&tool.Components["Subject"].ActionRole==GuiActionRole.Choice&&tool.Components["Effective"].Text.Length>0&&
                tool.Components["Objects"].Kind==ComponentKind.Scroll&&tool.Components["Candidates"].Kind==ComponentKind.Scroll&&
                tool.Components["PreviewPane"].Kind==ComponentKind.Scroll&&tool.Components["CurrentSubject"].Text=="通用",
                "Media settings lost independent subject, resource or preview areas.");
            Require(tool.Components.Values.All(c=>c.Text!="hero"&&!c.Text.Contains("对象标识"))&&tool.Components.Values.Any(c=>c.Text==title)&&
                !tool.Components.Values.Any(c=>c.Text.Contains("PresetArt/")),"Media shortcut opened the wrong editor or exposed an address.");
            if(key==subjects)Require(tool.Components.Values.Any(c=>c.Text.StartsWith("最近一次实际呈现")&&c.Text.Contains("PresetArt")),
                "Known recent resource did not map to its display caption.");
            Ok(world.Views.Input(tool,"Close"));
            Require(current().Components[category=="media"?"SearchResults":"CategoryItems/"+category].Resource=="Row/field:"+key,
                "Closing the media editor lost its directory entry.");
        }
        Press("Category/system");
        Press("Open/page:presets");Press("SavePreset");Press("SaveName","角色外观");Press("ConfirmName");
        Write(ui,world.Scopes.Root,world.Scopes.LocalPlayer,(art,Quote("PresetArt/First")),(note,Quote("旧留言")),
            (subjects,Quote("{}")),(parameters,Quote("{}")));
        Press(current().Components.Values.Single(c=>c.Resource=="detail.selection/Catalog"&&c.Text.StartsWith("角色外观\n",StringComparison.Ordinal)).Key);
        Press("PresetLoad");
        Press("Bulk/Personal");
        Require(!current().Components["Apply/Personal"].Enabled&&!current().Components["Pick/"+art].Selected,"Bulk clear retained applicable rows.");
        Press("Bulk/Personal");
        Require(current().Components["Apply/Personal"].Enabled&&current().Components["Pick/"+art].Selected,"Bulk selection omitted an editable item.");
        string Change(string key)=>current().Components["Pick/"+key].Text;
        Require(Change(art).Contains("初雪 → 春日")&&!Change(art).Contains("PresetArt/"),"Distinct portraits lost their registered display names.");
        Require(Change(subjects).Contains("1 个对象")&&Change(parameters).Contains("1 个参数")&&
            !Change(subjects).Contains("hero")&&!Change(parameters).Contains("_Glow")&&Change(note).Contains(message),
            "Preview exposed a stored media mapping or erased ordinary player text.");
        Press("Back");Press("Back");Press("Back");
        Press("Category/media");
        Press("DirectorySearch",parameters);
        Press(Field("Reset",parameters));
        Ok(world.Choices.Input(world.Choices.Active!,"apply"));
        Require(Ok(api.GetEffectiveSetting(parameters,world.Scopes.Root)).PlayerJson==null&&
            Ok(api.GetEffectiveSetting(subjects,world.Scopes.Root)).PlayerJson!=null,
            "A confirmed whole-group reset affected a different media setting.");
        Press("Category/system");
        artist.Close();
    }

    private static void CheckShared(RoundServices guest,ICoreSession ui,string root,Func<ViewHost.Instance> current)
    {
        var host=new RoundServices("preset-host",2,Path.Combine(root,"preset-host"),_=>{});
        var server=host.Bind("PresetRoom","Options");
        var client=guest.Bind("PresetRoom","Options");
        var authority=guest.Scopes.Authority;
        var lobby=guest.Scopes.Open(ScopeKind.Lobby,guest.Scopes.Root,OwnerRef.System,"preset-room");
        try
        {
            host.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"host");host.Settings.RefreshProfile();
            guest.Scopes.Authority=()=>false;guest.Settings.RefreshProfile();
            var origin=host.Scopes.Open(ScopeKind.Lobby,host.Scopes.Root,OwnerRef.System,"preset-room");
            string scene=ResourcePanelChecks.InstallShared(guest,client,root,out var replaceGuest);
            ResourcePanelChecks.InstallShared(host,server,Path.Combine(root,"preset-host"),out var replaceHost);
            foreach(var session in new[]{server,client})
                foreach(var id in new[]{"First","Second"})
                    Ok(Ok(session.GetService<ISettingsApi>()).RegisterSetting(new SettingSpec(id,id,SettingValueKind.Integer,"0",
                        writer:SettingWriter.Host,requiredScope:ScopeKind.Lobby)));
            const string first="PresetRoom/First",second="PresetRoom/Second",personal="AuraTools/ListPublishedResources";
            var player=guest.Scopes.LocalPlayer;
            var commands=new List<string>();
            host.NetworkActions.SetServer(true);host.NetworkActions.SetMembers("host",new[]{"host",player.Id});
            void Deliver(string packet)=>host.NetworkActions.ReceiveFromClient(
                new NetworkActionService.Sender(player.Id,false,()=>true),packet,guest.NetworkActions.ReceiveFromHost);
            guest.NetworkActions.SetClient(packet=>{
                if((string?)JObject.Parse(packet)["type"]=="command")commands.Add(packet);
                else Deliver(packet);
            });
            guest.NetworkActions.Hello();guest.NetworkActions.Hello();
            void SetRoom(int a,int b)=>Write(server,origin,host.Scopes.LocalPlayer,(first,a.ToString()),(second,b.ToString()));
            void Press(string key,string? value=null)=>Ok(guest.Views.Input(current(),key,value));
            bool Has(string key)=>current().Components.ContainsKey(key);
            SetRoom(1,2);
            Press("Open/page:presets");Press("SavePreset");Press("SaveName","房间");Press("ConfirmName");
            SetRoom(3,2);Write(ui,lobby,player,(personal,"true"));
            Press(current().Components.Values.Single(c=>c.Resource=="detail.selection/Catalog"&&c.Text.StartsWith("房间\n",StringComparison.Ordinal)).Key);
            Press("PresetLoad");
            Require(Has("Pick/"+first)&&!Has("Pick/"+second),"Initial host preview included an unchanged field.");
            Press("Apply/Personal");Press("Apply/Host");
            Require(Has("RetryShared")&&commands.Count==1,"The submitted group did not wait for the host.");
            SetRoom(1,4);Deliver(commands[0]);
            Press("ReplanShared");
            Require(!Has("Pick/"+first)&&Has("Pick/"+second)&&!current().Components["Pick/"+second].Selected&&
                !current().Components["Apply/Host"].Enabled&&Has("Result/Personal")&&!Has("Pick/"+personal),
                "Replanning kept a resolved change, silently selected a new one, or discarded the personal result.");
            Press("Pick/"+second);Press("Apply/Host");
            Press("Back");Press("PresetManage");Press("PresetDelete");Ok(guest.Choices.Input(guest.Choices.Active!,"delete"));
            Require(!Has("ResumePreview")&&Has("RetryShared"),"Deleting the source also discarded an in-flight request.");
            Press("RetryShared");
            Require(commands.Count==3&&commands[2]==commands[1],"Retry issued a different request.");
            Deliver(commands[2]);
            Require(!Has("RetryShared")&&current().Components["Result/Host"].Text.Contains("主机已应用")&&
                Ok(Ok(server.GetService<ISettingsApi>()).GetEffectiveSetting(second,origin)).PlayerJson=="2",
                "The original host receipt did not reach the library after deleting its source.");
            Press("Back");
            Press("Category/extensions");
            foreach(var k in current().Components.Keys.Where(k=>k.StartsWith("Fold/extensions/",StringComparison.Ordinal)).ToArray())
                if(!current().Components[k].Selected)Press(k);
            string SceneField()=>current().Components.Keys.Single(k=>k.StartsWith("Select/"+scene+"@",StringComparison.Ordinal));
            string? HostScene()=>Ok(Ok(server.GetService<ISettingsApi>()).GetEffectiveSetting(scene,origin)).PlayerJson;
            void SelectScene()
            {
                Press(SceneField());Press(current().Components.Values.Single(c=>c.Key.StartsWith("ResourceOption/",StringComparison.Ordinal)&&c.Text.StartsWith("夜幕",StringComparison.Ordinal)).Key);
                Press("ResourceConfirm");
            }
            SelectScene();
            Require(commands.Count==3&&HostScene()==null&&Has("Pick/"+scene)&&current().Components["Pick/"+scene].Text.Contains("晨曦 → 夜幕"),
                "Guest resource selection skipped the host request preview or displayed internal IDs.");
            replaceGuest();replaceHost();
            Require(!guest.Views.Input(current(),"Apply/Host").IsSuccess&&commands.Count==3&&HostScene()==null,
                "The guest sent a new request for a replaced resource without a fresh preview.");
            Press("Back");SelectScene();Press("Apply/Host");
            var waiting=current().Components["Pick/"+scene];
            Require(commands.Count==4&&waiting.ActionRole==GuiActionRole.CheckBox&&waiting.Waiting&&waiting.Selected&&
                !guest.Views.Input(current(),waiting.Key).IsSuccess&&HostScene()==null,"Pending shared resource remained editable.");
            Deliver(commands[3]);Require(HostScene()=="\"PresetRoom/Dusk\""&&!Has("RetryShared")&&
                current().Components["Result/Host"].Text.Contains("夜幕"),"Shared asset receipt did not show the committed resource.");
            Press("Back");Require(current().Components["CategoryItems/extensions"].Resource==SceneField(),"Shared resource lost its return focus.");
            Press("Category/system");
        }
        finally
        {
            guest.NetworkActions.SetClient(null);guest.Scopes.Authority=authority;
            guest.Scopes.Close(lobby);guest.Settings.RefreshProfile();client.Close();server.Close();host.Close();
        }
    }
}
