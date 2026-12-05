using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private static readonly FieldInfo? BaseRoleHeight=AccessTools.Field(typeof(AnimatorRole),"baseHeight");
    private static readonly FieldInfo? BaseRoleConfig=AccessTools.Field(typeof(AnimatorRole),"roleConfig");

    private static Action InstallSkinGeometry(AnimatorRole role,Sprite prior,Sprite next,Image? image)
    {
        var transform=role.transform;
        var rect=transform as RectTransform;
        var sourceBottom=role.BottomDistance;
        var sourceTop=role.TopDistance;
        var alpha=TextureTransparencyAnalyzer.AnalyzeAllEdges(next.texture);
        float bottom=alpha.bottomTransparentHeight,top=alpha.topTransparentHeight;
        bool map=role is Witch.MapRole,scene=role is Witch.SceneRole;
        bool world=map||scene;
        var oldSize=rect!=null?rect.sizeDelta:Vector2.zero;
        var nextSize=image!=null?next.rect.size:oldSize;
        float oldY=world?transform.position.y:rect!=null?rect.anchoredPosition.y:0;
        float newY=oldY;
        if(map)
        {
            float oldFoot=prior.bounds.min.y+sourceBottom/prior.pixelsPerUnit;
            float newFoot=next.bounds.min.y+bottom/next.pixelsPerUnit;
            newY+=(oldFoot-newFoot)*transform.lossyScale.y;
        }
        else if(scene)newY+=(next.bounds.size.y-prior.bounds.size.y)*.5f-(bottom-sourceBottom)/100f;
        else if(rect!=null&&!role.SpecialScale&&BaseRoleHeight?.GetValue(role) is float baseHeight)
        {
            float offset=role.NeeDYOffset&&BaseRoleConfig?.GetValue(role) is IRole.AnimationConfig config?config.YOffset:0;
            float NativeAnchor(Sprite sprite,float feet)
            {
                if(image!=null&&sprite.rect.height!=baseHeight)return ((sprite.rect.height-baseHeight)*.5f-feet)*transform.localScale.y+offset;
                if(image==null&&sprite.bounds.size.y*Mathf.Abs(transform.lossyScale.y)!=baseHeight)return (sprite.bounds.size.y-baseHeight)*.5f-feet;
                return -feet+offset;
            }
            newY+=NativeAnchor(next,bottom)-NativeAnchor(prior,sourceBottom);
        }
        void SetHeight(float y)
        {
            if(world){var pos=transform.position;pos.y=y;transform.position=pos;}
            else if(rect!=null){var pos=rect.anchoredPosition;pos.y=y;rect.anchoredPosition=pos;}
        }
        if(image!=null&&rect!=null)rect.sizeDelta=nextSize;
        if(newY!=oldY)SetHeight(newY);
        role.BottomDistance=bottom;
        if(world)role.TopDistance=top;
        return ()=>{
            if(role==null)return;
            if(role.BottomDistance==bottom)role.BottomDistance=sourceBottom;
            if(world&&role.TopDistance==top)role.TopDistance=sourceTop;
            if(image!=null&&rect!=null)
            {
                var size=rect.sizeDelta;
                if(size.x==nextSize.x)size.x=oldSize.x;
                if(size.y==nextSize.y)size.y=oldSize.y;
                rect.sizeDelta=size;
            }
            if(newY!=oldY&&Mathf.Approximately(world?transform.position.y:rect!=null?rect.anchoredPosition.y:newY,newY))SetHeight(oldY);
        };
    }
}
