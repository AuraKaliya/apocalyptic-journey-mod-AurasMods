using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Settings;

public sealed partial class SettingSnapshot
{
    internal static bool MatchesPublished(ResourceTarget? target,ResourceDescriptor descriptor) =>
        target!=null?descriptor.Supports(target):descriptor.Usages.Any(u=>u.Visibility==ResourceVisibility.Player);

    private IEnumerable<string> NamedResources()
    {
        if(Choices.Count!=0)return Choices;
        return new[]{DefaultResource,NativeResource}.OfType<string>().Distinct(StringComparer.Ordinal);
    }

    /// <summary>Only explicitly named game media can be selected. Confirm availability with BeginPreview.</summary>
    public IEnumerable<string> NativeChoices=>NamedResources().Where(value=>GameMedia.TryResolveAddress(value,out var kind,out _) &&
        (ResourceKinds.Count==0||ResourceKinds.Contains(kind)) && ResourceTarget?.Accepts(kind)!=false);

    /// <summary>Checks the declaration only. Resolve the active release again before previewing or writing.</summary>
    public bool AllowsResource(PublishedResource resource)=>DeclarationAvailable&&Kind==SettingValueKind.Resource&&
        (ResourceKinds.Count==0||ResourceKinds.Contains(resource.Descriptor.Kind))&&
        (ResourceTarget!=null&&Choices.Count==0||NamedResources().Contains(resource.Identity.Id.ToString(),StringComparer.Ordinal))&&
        MatchesPublished(ResourceTarget,resource.Descriptor);

    /// <summary>Use the active scope catalogue for both the built-in and extended preference screens.</summary>
    public Result<IReadOnlyList<PublishedResource>> GetResourceCandidates(IResourceApi resources,ScopeRef scope)
    {
        if(!DeclarationAvailable||Kind!=SettingValueKind.Resource)
            return Result<IReadOnlyList<PublishedResource>>.Failure(CoreErrorCode.InvalidInput,"Expected a declared resource field.");
        IEnumerable<PublishedResource> entries;
        if(ResourceTarget!=null)
        {
            var candidates=resources.GetCandidates(ResourceTarget,scope);
            if(!candidates.IsSuccess)return Result<IReadOnlyList<PublishedResource>>.Failure(candidates.Error);
            entries=candidates.Value.Entries;
        }
        else
        {
            var named=new List<PublishedResource>();
            foreach(var address in NamedResources())
            {
                if(GameMedia.TryResolveAddress(address,out _,out _)||!ResourceId.TryParse(address,out var id))continue;
                var resolved=resources.ResolveResource(id,scope);
                if(resolved.IsSuccess)named.Add(resolved.Value);
            }
            entries=named;
        }
        return Result<IReadOnlyList<PublishedResource>>.Success(Array.AsReadOnly(entries.Where(AllowsResource).ToArray()));
    }
}
