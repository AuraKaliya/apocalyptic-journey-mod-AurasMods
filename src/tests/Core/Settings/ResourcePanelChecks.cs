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
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;

namespace Aura.Content.Tests;

internal static class ResourcePanelChecks
{
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
    private static void Require(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
    private static readonly Version First=new(1,0,0);
    private static readonly ResourceTarget Portrait=new(ResourceUse.CharacterPortrait,"Hero");
    private static readonly ResourceTarget Voice=new(ResourceUse.Voice,"Hero");
    private static readonly GuiText Morning=new("晨曦","晨曦","Sunrise","朝焼け");
    private static readonly GuiText Night=new("夜幕","夜幕","Nightfall","夜の帳");

    private static Dictionary<string,PublishedFile> Install(RoundServices world,string root,string provider)=>
        InstallFiles(world.Content,root,provider,"Dawn","Dusk","Updated","Song","Bell","Other");

    internal static Dictionary<string,PublishedFile> InstallFiles(ContentCatalog content,string root,string provider,params string[] names)
    {
        var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
        string folder=Path.Combine(root,provider);
        foreach(string id in names)
        {
            string path="Resources/"+id+".bin",file=Path.Combine(folder,path);
            var bytes=AtomicFileStore.Utf8(id);
            AtomicFileStore.Write(file,bytes);
            files.Add(path,new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes)));
        }
        content.AddPackage(provider,First,folder,files);
        return files;
    }
    private static ResourceDescriptor Asset(Dictionary<string,PublishedFile> files,string id,ResourceKind kind,GuiText? name=null,bool update=false)
    {
        string path="Resources/"+(update?"Updated":id)+".bin";
        var descriptor=new ResourceDescriptor(id,kind,update?new Version(1,1,0):First,path,files[path].Digest,ResourceSyncPolicy.SyncFromHost);
        descriptor=descriptor.WithUsage(kind==ResourceKind.Audio?Voice:Portrait);
        return name==null?descriptor:descriptor.WithDisplayName(name);
    }

    internal static string InstallShared(RoundServices world,ICoreSession room,string root,out Action update)
    {
        var files=Install(world,root,"PresetRoom");
        var resources=Ok(room.GetService<IResourceApi>());
        Ok(resources.RegisterResource(Asset(files,"Dawn",ResourceKind.Skin,Morning)));
        var dusk=Ok(resources.RegisterResource(Asset(files,"Dusk",ResourceKind.Skin,Night)));
        update=()=>Ok(resources.UpdateResource(dusk,dusk.Revision,Asset(files,"Dusk",ResourceKind.Skin,Night,true)));
        return Ok(Ok(room.GetService<ISettingsApi>()).RegisterSetting(new SettingSpec("Scene","房间人物",SettingValueKind.Resource,
            "\"PresetRoom/Dawn\"",writer:SettingWriter.Host,requiredScope:ScopeKind.Lobby,resourceKinds:new[]{ResourceKind.Skin},resourceTarget:Portrait)));
    }

    internal static void Run(RoundServices world,string root,Func<ViewHost.Instance> current)
    {
        var source=world.Bind("PanelArt","Settings");
        try
        {
            var files=Install(world,root,"PanelArt");
            var resources=Ok(source.GetService<IResourceApi>());
            var api=Ok(source.GetService<ISettingsApi>());
            Ok(resources.RegisterResource(Asset(files,"Dawn",ResourceKind.Skin,Morning)));
            var dusk=Ok(resources.RegisterResource(Asset(files,"Dusk",ResourceKind.Image,Night)));
            Ok(resources.RegisterResource(Asset(files,"Other",ResourceKind.Image)));
            const string extra="Resources/Other.bin";
            ResourceDescriptor Picture(string id,string title)=>new ResourceDescriptor(id,ResourceKind.Image,First,extra,
                files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithDisplayName(title);
            Ok(resources.RegisterResource(Picture("Icon","头像样本").WithUsage(ResourceUse.Avatar,"Hero")));
            Ok(resources.RegisterResource(Picture("OtherHero","其他角色").WithUsage(ResourceUse.CharacterPortrait,"Guest")));
            var artist=Ok(resources.RegisterResource(Picture("Artist","创作插图").WithUsage(Portrait,ResourceVisibility.Creator)));
            Ok(resources.RegisterResource(Picture("Private","私有插图").WithUsage(Portrait,ResourceVisibility.Internal)));
            Ok(resources.RegisterResource(Picture("Fragment","匿名插图")));
            var examples=new[]{"乌娜 · 白曜圣祷","洛奈尔 · 晨星祈愿","哥伦比娅 · 她的乡愁","奥莉米娅 · 美餐",
                "哥伦比娅 · 美餐","洛奈尔 · 美餐","阿米莉娅 · 美餐","奈奈 · 美餐","阿黛拉 · 美餐",
                "卡洛琳 · 美餐","厄米娅 · 美餐","星空下的旅途"};
            for(int i=0;i<18;i++)
            {
                var descriptor=new ResourceDescriptor("Extra"+i,ResourceKind.Image,First,extra,
                    files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithUsage(Portrait);
                Ok(resources.RegisterResource(i<examples.Length?descriptor.WithDisplayName(examples[i]):descriptor));
            }
            Ok(resources.RegisterResource(Asset(files,"Song",ResourceKind.Audio,new GuiText("歌声","歌聲","Song","歌声"))));
            var bell=Ok(resources.RegisterResource(Asset(files,"Bell",ResourceKind.Audio,new GuiText("铃声","鈴聲","Bell","鈴の音"))));
            string portrait=Ok(api.RegisterSetting(new SettingSpec("Portrait","角色插图",SettingValueKind.Resource,"\"PanelArt/Dawn\"",
                choices:new[]{"PanelArt/Dawn","PanelArt/Dusk"},resourceKinds:new[]{ResourceKind.Image,ResourceKind.Skin},resourceTarget:Portrait)));
            string voice=Ok(api.RegisterSetting(new SettingSpec("Voice","角色声音",SettingValueKind.Resource,"\"PanelArt/Song\"",
                resourceKinds:new[]{ResourceKind.Audio},resourceTarget:Voice)));
            string extraImages=Ok(api.RegisterSetting(new SettingSpec("ExtraImages","更多图片",SettingValueKind.Resource,"null",
                resourceKinds:new[]{ResourceKind.Image},resourceTarget:Portrait)));
            string show=Ok(api.RegisterSetting(new SettingSpec("Show","显示说明",SettingValueKind.Boolean,"false")));
            string intro=Ok(api.RegisterSetting(new SettingSpec("Intro","战斗开场演出",SettingValueKind.Boolean,"true")));
            string orbit=Ok(api.RegisterSetting(new SettingSpec("Orbit","乌娜的战斗轨道火",SettingValueKind.Boolean,"false")));
            CheckRestrictions(world,source,api,resources,extraImages);
            void Press(string key,string? value=null)
        {
            Ok(world.Views.Input(current(),key,value));
            if(key.StartsWith("Category/",StringComparison.Ordinal))
                foreach(var k in current().Components.Keys.Where(k=>k.StartsWith("Fold/",StringComparison.Ordinal)).ToArray())
                    if(!current().Components[k].Selected)Ok(world.Views.Input(current(),k));
        }
            ViewComponent Node(string key)=>current().Components[key];
            bool Has(string key)=>current().Components.ContainsKey(key);
            string Key(string command,string field)=>current().Components.Keys.Single(k=>k.StartsWith(command+"/"+field+"@",StringComparison.Ordinal));
            string? Value(string field)=>Ok(api.GetEffectiveSetting(field,world.Scopes.Root)).PlayerJson;
            ViewComponent[] Options()=>current().Components.Values.Where(c=>c.Key.StartsWith("ResourceOption/",StringComparison.Ordinal)).ToArray();
            ViewComponent Option(string label)=>Options().Single(c=>c.Text.StartsWith(label,StringComparison.Ordinal));
            void NoIds()=>Require(current().Components.Values.All(c=>!c.Text.Contains("PanelArt/")&&!c.AccessibleName.Contains("PanelArt/")),
                "A setting exposed a resource address as player-facing text.");
            Press("Category/gameplay");
            Require(!Has("Open/page:materials")&&!Has("Open/tool:AuraTools/PublishedWorks"),"Workshop leaked secondary routes into settings.");
            Press("Category/system");Press("Open/page:sources");
            CardStudioChecks.Capture(current().Root,"SourceDirectory");
            Press("BrowseMaterials");
            CardStudioChecks.Capture(current().Root,"MaterialOverview");
            Require(current().Root.DetailLayout==GuiDetailLayout.Resources&&current().Root.DetailBackKey=="Back"&&
                Has("MaterialHeader")&&!Has("MaterialSplit")&&!Has("MaterialPlay")&&Node("ResourceGrid").GridColumns==4&&Node("ResourceGrid").GridMinimum==300&&
                Node("ResourceGrid").Children.Count==12&&Node("ResourceGrid").Children.All(c=>c.Resource=="detail.material"&&
                    c.Children.Count==3&&c.Children.Count(n=>n.Kind==ComponentKind.Button)==1&&
                    c.Children[1].Kind==ComponentKind.Image&&c.Children[2].Text=="PanelArt"&&!c.Children[0].Text.Contains("PanelArt"))&&
                Node("ResourcePages").Resource=="detail.pages"&&Node("ResourcePage").Text=="1 / 2",
                "Creative images need a full grid, a single action per image and the source separate from the title.");
            var third=Node("ResourceGrid").Children[2].Children[0];
            Require(third.Key==Option("创作插图").Key,"The gallery sample and its enlarged image no longer agree.");
            var gallery=current();
            Press(third.Key);NoIds();
            Require(!Has("ResourceGrid")&&!Has("MaterialFilters")&&!Has("ResourcePages")&&
                Node("Media").Resource=="PanelArt/Artist"&&Node("PreviewActions").Resource=="detail.caption"&&
                Node("ResourceName").Text==third.Text&&Node("ResourceSource").Text=="PanelArt"&&
                current().Root.DetailBackKey=="MaterialPlay"&&Node("MaterialPlay").Text=="收起大图"&&
                !world.Views.Input(gallery,third.Key).IsSuccess&&Value(extraImages)==null,
                "The image did not open directly or kept a live gallery action in the background.");
            CardStudioChecks.Capture(current().Root,"MaterialPreview");
            var opened=current();
            Press("MaterialBack");
            Require(Node("ResourceOptions").Resource==third.Key&&!Has("Media")&&!world.Views.Input(opened,"MaterialPlay").IsSuccess,
                "Returning from a full image lost its card or accepted a stale collapse.");
            Press("ResourceNext");
            CardStudioChecks.Capture(current().Root,"MaterialSecond");
            string anchor=Node("ResourceGrid").Children.Last().Children[0].Key;
            Require(!world.Views.Input(current(),third.Key).IsSuccess,"A prior image was actionable on the next page.");
            Press(anchor);world.Views.DetailCapacity(2,8);Press("MaterialPlay");
            Require(Node("ResourceOptions").Resource==anchor&&Node("ResourcePage").Text=="3 / 3"&&
                Node("ResourceGrid").Children.Count==8,"A resize while inspecting an image lost the selected card.");
            world.Views.DetailCapacity(3,12);
            Require(Node("ResourcePage").Text=="2 / 2"&&Node("ResourceOptions").Resource==anchor,
                "Restoring the window size discarded the current material.");
            Press("ResourceSearch","插图");
            Require(current().Root.DetailBackKey=="ResourceSearch"&&Node("Thumbnail/"+Option("创作插图").Key).Resource=="PanelArt/Artist",
                "Filtered materials must keep a qualified thumbnail and clear search before returning.");
            Require(Options().Length==1&&!Has("ResourceConfirm")&&!Has("Media"),
                "The workshop included an internal dependency, allowed a save, or started a preview automatically.");
            Press(Option("创作插图").Key);NoIds();
            Require(Node("Media").Resource=="PanelArt/Artist"&&Value(extraImages)==null,"Creative image preview modified a setting.");
            Press("MaterialPlay");
            Require(Node("ResourceSearch").Text=="插图"&&Node("ResourceOptions").Resource==third.Key&&
                current().Root.DetailBackKey=="ResourceSearch","Collapse erased a filter or moved focus to another card.");
            Press(third.Key);
            var original=current();
            const string updated="Resources/Updated.bin";
            var revised=Ok(resources.UpdateResource(artist,artist.Revision,new ResourceDescriptor("Artist",ResourceKind.Image,
                new Version(1,1,0),updated,files[updated].Digest,ResourceSyncPolicy.SyncFromHost)
                .WithDisplayName("创作插图").WithUsage(Portrait,ResourceVisibility.Creator)));
            world.Views.Language="en";
            Require(!Has("Media")&&Has("Notice")&&!Option("创作插图").Enabled&&!Has("Thumbnail/"+third.Key)&&
                !world.Views.Input(original,"MaterialPlay").IsSuccess&&Value(extraImages)==null,
                "An image release changed under a pinned preview or was used before refresh.");
            world.Views.Language="zh-CN";
            Press("MaterialRefresh");
            Require(Node("ResourceSearch").Text=="插图"&&Option("创作插图").Enabled&&Option("创作插图").Key!=third.Key,
                "Refreshing a changed release reused its old action or discarded the query.");
            Press(Option("创作插图").Key);Press("CloseMaterials");
            Require(!Has("Media")&&!Has("BrowseMaterials")&&Has("Open/page:sources"),
                "Closing the preview must return to settings rather than the source subpage.");
            Press("Open/page:sources");Press("BrowseMaterials");Press("ResourceSearch","插图");
            var oldImage=Option("创作插图").Key;
            Ok(resources.Unregister(revised,revised.Revision));
            Require(!world.Views.Input(current(),oldImage).IsSuccess&&!Has("Media")&&Value(extraImages)==null,
                "A withdrawn image was still available to a late click.");
            Press("MaterialRefresh");Require(Has("Empty"),"Refresh did not remove a withdrawn image from the results.");
            Press("ResourceSearch","");
            Press("MaterialSounds");Require(!Has("Media")&&!Has("ResourceGrid"),"Switching media types retained the previous preview.");
            CardStudioChecks.Capture(current().Root,"MaterialSounds");
            Press(Option("铃声").Key);Require(!Has("Media")&&Node("ResourceName").Text=="铃声"&&Node("ResourceSource").Text=="PanelArt",
                "The creative browser auto-played a sound or combined its source and title.");
            CardStudioChecks.Capture(current().Root,"MaterialSoundChoice");
            Press("MaterialPlay");Require(Node("Media").Resource=="PanelArt/Bell","The selected sound did not play.");
            var oldPlayback=current();
            Press("MaterialPlay");Press("MaterialPlay");
            world.Views.PreviewEnded(oldPlayback,"Media",true);
            Require(Has("Media"),"An old sound completion interrupted the new audition.");
            Press("Back");Require(Has("BrowseMaterials")&&!Has("Media")&&Value(voice)==null,"Leaving the browser kept media or changed a setting.");
            Press("Back");Press("Category/extensions");
            var searchSession=Node("DirectorySearch").Resource;
            Press("DirectorySearch","插图");
            Require(Node("DirectorySearch").Resource==searchSession,"Typing remounted a live search field.");
            Press("Category/system");
            Require(Node("DirectorySearch").Resource!=searchSession&&Node("DirectorySearch").Text=="","Switching categories kept the old text input session.");
            Press("Category/extensions");
            foreach(var (language,preview,listen) in new[]{("zh-Hant","預覽","試聽"),("en","Preview","Listen"),
                ("ja","プレビュー","試聴"),("zh-CN","预览","试听")})
            {
                world.Views.Language=language;
                Require(Node("Name/field:"+portrait+"/Title").Text=="角色插图"&&Node("Name/field:"+portrait+"/Hint").Text==Morning.Resolve(language)+" · PanelArt"&&
                    Node("Row/field:"+portrait).Resource=="settings.resource"&&Node(Key("Preview",portrait)).Text==preview&&Node(Key("Preview",voice)).Text==listen,
                    "The compact setting did not use localized asset labels and actions.");
                foreach(string field in new[]{intro,orbit})
                {
                    var row=Node("Row/field:"+field);
                    Require(row.Resource=="settings.row"&&row.Children[0].Resource=="settings.caption"&&
                        row.Children[1].ActionRole==GuiActionRole.Switch&&(language=="zh-CN"||
                        row.Children[0].Text!=Ok(api.GetEffectiveSetting(field,world.Scopes.Root)).Title),"A battle setting lost its localized switch caption.");
                }
                NoIds();
            }
            Require(Node(Key("Toggle",show)).ActionRole==GuiActionRole.Switch&&!Node(Key("Toggle",show)).Selected,"Boolean setting did not expose its switch state.");
            string retired=Ok(api.RegisterSetting(new SettingSpec("Retired","曾用设置",SettingValueKind.Boolean,"false")));
            Press(Key("Toggle",retired));Ok(api.UnregisterSetting(retired));
            Require(!Has("Row/field:"+retired),"A withdrawn setting still appeared in a normal category.");
            Press("Category/system");Press("Open/page:unavailable");
            Press(Key("Reset",retired));Press("Back");Press("Category/extensions");
            Require(!Has("Row/field:"+retired),"Clearing an orphan resurrected a withdrawn field.");
            Press(Key("Toggle",show));Require(Node(Key("Toggle",show)).Selected&&Value(show)=="true","Switch was not committed through settings.");
            Press(Key("Select",extraImages));
            Require(Has("ResourceNext")&&Options().Length<20,"Large resource picker rendered every candidate.");
            Press("ResourceSearch","插图");Require(Has("Empty"),"A creator or internal image escaped the workshop.");
            Press("ResourceSearch","");
            string oldChoice=Options().First().Key;
            Press("ResourceNext");Require(!world.Views.Input(current(),oldChoice).IsSuccess,"The second page accepted an old candidate.");
            NoIds();Press("ResourceSearch","夜幕");Press(Option("夜幕").Key);Press("ResourceSearch","");
            Require(Options().Any(o=>o.Selected)&&Value(extraImages)==null,"Clearing search lost a selection across pages.");
            Require(Node("ResourceCaption").Children.Last().Key=="CloseResource","Missing the shared picker close action.");
            Press("CloseResource");
            Require(!Has("ResourceConfirm")&&Value(extraImages)==null,"Closing the picker applied a draft.");
            Press(Key("Preview",portrait));Require(Node("Media").Kind==ComponentKind.Image&&Node("Media").Resource=="PanelArt/Dawn","Current image preview failed.");
            Press(Key("Preview",portrait));Require(!Has("Media"),"Preview stop left an image mounted.");
            Press("DirectorySearch","角色插图");
            Require(Has("SearchResults")&&Has("Row/field:"+portrait)&&!Has("Find/field:"+portrait),"Search did not expose the original resource row.");
            string previous=Key("Select",portrait);
            Press(previous);
            Require(Options().Length==2&&Option("晨曦").Selected&&!Node("ResourceConfirm").Enabled&&!world.Choices.Pending,
                "Resource picker ignored allowed choices, auto-submitted, or opened a modal.");
            Press("ResourceSearch","nightfall");Require(Has("Empty"),"Search matched a name from the wrong language.");
            world.Views.Language="en";
            Require(Option("Nightfall").Text.Contains("PanelArt")&&current().Root.DetailBackKey=="ResourceSearch"&&!Has("Rail"),"Search did not rebind to language or Escape.");
            Press("ResourceSearch","PanelArt night");
            Require(Options().Length==1,"Name and provider query failed.");
            Press(Option("Nightfall").Key);var obsolete=current();
            Require(Node("Media").Resource=="PanelArt/Dusk"&&Value(portrait)==null&&Node("ResourceConfirm").Enabled,"Draft image failed to preview independently.");
            Press("ResourceSearch","absent-349");
            Require(Has("Empty")&&Has("FilteredSelection")&&!Node("ResourceConfirm").Enabled,"Confirm was enabled for an invisible resource.");
            Press("ResourceSearch","");
            Require(current().Root.DetailBackKey=="Back"&&!Has("Rail")&&Option("Nightfall").Selected&&Node("Media").Resource=="PanelArt/Dusk","Clearing search discarded a draft.");
            NoIds();Press("Back");world.Views.Language="zh-CN";
            Require(Value(portrait)==null&&!Has("Media")&&Node("SearchResults").Resource==Key("Select",portrait)&&
                !world.Views.Input(obsolete,"ResourceConfirm").IsSuccess&&!world.Views.Input(current(),previous).IsSuccess,"Cancel lost focus or accepted stale input.");
            Require(Node("DirectorySearch").Text=="角色插图","Nested picker discarded the directory query.");
            Press("DirectorySearch","");
            Press(Key("Select",portrait));Press(Option("夜幕").Key);Press("ResourceConfirm");
            Require(Value(portrait)=="\"PanelArt/Dusk\""&&!Has("Media")&&Node("CategoryItems/extensions").Resource==Key("Select",portrait),"Confirmed portrait did not apply and return.");
            Press(Key("Select",portrait));Press("ResourceReset");
            Require(Node("Media").Resource=="PanelArt/Dawn"&&Value(portrait)=="\"PanelArt/Dusk\"","Reset changed the overlay before confirming.");
            Press("Back");Require(Value(portrait)=="\"PanelArt/Dusk\"","Cancelled reset changed the overlay.");
            Press(Key("Select",portrait));Press("ResourceReset");Press("ResourceConfirm");Require(Value(portrait)==null,"Reset wrote an explicit override.");
            Press(Key("Preview",voice));Require(Node("Media").Kind==ComponentKind.Audio&&Node("Media").Resource=="PanelArt/Song","Current voice did not audition.");
            var played=current();
            world.Views.PreviewEnded(played,"Media",true);
            Require(!Has("Media")&&Node(Key("Preview",voice)).Text=="试听"&&Value(voice)==null,"Ended audio stayed in the playing state.");
            Press(Key("Preview",voice));
            world.Views.PreviewEnded(played,"Media",true);
            Require(Has("Media"),"A late completion stopped the next audition.");
            world.Views.PreviewEnded(current(),"Media",false);
            Require(!Has("Media")&&Value(voice)==null,"Failed audio stayed active or altered the setting.");
            Press(Key("Preview",voice));
            Press(Key("Select",voice));Require(!Has("Media")&&Options().Length==2,"Voice picker auto-played or included images.");
            Press(Option("铃声").Key);Require(!Has("Media"),"Selecting an audio candidate automatically started playback.");
            Press("ResourceListen");Require(Node("Media").Resource=="PanelArt/Bell"&&Value(voice)==null,"Audition changed the saved voice.");
            Press("ResourceListen");Require(!Has("Media"),"Stop did not retire audio.");
            Press("ResourceListen");Press("Back");Require(!Has("Media")&&Value(voice)==null,"Cancel retained draft audio or saved it.");
            Press(Key("Select",voice));Press(Option("铃声").Key);Press("ResourceConfirm");Require(Value(voice)=="\"PanelArt/Bell\"","Voice confirmation did not commit.");
            Press(Key("Preview",voice));Ok(resources.Unregister(bell,bell.Revision));
            Require(!Has("Media")&&Value(voice)=="\"PanelArt/Bell\""&&Node("Name/field:"+voice+"/Hint").Text.Contains("歌声"),
                "Loss of the selected voice left stale playback or discarded the saved preference.");
            Press(Key("Select",voice));Press("ResourceReset");Press("ResourceConfirm");
            Require(Value(voice)==null,"Reset did not clear an unavailable override.");
            Press(Key("Select",portrait));Press(Option("夜幕").Key);
            using var stalePlan=Ok(api.PlanPresetImport(new PresetData(new[]{new PresetChange(portrait,"\"PanelArt/Dusk\"")}),world.Scopes.Root));
            var latest=Ok(resources.UpdateResource(dusk,dusk.Revision,Asset(files,"Dusk",ResourceKind.Image,Night,true)));
            var operations=Ok(source.GetService<IOperationApi>());
            var apply=Ok(operations.BeginOperation(new OperationRequest(world.Scopes.Root,Guid.NewGuid().ToString("N"),
                world.Scopes.LocalPlayer,"OldResourcePlan"))).Transaction!;
            var oldSelection=api.ApplyPreset(apply,stalePlan.Ref,new PresetGroupSelection(SettingWriter.Personal,new[]{portrait}));
            Require(!oldSelection.IsSuccess&&oldSelection.Error.Code==CoreErrorCode.StaleRevision,"A direct preset silently applied different bytes.");
            Ok(operations.Cancel(apply,CancelReason.Requested));
            Require(!world.Views.Input(current(),"ResourceConfirm").IsSuccess&&Value(portrait)==null&&!Has("Media"),
                "Replaced bytes under an existing ID were silently committed.");
            NoIds();Press("Back");
            Press(Key("Select",portrait));Press(Option("夜幕").Key);Press("ResourceConfirm");
            Press("Category/system");Press("Open/page:presets");Press("SavePreset");Press("SaveName","暮色");Press("ConfirmName");Press("Back");
            Press("Category/extensions");Press(Key("Select",portrait));Press("ResourceReset");Press("ResourceConfirm");Press(Key("Toggle",show));
            Press("Category/system");Press("Open/page:presets");
            Press(current().Components.Values.Single(c=>c.Resource=="detail.selection/Catalog"&&c.Text.StartsWith("暮色\n",StringComparison.Ordinal)).Key);Press("PresetLoad");
            Require(Node("Pick/"+portrait).Selected&&Node("Pick/"+show).Selected,"Preset did not include the two pending changes.");
            world.Views.Language="en";
            Require(Node("Pick/"+portrait).Text.Contains("Sunrise → Nightfall"),"Preset preview did not resolve the current locale.");
            world.Views.Language="zh-CN";
            var renewed=Ok(resources.UpdateResource(latest,latest.Revision,new ResourceDescriptor("Dusk",ResourceKind.Image,new Version(1,2,0),
                extra,files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithUsage(Portrait).WithDisplayName(Night)));
            Require(!world.Views.Input(current(),"Apply/Personal").IsSuccess&&Value(portrait)==null&&Value(show)=="false"&&
                Node("Notice").Text.Contains("重新预览"),"An updated resource was applied through a stale preset, or the group partially committed.");
            Press("Pick/"+portrait);Press("Apply/Personal");
            Require(Value(show)=="true"&&Value(portrait)==null,"An unchecked stale resource prevented applying an unrelated selection.");
            Press("Back");Press("PresetLoad");Press("Apply/Personal");
            Require(Value(portrait)=="\"PanelArt/Dusk\"","A fresh preview retained the original release instead of the updated selection.");
            Press("Back");Press("Back");Press("Back");
            var before=Ok(api.GetEffectiveSetting(portrait,world.Scopes.Root));
            var token=Ok(api.BeginPreview("preview",portrait,"PanelArt/Dusk",world.Scopes.Root,before.Revision));
            Ok(resources.UpdateResource(renewed,renewed.Revision,new ResourceDescriptor("Dusk",ResourceKind.Image,new Version(1,3,0),
                extra,files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithUsage(ResourceUse.Avatar,"Hero").WithDisplayName(Night)));
            var after=Ok(api.GetEffectiveSetting(portrait,world.Scopes.Root));
            Require(!api.CompletePreview(token).IsSuccess&&!after.SelectedSourceAvailable&&after.Source==SettingSource.ProviderDefault&&
                after.PlayerJson==before.PlayerJson&&after.EffectiveJson=="\"PanelArt/Dawn\""&&
                Ok(after.GetResourceCandidates(resources,world.Scopes.Root)).Single().Identity.Id.LocalId=="Dawn",
                "An explicitly listed ID that changed purpose stayed active, erased the preference, or completed an old preview.");
        }
        finally{source.Close();}
    }

    private static void CheckRestrictions(RoundServices world,ICoreSession source,ISettingsApi api,IResourceApi resources,string field)
    {
        var scope=world.Scopes.Root;
        var view=Ok(api.GetEffectiveSetting(field,scope));
        Require(Portrait.Equals(view.ResourceTarget)&&Ok(view.GetResourceCandidates(resources,scope)).Count==20,
            "The settings selector lost its subject or expanded to unrelated images.");
        string named=Ok(api.RegisterSetting(new SettingSpec("Named","指定插图",SettingValueKind.Resource,"\"PanelArt/Dawn\"")));
        Require(Ok(Ok(api.GetEffectiveSetting(named,scope)).GetResourceCandidates(resources,scope)).Single().Identity.Id.LocalId=="Dawn"&&
            !api.BeginPreview("raw",named,"PanelArt/Dusk",scope,default).IsSuccess,
            "A setting without a purpose inferred candidates from a media kind.");
        Ok(api.UnregisterSetting(named));
        var operations=Ok(source.GetService<IOperationApi>());
        var tx=Ok(operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),world.Scopes.LocalPlayer,"CheckResources"))).Transaction!;
        foreach(string address in new[]{"PanelArt/Icon","PanelArt/OtherHero","PanelArt/Artist","PanelArt/Private","PanelArt/Fragment",GameMedia.Sprite("Elsewhere")})
        {
            string json="\""+address+"\"";
            using var plan=Ok(api.PlanPresetImport(new PresetData(new[]{new PresetChange(field,json)}),scope));
            Require(plan.Rows.Single().Blocked!=null&&!api.BeginPreview("raw",field,address,scope,view.Revision).IsSuccess&&
                !api.SetPlayerOverride(tx,field,view.Revision,json).IsSuccess,
                "A hand-written ID bypassed the target filter in a preview, preset or write: "+address);
        }
        Ok(operations.Cancel(tx,CancelReason.Requested));
    }
}
