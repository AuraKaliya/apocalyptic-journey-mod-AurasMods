using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class ArtworkEligibilityChecks
{
    internal static void Run(ContentSnapshot example)
    {
        const string game="Icon/Card/无力感",mod="Mods/Art/Shield";
        const string exclusive="Icon/Card/附加内容";
        NativeDefinition Original(string id,string address,ContentSource source=ContentSource.Game)=>
            new(ContentKind.Card,id,source,example.Id.Provider.Value,new Dictionary<string,string>{{"Icon",address}});
        var originals=ContentCatalog.IndexCardImages(new[]{Original("basic",game),Original("extra",game),
            Original("alias",exclusive,ContentSource.Package),Original("unrelated","Icon/Avatar/Role")});
        Check(originals[game].Count()==2&&originals[game].Any(n=>n.Id=="basic")&&!originals.Contains(exclusive)&&
            !originals.Contains("Icon/Avatar/Role"),"Only original eligible cards can establish an artwork address.");
        ContentSnapshot Card(string id,string name,string icon,bool enabled=true)
        {
            var fields=new Dictionary<string,string>{{"Name",name},{"Icon",icon}};
            return new ContentSnapshot(example.Id,id,example.Source,example.PackageVersion,
                example.Revision,example.Locale,fields,fields,example.FieldSources,enabled,null,false,false);
        }
        var visible=new[]{Card("a","亏空",game),Card("b","生机窃取",game),Card("disabled","失效",game,false),
            Card("d","新卡","Icon/Card/夜"),Card("mod","晨光壁垒",mod),Card("other","仅限查看",mod),
            Card("avatar","其他图片","Icon/Avatar/Role")};
        var digest=new string('a',64);
        var source=new PublishedSprite{Provider=example.Id.Provider.Value,File="Shield.png",Digest=digest};
        var v=new Version(1,0,0);
        var descriptor=new ResourceDescriptor("shield",ResourceKind.Image,v,source.File,digest,ResourceSyncPolicy.SyncFromHost);
        PublishedResource Registered(ResourceDescriptor d)=>new(new PublishedResourceRef(
            new ResourceId(example.Id.Provider,d.LocalId),d.Version,d.Sha256),d,64,v);
        IReadOnlyList<WorkshopArtworkItem> Entries(ResourceDescriptor d)=>WorkshopService.CollectArt(
            visible,new[]{Registered(d)},path=>path==mod?source:null,"zh-CN",item=>item.NativeId=="d");
        var catalog=Entries(descriptor.WithUsage(ResourceUse.CardArtwork));
        var shared=catalog.Single(i=>i.Origin==ArtworkOrigin.Game);
        Check(catalog.Count==2&&catalog.Single(i=>i.Origin==ArtworkOrigin.Dlc).Name=="夜"&&
            shared.Name=="无力感"&&shared.Aliases.Count==2&&shared.Aliases.Contains("亏空")&&shared.Aliases.Contains("生机窃取"),
            "同图按来源合并，保留允许的别名，滤除失效项和非卡图。卡图换肤资格不能授予再创作权限");
        var permitted=descriptor.WithUsage(ResourceUse.CardRecreation,"*",ResourceVisibility.Creator)
            .WithUsage(ResourceUse.CardRecreation,"other",ResourceVisibility.Internal);
        Check(!permitted.Creative&&permitted.WithUsage(ResourceUse.CardArtwork).Creative,
            "仅允许卡图再创作的素材不自动进入通用素材浏览器，独立声明的其他用途不受影响");
        var image=Entries(permitted).Single(i=>i.Origin==ArtworkOrigin.Mod);
        Check(image.CreatorResource?.Sha256==digest&&image.NativeId=="mod"&&image.Aliases.Single()=="晨光壁垒",
            "按实际发布身份及用途筛选，精确内部声明优先");
        source.Digest=new string('b',64);
        Check(Entries(permitted).All(i=>i.Origin!=ArtworkOrigin.Mod),"同地址替换字节后旧声明不能授予资格");
        var named=permitted.WithDisplayName("独立创作素材");
        var standalone=WorkshopService.CollectArt(Array.Empty<ContentSnapshot>(),new[]{Registered(named)},_=>null,"zh-CN",_=>false).Single();
        Check(standalone.Name=="独立创作素材"&&standalone.Aliases.Count==0&&standalone.CreatorResource.HasValue,
            "提供者可以明确开放有名称的独立作品素材");
    }
}
