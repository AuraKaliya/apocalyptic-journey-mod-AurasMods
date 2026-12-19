using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Workshop;
using Aura.Foundation.Storage;

namespace Aura.Content.Tests;

internal static partial class MediaRestorationChecks
{
    private static void VisualRows(Aura.Tests.ContentTableFixture fixture)
    {
        fixture.AdditionalRows.Add(new NativeDefinition(ContentKind.CardPack,"Sun",ContentSource.Package,"Terrias",new Dictionary<string,string>{{"Id","Sun"},{"Name","日耀卡包"}}));
        string[] names={"日耀：授冕","星火","烬衣","引焰","日耀：引燃","日耀：回转","太阳圣祷","晨光壁垒","炽冕崩落"};
        for(int i=0;i<names.Length;i++)
        {
            string id="Sun"+i;
            var fields=new Dictionary<string,string>{{"Id",id},{"Name",names[i]},{"Description",i==0?"获得3层日耀\n和2层圣冕显化。\n白曜":"获得 2 层日耀。"},
                {"PackBelong","Sun"},{"Expend",(i==0?2:i%3).ToString()},{"Rarity",i==0?"3":"2"},{"Type",i==0?"能力牌":"攻击牌"},{"Tag",i==1?"Retain":i==0?"白曜":""},{"Icon","Icon/Card/"+id}};
            fixture.AdditionalRows.Add(new NativeDefinition(ContentKind.Card,id,ContentSource.Package,"Terrias",fields));fixture.Live[id]=fields;
        }
    }
    private static PresentationDefinition VisualPackage(RoundServices world,string root,IPresentationApi media)
    {
        VerifyPersonalPictures(Path.Combine(root,"PersonalCheck"));
        var ms=new[]{.04f,.28f,.1f};
        Check(WorkEmojiPresenter.FrameAt(ms,.37f,false)==2&&WorkEmojiPresenter.FrameAt(ms,.5f,true)==1&&
            WorkEmojiPresenter.FrameAt(ms,1.81f,false)==2,"Bubble playback forgot elapsed frame time.");
        string provider="AuraTools",folder=Path.Combine(root,"VisualLibrary");
        var files=new Dictionary<string,PublishedFile>();var entries=new List<ResourceDescriptor>();var v=new Version(1,0,0);
        PublishedResourceRef Part(string name,ResourceKind kind,ResourceUse? use=null,PublishedResourceRef[]? needs=null)
        {
            var path="Resources/"+name+".bin";var bytes=AtomicFileStore.Utf8("example-"+name);
            var file=Path.Combine(folder,path);AtomicFileStore.Write(file,bytes);string hash=AtomicFileStore.Digest(bytes);
            files.Add(path,new PublishedFile(file,"resource",bytes.Length,hash));
            var entry=new ResourceDescriptor(name,kind,v,path,hash,ResourceSyncPolicy.SyncFromHost,needs);
            if(use.HasValue)entry=entry.WithUsage(use.Value,use==ResourceUse.RoleSkin?name=="Sample"?"NoPortrait":"HeroBeta":"*",ResourceVisibility.Creator);
            entries.Add(entry);
            return new PublishedResourceRef(new ResourceId(new ProviderId(provider),name),v,hash);
        }
        var frames=Enumerable.Range(0,8).Select(i=>Part("Idle"+i,ResourceKind.Image)).ToArray();
        Part("Alternate",ResourceKind.Skin,ResourceUse.RoleSkin,frames);
        Part("OtherArt",ResourceKind.Skin,ResourceUse.RoleSkin);Part("Sample",ResourceKind.Skin,ResourceUse.RoleSkin);
        var paper=Part("SolarPaper",ResourceKind.Image);
        Part("Solar",ResourceKind.Image,ResourceUse.CardFrame,new[]{paper});Part("Moon",ResourceKind.Image,ResourceUse.CardFrame);
        Part("Star",ResourceKind.Image,ResourceUse.CardFrame);
        var bundle=Part("Bundle",ResourceKind.Other);Part("Foil",ResourceKind.Image,ResourceUse.CardMaterial,new[]{bundle});
        world.Content.AddPackage(provider,v,folder,files);
        var session=world.Bind(provider,"Assets");var api=Ok(session.GetService<IResourceApi>());
        foreach(var entry in entries)Ok(api.RegisterResource(entry));
        Ok(media.RegisterPresentation(new PresentationDefinition("Solar","日耀",PresentationSlot.CardFrame,"*",provider+"/Solar",true)
            .WithCardFrame(new CardFrameTheme(paper,new CardVisualMapping("Terrias",new[]{"Sun"},null)))));
        Ok(media.RegisterPresentation(new PresentationDefinition("Moon","辉月",PresentationSlot.CardFrame,"*",provider+"/Moon").WithCardFrame(new CardFrameTheme())));
        Ok(media.RegisterPresentation(new PresentationDefinition("Star","晨星",PresentationSlot.CardFrame,"*",provider+"/Star").WithCardFrame(new CardFrameTheme())));
        var args=new[]{new CardMaterialParameter("_TerriasEffectIntensity","效果强度",0,2,.05f),
            new CardMaterialParameter("_TerriasFlowSpeed","流动方向与速度",-4,4,.1f),new CardMaterialParameter("_TerriasRainbowStrength","虹彩强度",0,2,.05f)};
        Ok(media.RegisterPresentation(new PresentationDefinition("Foil","箔光幻彩",PresentationSlot.CardMaterial,"*",provider+"/Foil")
            .WithCardMaterial(new CardMaterialStyle(bundle,CardMaterialLayer.Frame,"ui.mat","mesh.mat","_NoiseTex",
                args.Select((p,i)=>new KeyValuePair<string,float>(p.Property,new[]{1f,-1.5f,.8f}[i])),new Dictionary<string,string>(),args))));
        return new PresentationDefinition("Alt","夏日清凉",PresentationSlot.RoleSkin,"HeroBeta",provider+"/Alternate")
            .WithRoleAnimations(new[]{"Idle","Attack","Hit","Skill","Special","Special1","Special2","Defend"}
                .Select(x=>new RoleAnimationTrack(x,.2,x=="Idle",true,x=="Idle"?frames:frames.Take(1))).ToArray());
    }

    private static void VerifyPersonalPictures(string path)
    {
        var store=new PersonalPictureStore(path,_=>{});
        var content=AtomicFileStore.Utf8("original");var hash=AtomicFileStore.Digest(content);
        var row=new PersonalPictureStore.Entry{Id="personal:first",Title="立绘",Digest=hash,Subject="HeroBeta",Use=PictureUse.Portrait,Revision="A"};
        var files=new Dictionary<string,byte[]>{{hash,content}};
        Ok(store.Replace("one",null,row,files));
        Check(store.Available("one",row)&&!store.List("two").Any()&&row.Fits(PresentationSlot.RoleSkin,"HeroBeta")&&
            !row.Fits(PresentationSlot.CardArtwork,"HeroBeta")&&!row.Fits(PresentationSlot.RoleSkin,"Hero"),"Wrong profile or use.");
        var prior=row.Snapshot(true);
        var writer=new PersonalPictureStore(path,_=>{});
        var latest=writer.List("one").Single();latest.Revision="B";
        Ok(writer.Replace("one",prior,latest,files));
        Check(!store.Replace("one",prior,null,new()).IsSuccess,"Stale delete accepted.");
        AtomicFileStore.Write(store.FileFor("one",hash),new byte[]{1,2});
        Check(!store.Available("one",latest),"A corrupted cached picture remained eligible.");
        Ok(store.Replace("one",latest.Snapshot(false),null,new()));
        Check(!store.List("one").Any(),"Removed picture remains in library.");
    }
    private static void CheckCardWindow(RoundServices world,IPresentationApi media,Func<ViewHost.Instance> view,Action<string,string?> hit)
    {
        void Press(string key,string? value=null)=>hit(key,value);
        void Capture(string name)=>CardStudioChecks.Capture(view().Root,name);
        var scope=world.Scopes.Root;
        PresentationChoices Choice(string id)=>Ok(media.GetPresentationChoices(scope,PresentationSlot.CardFrame,id));
        Press("SubjectSearch","日耀卡包");Press("Card/Sun0");Press("Pick/AuraTools/Moon");
        Check(view().Components["TrialFace"].Card is {Cost:2,Targeted:false}&&Choice("Sun0").Selection==null,"Preview changed the actual card.");
        Capture("VisualCards");Press("View/场景");Capture("VisualScale");Press("View/对照");Press("SubSlot.CardMaterial");Press("EffectMenu");Press("Pick/AuraTools/Foil");
        if(view().Components.ContainsKey("Pick/AuraTools/Foil"))Press("EffectMenu");
        Press("Value/_TerriasEffectIntensity","1.20");Capture("VisualEffects");
        Check(view().Components["TrialFace"].Card!.Visual!.Layers.Count==2,"Changing layers discarded the frame.");
        Press("Close");Capture("VisualLeave");Press("Close");Press("Save");
        Check(Choice("Sun0").Selection=="AuraTools/Moon","Card appearance not saved. "+view().Components["Notice"].Text);
        Check(Math.Abs(Ok(((ICardMaterialApi)media).GetCardMaterialValues(scope,"Sun0","AuraTools/Foil")).Values["_TerriasEffectIntensity"]-1.2)<.001,"Parameter not saved.");
        Press("Area/已应用外观");Capture("VisualApplied");Press("Area/外观编辑");
        Press("SubSlot.CardFrame");Press("Mode/批量");Press("MarkAll");Press("Pick/AuraTools/Star");Press("Save");Capture("VisualBatch");
        Press("Confirm");Check(Choice("Sun0").Selection=="AuraTools/Moon"&&Choice("Sun2").Selection=="AuraTools/Star","Batch exception not preserved.");
        Press("Mode/规则");Press("Pick/AuraTools/Solar");Press("Save");Capture("VisualRule");Press("Confirm");
        Check(Choice(VisualScope.Pack("Sun")).Selection=="AuraTools/Solar","Pack rule not persisted.");
        Press("Mode/单卡");Press("Card/Sun2");Press("Revert");Press("Save");
        Check(Choice("Sun2").Inherited&&Choice("Sun2").Selection=="AuraTools/Solar","Retiring a single override did not reveal the rule.");
        Press("Card/Sun0");Press("SubSlot.CardMaterial");Press("Inherit");Press("Save");
        var parameters=(ICardMaterialApi)media;
        Check(Ok(parameters.ReadCardParameters(scope)).Subjects.Contains("Sun0"),"Changing appearance erased independent effect tuning.");
        Press("Revert");Press("Save");
        Check(!Ok(parameters.ReadCardParameters(scope)).Subjects.Contains("Sun0")&&
            Math.Abs(Ok(parameters.GetCardMaterialValues(scope,"Sun0","AuraTools/Foil")).Values["_TerriasEffectIntensity"]-1)<.001,
            "Restore left stale parameter overrides.");
        if(!view().Components.ContainsKey("Pick/AuraTools/Foil"))Press("EffectMenu");
        Press("Pick/AuraTools/Foil");if(view().Components.ContainsKey("Pick/AuraTools/Foil"))Press("EffectMenu");Press("Value/_TerriasEffectIntensity","1.25");Press("Save");
        Press("Card/Sun2");
        if(!view().Components.ContainsKey("Pick/AuraTools/Foil"))Press("EffectMenu");
        Press("Pick/AuraTools/Foil");
        if(view().Components.ContainsKey("Pick/AuraTools/Foil"))Press("EffectMenu");
        Press("Value/_TerriasEffectIntensity","1.35");Press("Save");
        Check(Ok(parameters.ReadCardParameters(scope)).Subjects.Count==2,"Expected two distinct material parameter rows.");
        Press("Mode/批量");Press("Card/Sun0");Press("Revert");Press("Save");Press("Include");Press("Confirm");
        Check(Ok(parameters.ReadCardParameters(scope)).Subjects.Count==0,"Batch parameter reset failed: "+view().Components["Notice"].Text);
        Press("Mode/单卡");
        Press("Area/个人素材");Capture("VisualMaterials");Press("Back");
    }
}
