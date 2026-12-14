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
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;

namespace Aura.Content.Tests;

internal static class ResourcePanelChecks
{
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
    private static void Require(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
    private static readonly Version First=new(1,0,0);
    private static readonly GuiText Morning=new("晨曦","晨曦","Sunrise","朝焼け");
    private static readonly GuiText Night=new("夜幕","夜幕","Nightfall","夜の帳");

    private static Dictionary<string,PublishedFile> Install(RoundServices world,string root,string provider)
    {
        var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
        string folder=Path.Combine(root,provider);
        foreach(string id in new[]{"Dawn","Dusk","Updated","Song","Bell","Other"})
        {
            string path="Resources/"+id+".bin",file=Path.Combine(folder,path);
            var bytes=AtomicFileStore.Utf8(id);
            AtomicFileStore.Write(file,bytes);
            files.Add(path,new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes)));
        }
        world.Content.AddPackage(provider,First,folder,files);
        return files;
    }
    private static ResourceDescriptor Asset(Dictionary<string,PublishedFile> files,string id,ResourceKind kind,GuiText? name=null,bool update=false)
    {
        string path="Resources/"+(update?"Updated":id)+".bin";
        var descriptor=new ResourceDescriptor(id,kind,update?new Version(1,1,0):First,path,files[path].Digest,ResourceSyncPolicy.SyncFromHost);
        return name==null?descriptor:descriptor.WithDisplayName(name);
    }

    internal static string InstallShared(RoundServices world,ICoreSession room,string root,out Action update)
    {
        var files=Install(world,root,"PresetRoom");
        var resources=Ok(room.GetService<IResourceApi>());
        Ok(resources.RegisterResource(Asset(files,"Dawn",ResourceKind.Skin,Morning)));
        var dusk=Ok(resources.RegisterResource(Asset(files,"Dusk",ResourceKind.Skin,Night)));
        update=()=>Ok(resources.UpdateResource(dusk,dusk.Revision,Asset(files,"Dusk",ResourceKind.Skin,Night,true)));
        return Ok(Ok(room.GetService<ISettingsApi>()).RegisterSetting(new SettingSpec("Scene","房间背景",SettingValueKind.Resource,
            "\"PresetRoom/Dawn\"",writer:SettingWriter.Host,requiredScope:ScopeKind.Lobby,resourceKinds:new[]{ResourceKind.Skin})));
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
            for(int i=0;i<18;i++)Ok(resources.RegisterResource(new ResourceDescriptor("Extra"+i,ResourceKind.Image,First,extra,
                files[extra].Digest,ResourceSyncPolicy.SyncFromHost)));
            Ok(resources.RegisterResource(Asset(files,"Song",ResourceKind.Audio,new GuiText("歌声","歌聲","Song","歌声"))));
            var bell=Ok(resources.RegisterResource(Asset(files,"Bell",ResourceKind.Audio,new GuiText("铃声","鈴聲","Bell","鈴の音"))));
            string portrait=Ok(api.RegisterSetting(new SettingSpec("Portrait","乌娜立绘",SettingValueKind.Resource,"\"PanelArt/Dawn\"",
                choices:new[]{"PanelArt/Dawn","PanelArt/Dusk"},resourceKinds:new[]{ResourceKind.Image,ResourceKind.Skin})));
            string voice=Ok(api.RegisterSetting(new SettingSpec("Voice","乌娜语音",SettingValueKind.Resource,"\"PanelArt/Song\"",
                resourceKinds:new[]{ResourceKind.Audio})));
            string extraImages=Ok(api.RegisterSetting(new SettingSpec("ExtraImages","更多图片",SettingValueKind.Resource,"null",
                resourceKinds:new[]{ResourceKind.Image})));
            string show=Ok(api.RegisterSetting(new SettingSpec("Show","在战斗中显示乌娜立绘",SettingValueKind.Boolean,"false")));
            string intro=Ok(api.RegisterSetting(new SettingSpec("Intro","战斗开场演出",SettingValueKind.Boolean,"true")));
            string orbit=Ok(api.RegisterSetting(new SettingSpec("Orbit","乌娜的战斗轨道火",SettingValueKind.Boolean,"false")));
            void Press(string key,string? value=null)=>Ok(world.Views.Input(current(),key,value));
            ViewComponent Node(string key)=>current().Components[key];
            bool Has(string key)=>current().Components.ContainsKey(key);
            string Key(string command,string field)=>current().Components.Keys.Single(k=>k.StartsWith(command+"/"+field+"@",StringComparison.Ordinal));
            string? Value(string field)=>Ok(api.GetEffectiveSetting(field,world.Scopes.Root)).PlayerJson;
            ViewComponent Option(string label)=>Node("ResourceOptions").Children.Single(c=>c.Text.StartsWith(label,StringComparison.Ordinal));
            void NoIds()=>Require(current().Components.Values.All(c=>!c.Text.Contains("PanelArt/")&&!c.AccessibleName.Contains("PanelArt/")),
                "A setting exposed a resource address as player-facing text.");
            Press("Category/content");
            var searchSession=Node("DirectorySearch").Resource;
            Press("DirectorySearch","乌娜");
            Require(Node("DirectorySearch").Resource==searchSession,"Typing remounted a live search field.");
            Press("Category/general");
            Require(Node("DirectorySearch").Resource!=searchSession&&Node("DirectorySearch").Text=="","Switching categories kept the old text input session.");
            Press("Category/content");
            foreach(var (language,title,preview,listen) in new[]{("zh-Hant","烏娜立繪","預覽","試聽"),("en","WuNa’s portrait","Preview","Listen"),
                ("ja","ウナの立ち絵","プレビュー","試聴"),("zh-CN","乌娜立绘","预览","试听")})
            {
                world.Views.Language=language;
                Require(Node("Name/field:"+portrait+"/Title").Text==title&&Node("Name/field:"+portrait+"/Hint").Text==Morning.Resolve(language)+" · PanelArt"&&
                    Node("Row/field:"+portrait).Resource=="settings.resource"&&Node(Key("Preview",portrait)).Text==preview&&Node(Key("Preview",voice)).Text==listen,
                    "The compact setting did not use localized asset labels and actions.");
                foreach(string field in new[]{intro,orbit,show})
                {
                    var row=Node("Row/field:"+field);
                    Require(row.Resource=="settings.row"&&row.Children[0].Resource=="settings.caption"&&
                        row.Children[1].ActionRole==GuiActionRole.Switch&&(language=="zh-CN"||
                        row.Children[0].Text!=Ok(api.GetEffectiveSetting(field,world.Scopes.Root)).Title),"A battle setting lost its localized switch caption.");
                }
                NoIds();
            }
            Require(Node(Key("Toggle",show)).ActionRole==GuiActionRole.Switch&&!Node(Key("Toggle",show)).Selected,"Boolean setting did not expose its switch state.");
            Press(Key("Toggle",show));Require(Node(Key("Toggle",show)).Selected&&Value(show)=="true","Switch was not committed through settings.");
            Press(Key("Select",extraImages));
            Require(Has("ResourceNext")&&Node("ResourceOptions").Children.Count<20,"Large resource picker rendered every candidate.");
            string oldChoice=Node("ResourceOptions").Children.First().Key;
            Press("ResourceNext");Require(!world.Views.Input(current(),oldChoice).IsSuccess,"The second page accepted an old candidate.");
            NoIds();Press("ResourceSearch","夜幕");Press(Option("夜幕").Key);Press("ResourceSearch","");
            Require(Node("ResourceOptions").Children.Any(o=>o.Selected)&&Value(extraImages)==null,"Clearing search lost a selection across pages.");
            Press("Back");
            Press(Key("Preview",portrait));Require(Node("Media").Kind==ComponentKind.Image&&Node("Media").Resource=="PanelArt/Dawn","Current image preview failed.");
            Press(Key("Preview",portrait));Require(!Has("Media"),"Preview stop left an image mounted.");
            Press("DirectorySearch","乌娜立绘");Press("Find/field:"+portrait);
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
            Require(Value(portrait)==null&&!Has("Media")&&Node("CategoryItems/content").Resource==Key("Select",portrait)&&
                !world.Views.Input(obsolete,"ResourceConfirm").IsSuccess&&!world.Views.Input(current(),previous).IsSuccess,"Cancel lost focus or accepted stale input.");
            Press("Results");Require(Node("DirectorySearch").Text=="乌娜立绘","Nested picker discarded the directory query.");
            Press("DirectorySearch","");
            Press(Key("Select",portrait));Press(Option("夜幕").Key);Press("ResourceConfirm");
            Require(Value(portrait)=="\"PanelArt/Dusk\""&&!Has("Media")&&Node("CategoryItems/content").Resource==Key("Select",portrait),"Confirmed portrait did not apply and return.");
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
            var latest=Ok(resources.UpdateResource(dusk,dusk.Revision,Asset(files,"Dusk",ResourceKind.Image,Night,true)));
            Require(!world.Views.Input(current(),"ResourceConfirm").IsSuccess&&Value(portrait)==null&&!Has("Media"),
                "Replaced bytes under an existing ID were silently committed.");
            NoIds();Press("Back");
            Press(Key("Select",portrait));Press(Option("夜幕").Key);Press("ResourceConfirm");
            Press("Category/general");Press("Open/page:presets");Press("SavePreset");Press("SaveName","暮色");Press("ConfirmName");Press("Back");
            Press("Category/content");Press(Key("Select",portrait));Press("ResourceReset");Press("ResourceConfirm");Press(Key("Toggle",show));
            Press("Category/general");Press("Open/page:presets");
            Press(current().Components.Values.Single(c=>c.ActionRole==GuiActionRole.Choice&&c.Text=="暮色").Key);Press("PresetLoad");
            Require(Node("Pick/"+portrait).Selected&&Node("Pick/"+show).Selected,"Preset did not include the two pending changes.");
            world.Views.Language="en";
            Require(Node("Pick/"+portrait).Text.Contains("Sunrise → Nightfall"),"Preset preview did not resolve the current locale.");
            world.Views.Language="zh-CN";
            Ok(resources.UpdateResource(latest,latest.Revision,new ResourceDescriptor("Dusk",ResourceKind.Image,new Version(1,2,0),
                extra,files[extra].Digest,ResourceSyncPolicy.SyncFromHost).WithDisplayName(Night)));
            Require(!world.Views.Input(current(),"Apply/Personal").IsSuccess&&Value(portrait)==null&&Value(show)=="false"&&
                Node("Notice").Text.Contains("重新预览"),"An updated resource was applied through a stale preset, or the group partially committed.");
            Press("Pick/"+portrait);Press("Apply/Personal");
            Require(Value(show)=="true"&&Value(portrait)==null,"An unchecked stale resource prevented applying an unrelated selection.");
            Press("Back");Press("PresetLoad");Press("Apply/Personal");
            Require(Value(portrait)=="\"PanelArt/Dusk\"","A fresh preview retained the original release instead of the updated selection.");
            Press("Back");Press("Back");Press("Back");
        }
        finally{source.Close();}
    }
}
