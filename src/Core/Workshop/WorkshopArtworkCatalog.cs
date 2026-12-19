using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation.Media;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    // Apply the live entitlement before categorising. The second index only describes the
    // game's DLC dependency graph and is never used to grant access or alter native tables.
    // Keep host-only delegates outside WorkshopService's shared closure cache. A standalone
    // editor can then project its own published works without loading the game's assemblies.
    private static class NativeIllustrations
    {
        internal static DlcContent DlcCategories(GameConfigManager game)
        {
            var types=new[]{DataType.BuyItems,DataType.Career,DataType.Card,DataType.Relic,DataType.Bless,DataType.EnchTag};
            return new DlcContent(false,types.ToDictionary(t=>t,t=>game.GetTable(t)));
        }
    }

    private static Func<ContentSnapshot,bool> ClassifyStatus()
    {
        var game=GameConfigManager.Instance;
        if(game==null||game.Dlc==null)throw new InvalidOperationException("游戏状态目录尚未就绪。");
        var category=NativeIllustrations.DlcCategories(game);
        return s=>!HostContentAccess.Allows(category,s.NativeId!,s.Effective);
    }

    private sealed partial class Api
    {
        public Result<IReadOnlyList<WorkshopStatus>> StatusCatalog(string locale)=>Run(false,()=>
        {
            var all=owner.content.ListContributions(new ContentQuery(owner.storage.Runtime,ContentKind.Buff,locale:locale));
            if(!all.IsSuccess)return Result<IReadOnlyList<WorkshopStatus>>.Failure(all.Error);
            var rows=new List<WorkshopStatus>();
            var isExtra=owner.catalog.NativeGame?ClassifyStatus():null;
            var resources=owner.resources.GetActiveResources(owner.storage.Runtime);
            var registered=resources.IsSuccess?resources.Value.Entries.ToLookup(p=>(p.Identity.Id.Provider.Value,p.Descriptor.PackagePath,p.Identity.Sha256)):null;
            foreach(var s in all.Value.Rows)
            {
                if(!s.IsAvailable||string.IsNullOrWhiteSpace(s.NativeId)||string.IsNullOrWhiteSpace(s.Name)||s.Name==s.NativeId)continue;
                var effective=owner.content.ResolveNative(ContentKind.Buff,s.NativeId!,owner.storage.Runtime,locale);
                if(!effective.IsSuccess||!effective.Value.Id.Equals(s.Id)||!effective.Value.Revision.Equals(s.Revision))continue;
                var origin=s.Source!=ContentSource.Game?ArtworkOrigin.Mod:isExtra?.Invoke(s)==true?ArtworkOrigin.Dlc:ArtworkOrigin.Game;
                string address="";
                if(s.Effective.TryGetValue("Icon",out var icon)&&!string.IsNullOrWhiteSpace(icon))
                {
                    if(icon.StartsWith("Mods/",StringComparison.Ordinal)&&owner.catalog.TableImage(icon) is {} file&&registered!=null)
                    {
                        var target=new ResourceTarget(ResourceUse.BuffIcon,s.NativeId!);
                        address=registered[(file.Provider,file.File,file.Digest)].FirstOrDefault(p=>p.Descriptor.Supports(target))?.Identity.Id.ToString()??"";
                    }
                    else if(icon.StartsWith("Icon/Buff/",StringComparison.Ordinal)&&NativeMediaSource.Canonical(icon))
                        address=GameMedia.Sprite(icon);
                }
                rows.Add(new WorkshopStatus(s,origin,address));
            }
            return Result<IReadOnlyList<WorkshopStatus>>.Success(rows.AsReadOnly());
        });
    }
    private Result<IReadOnlyList<WorkshopArtworkItem>> Illustrations(string? locale)
    {
        var cards=content.GetCardTable(new ContentQuery(storage.Runtime,ContentKind.Card,locale:locale));
        if(!cards.IsSuccess)return Result<IReadOnlyList<WorkshopArtworkItem>>.Failure(cards.Error);
        var game=catalog.NativeGame?GameConfigManager.Instance:null;
        if(catalog.NativeGame&&game?.Dlc==null)
            return Result<IReadOnlyList<WorkshopArtworkItem>>.Failure(CoreErrorCode.SourceUnavailable,"卡图目录尚未就绪。");
        var dlc=game!=null?NativeIllustrations.DlcCategories(game):null;
        var visible=cards.Value.Rows.Where(c=>c.IsAvailable&&c.NativeId!=null&&
            (game==null||HostContentAccess.Allows(game.Dlc,c.NativeId,c.Effective)&&
                c.Effective.TryGetValue("Icon",out var icon)&&(icon.StartsWith("Mods/",StringComparison.Ordinal)||
                    catalog.AllowsCardImage(icon,game.Dlc)&&NativeMediaSource.Canonical(icon))));
        var items=CollectArt(visible,catalog.ResourceStore.RecreationRoots(),catalog.TableImage,locale,
            c=>dlc!=null&&!catalog.AllowsCardImage(c.Effective["Icon"],dlc));
        return Result<IReadOnlyList<WorkshopArtworkItem>>.Success(items);
    }

    internal static IReadOnlyList<WorkshopArtworkItem> CollectArt(IEnumerable<ContentSnapshot> cards,
        IEnumerable<PublishedResource> resources,Func<string,PublishedSprite?> lookup,string? locale,Func<ContentSnapshot,bool> dlc)
    {
        var mods=resources.Where(r=>r.Descriptor.Kind==ResourceKind.Image&&r.Descriptor.Usages.Any(u=>
            u.Use==ResourceUse.CardRecreation&&u.Visibility==ResourceVisibility.Creator)).ToArray();
        var files=mods.ToLookup(r=>(r.Identity.Id.Provider.Value,r.Descriptor.PackagePath,r.Identity.Sha256));
        var use=new Dictionary<string,List<(ContentSnapshot Card,string Icon,PublishedResource? Resource)>>(StringComparer.Ordinal);
        foreach(var card in cards)
        {
            if(!card.IsAvailable||card.Id.Kind!=ContentKind.Card||string.IsNullOrEmpty(card.NativeId)||
               !card.Effective.TryGetValue("Icon",out string? icon)||string.IsNullOrWhiteSpace(icon))continue;
            PublishedResource? source=null;
            string key=icon;
            if(icon.StartsWith("Mods/",StringComparison.Ordinal))
            {
                var file=lookup(icon);
                if(file==null)continue;
                source=files[(file.Provider,file.File,file.Digest)].FirstOrDefault(r=>r.Descriptor.AllowsRecreation(card.NativeId));
                if(source==null)continue;
                key=source.Identity.ToString();
            }
            else if(!WorkshopGameArtwork.IsGameIcon(icon)||!icon.StartsWith("Icon/Card/",StringComparison.Ordinal))continue;
            if(!use.TryGetValue(key,out var rows))use[key]=rows=new();
            rows.Add((card,icon,source));
        }

        var result=new List<WorkshopArtworkItem>();
        foreach(var rows in use.Values)
        {
            var first=rows.OrderBy(c=>c.Card.Source!=ContentSource.Game).ThenBy(c=>c.Card.NativeId,StringComparer.Ordinal).First();
            var names=rows.Select(c=>c.Card.Name).Where(n=>!string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.Ordinal).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            var source=first.Resource;
            var origin=source!=null?ArtworkOrigin.Mod:rows.All(c=>dlc(c.Card))?ArtworkOrigin.Dlc:ArtworkOrigin.Game;
            string provider=source?.Identity.Id.Provider.Value??(origin==ArtworkOrigin.Dlc?"DLC":"游戏主体");
            string? label=source?.Descriptor.DisplayName?.Resolve(locale);
            if(string.IsNullOrWhiteSpace(label))
            {
                string? filename=first.Icon.Substring(first.Icon.LastIndexOf('/')+1);
                label=source==null&&filename.Any(c=>c>127)?filename:names.FirstOrDefault();
            }
            if(string.IsNullOrWhiteSpace(label))continue;
            result.Add(new WorkshopArtworkItem(first.Card.NativeId!,first.Icon,label,origin,provider,names,
                first.Card.Revision+"/"+source?.Identity.ToString()){CreatorResource=source?.Identity});
        }

        // A named opt-in with a wildcard is also usable as a standalone material. Unnamed
        // table images disappear with their last eligible binding.
        foreach(var source in mods)
        {
            var name=source.Descriptor.DisplayName?.Resolve(locale);
            if(string.IsNullOrWhiteSpace(name)||!source.Descriptor.AllowsRecreation("*")||use.ContainsKey(source.Identity.ToString()))continue;
            result.Add(new WorkshopArtworkItem(source.Identity.Id.ToString(),"",name,ArtworkOrigin.Mod,
                source.Identity.Id.Provider.Value,Array.Empty<string>(),source.Identity.ToString()){CreatorResource=source.Identity});
        }
        return result.OrderBy(v=>v.Name,StringComparer.Ordinal).ThenBy(v=>v.NativeId,StringComparer.Ordinal).ToArray();
    }
}
