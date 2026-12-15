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
            Ok(resources.RegisterResource(Picture("Artist","创作插图").WithUsage(Portrait,ResourceVisibility.Creator)));
            Ok(resources.RegisterResource(Picture("Private","私有插图").WithUsage(Portrait,ResourceVisibility.Internal)));
            Ok(resources.RegisterResource(Picture("Fragment","匿名插图")));
            for(int i=0;i<18;i++)Ok(resources.RegisterResource(new ResourceDescriptor("Extra"+i,ResourceKind.Image,First,extra,
                files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithUsage(Portrait)));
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
            ViewComponent Option(string label)=>Node("ResourceOptions").Children.Single(c=>c.Text.StartsWith(label,StringComparison.Ordinal));
            void NoIds()=>Require(current().Components.Values.All(c=>!c.Text.Contains("PanelArt/")&&!c.AccessibleName.Contains("PanelArt/")),
                "A setting exposed a resource address as player-facing text.");
            Press("Category/gameplay");
            Require(!Has("Open/page:materials")&&!Has("Open/tool:AuraTools/PublishedWorks"),"Workshop leaked secondary routes into settings.");
            Press("Category/system");Press("Open/page:sources");Press("BrowseMaterials");
            Press("ResourceSearch","插图");
            Require(Node("ResourceOptions").Children.Count==1&&!Has("ResourceConfirm")&&!Has("Media"),
                "The workshop included an internal dependency, allowed a save, or started a preview automatically.");
            Press(Option("创作插图").Key);Press("MaterialPlay");NoIds();
            Require(Node("Media").Resource=="PanelArt/Artist"&&Value(extraImages)==null,"Creative image preview modified a setting.");
            Press("MaterialSounds");Require(!Has("Media"),"Switching media types retained the previous preview.");
            Press(Option("铃声").Key);Require(!Has("Media"),"The creative browser auto-played a sound.");
            Press("MaterialPlay");Require(Node("Media").Resource=="PanelArt/Bell","The selected sound did not play.");
            Press("Back");Require(Has("BrowseMaterials")&&!Has("Media")&&Value(voice)==null,"Leaving the browser kept media or changed a setting.");
            Press("Category/extensions");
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
            Require(Has("ResourceNext")&&Node("ResourceOptions").Children.Count<20,"Large resource picker rendered every candidate.");
            Press("ResourceSearch","插图");Require(Has("Empty"),"A creator or internal image escaped the workshop.");
            Press("ResourceSearch","");
            string oldChoice=Node("ResourceOptions").Children.First().Key;
            Press("ResourceNext");Require(!world.Views.Input(current(),oldChoice).IsSuccess,"The second page accepted an old candidate.");
            NoIds();Press("ResourceSearch","夜幕");Press(Option("夜幕").Key);Press("ResourceSearch","");
            Require(Node("ResourceOptions").Children.Any(o=>o.Selected)&&Value(extraImages)==null,"Clearing search lost a selection across pages.");
            Press("Back");
            Press(Key("Preview",portrait));Require(Node("Media").Kind==ComponentKind.Image&&Node("Media").Resource=="PanelArt/Dawn","Current image preview failed.");
            Press(Key("Preview",portrait));Require(!Has("Media"),"Preview stop left an image mounted.");
            Press("DirectorySearch","角色插图");Press("Find/field:"+portrait);
            string previous=Key("Select",portrait);
            Press(previous);
            Require(Node("ResourceOptions").Children.Count==2&&Option("晨曦").Selected&&!Node("ResourceConfirm").Enabled&&!world.Choices.Pending,
                "Resource picker ignored allowed choices, auto-submitted, or opened a modal.");
            Press("ResourceSearch","nightfall");Require(Has("Empty"),"Search matched a name from the wrong language.");
            world.Views.Language="en";
            Require(Option("Nightfall").Text.Contains("PanelArt")&&current().Root.Resource=="ResourceSearch","Search did not rebind to language or Escape.");
            Press("ResourceSearch","PanelArt night");
            Require(Node("ResourceOptions").Children.Count==1,"Name and provider query failed.");
            Press(Option("Nightfall").Key);var obsolete=current();
            Require(Node("Media").Resource=="PanelArt/Dusk"&&Value(portrait)==null&&Node("ResourceConfirm").Enabled,"Draft image failed to preview independently.");
            Press("ResourceSearch","");
            Require(current().Root.Resource=="Back"&&Option("Nightfall").Selected&&Node("Media").Resource=="PanelArt/Dusk","Clearing search discarded a draft.");
            NoIds();Press("Back");world.Views.Language="zh-CN";
            Require(Value(portrait)==null&&!Has("Media")&&Node("CategoryItems/extensions").Resource==Key("Select",portrait)&&
                !world.Views.Input(obsolete,"ResourceConfirm").IsSuccess&&!world.Views.Input(current(),previous).IsSuccess,"Cancel lost focus or accepted stale input.");
            Press("Results");Require(Node("DirectorySearch").Text=="角色插图","Nested picker discarded the directory query.");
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
            Press(Key("Select",voice));Require(!Has("Media")&&Node("ResourceOptions").Children.Count==2,"Voice picker auto-played or included images.");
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
            Press(current().Components.Values.Single(c=>c.ActionRole==GuiActionRole.Choice&&c.Text=="暮色").Key);Press("PresetLoad");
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
