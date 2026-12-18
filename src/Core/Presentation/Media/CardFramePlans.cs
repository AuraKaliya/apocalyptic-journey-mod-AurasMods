using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal const string OriginalCardStyle="native:card";
    internal long CardVisualRevision=>content.CardVisualRevision;
    internal Action? ApplyCardMaterial(ScopeRef scope,string subject,Asset asset,UnityEngine.UI.Image target,UnityEngine.Sprite effect)=>
        signals?.ApplyCardMaterial(scope,subject,asset,target,effect);
    private static bool Pinned(PublishedResourceRef source)=>source.Version!=null&&Address(source.Id.ToString())&&
        source.Sha256?.Length==64&&source.Sha256.All(Uri.IsHexDigit);
    private static bool ValidMapping(CardVisualMapping? mapping)=>mapping==null||Id(mapping.ContentOwner)&&
        mapping.Cards.Count+mapping.Packs.Count is >0 and <=2048&&mapping.Cards.Concat(mapping.Packs).All(value=>Name(value)&&value!="*");
    private static bool ValidCardFrame(PresentationDefinition spec)=>spec.CardFrame==null||spec.Slot==PresentationSlot.CardFrame&&
        spec.AlternativeResources.Count==0&&ValidMapping(spec.CardFrame.Suggested)&&(!spec.CardFrame.Background.HasValue||Pinned(spec.CardFrame.Background.Value));
    private bool SuggestedFor(Declaration source,string subject)=>source.Spec.IsDefault&&
        ((source.Spec.CardFrame?.Suggested??source.Spec.CardMaterial?.Suggested) is not CardVisualMapping mapping||content.MatchesCardAppearance(subject,mapping));
    internal bool LayeredFrame(Asset option)=>definitions.TryGetValue(option.Id,out var d)&&d.Spec.CardFrame!=null;
    internal Result<Asset?> FrameBackground(ScopeRef scope,Asset primary)
    {
        if(!definitions.TryGetValue(primary.Id,out var source)||!source.Spec.CardFrame!.Background.HasValue)return Result<Asset?>.Success(null);
        var dependency=source.Spec.CardFrame.Background.Value;
        var root=content.GetPublishedResource(owner,primary.Resource,scope);
        if(root==null||root.Identity.Sha256!=primary.Digest||root.Identity.Version.ToString()!=primary.Version||!root.Descriptor.Dependencies.Contains(dependency))
            return Fail<Asset?>(CoreErrorCode.SourceUnavailable,"卡框与其已发布牌底的来源不符。");
        var item=content.ResourceStore.Dependency(dependency);
        if(!item.IsSuccess||item.Value.Descriptor.Kind!=ResourceKind.Image)return Fail<Asset?>(CoreErrorCode.SourceUnavailable,"缺少已指定版本的牌底图。");
        var file=content.ResourceStore.PresentationFile(item.Value);
        return file.IsSuccess?Result<Asset?>.Success(new Asset{Id=primary.Id,Resource=dependency.Id.ToString(),Kind=nameof(ResourceKind.Image),
            Path=file.Value,Version=dependency.Version.ToString(),Digest=dependency.Sha256,Seconds=primary.Seconds}):Result<Asset?>.Failure(file.Error);
    }
}
