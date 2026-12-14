using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    // Item and KeywordDisplay outlive the optional personal skin. Borrow only the host's table image.
    internal static Sprite? OriginalCardIcon(Transform face)
    {
        var node=face.Find("Front/icon");
        if(node==null||!node.TryGetComponent<Image>(out var image))return null;
        var sprite=image.sprite;
        if(current is {} host&&host.bound.TryGetValue((node.GetInstanceID(),PresentationSlot.CardArtwork),out var binding)&&
            binding.Node==node&&binding.AppliedCardIcon!=null&&sprite==binding.AppliedCardIcon)
            return binding.OriginalCardIcon;
        return sprite;
    }
}
