using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

// Missing bundle slots still need a visible focus, selection and switch position.
internal sealed partial class ControlFeedback
{
    private RectTransform Child(string name,Transform? parent=null)
    {
        var node=new GameObject(name,typeof(RectTransform)){layer=gameObject.layer};
        var rect=(RectTransform)node.transform;
        rect.SetParent(parent!=null?parent:transform,false);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
        rect.offsetMin=rect.offsetMax=Vector2.zero;
    }

    private Image Decoration(string name,Color color,Transform? parent=null)
    {
        var image=Child(name,parent).gameObject.AddComponent<Image>();
        image.raycastTarget=false;
        image.color=color;
        return image;
    }

    private Graphic Outline(bool corners)
    {
        var rect=Child(corners?"Focus":"Frame");
        Stretch(rect);
        var outline=rect.gameObject.AddComponent<ControlOutline>();
        outline.Corners=corners;
        outline.raycastTarget=false;
        outline.color=new Color(.94f,.84f,.61f);
        if(corners)outline.canvasRenderer.SetAlpha(0);
        return outline;
    }

    private Image WaitingMark()
    {
        var image=Decoration("Busy",new Color(.94f,.84f,.61f));
        var rect=image.rectTransform;
        rect.anchorMin=rect.anchorMax=new Vector2(1,.5f);
        rect.anchoredPosition=new Vector2(-19,0);
        rect.sizeDelta=new Vector2(12,12);
        rect.localRotation=Quaternion.Euler(0,0,45);
        return image;
    }

    private void FallbackSwitch()
    {
        track=Decoration("Track",new Color(.18f,.14f,.26f));
        track.rectTransform.sizeDelta=new Vector2(92,38);
        var travel=Child("Travel",track.transform);
        travel.sizeDelta=new Vector2(54,30);
        handle=Decoration("Handle",new Color(.94f,.84f,.61f),travel);
        handle.rectTransform.sizeDelta=new Vector2(30,30);
        gem=Decoration("Gem",Color.white,handle.transform);
        gem.rectTransform.sizeDelta=new Vector2(18,18);
    }
}

internal sealed class ControlOutline : MaskableGraphic
{
    internal bool Corners;
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var rect=GetPixelAdjustedRect();
        float w=rect.width,h=rect.height;
        if(w<=0||h<=0)return;
        float stroke=Mathf.Min(Corners?3:1,Mathf.Min(w,h)*.5f);
        float arm=Mathf.Min(13,Mathf.Min(w,h)*.5f);
        void Strip(float x,float y,float width,float height)
        {
            int first=mesh.currentVertCount;
            mesh.AddVert(new Vector3(x,y),color,Vector2.zero);
            mesh.AddVert(new Vector3(x,y+height),color,Vector2.zero);
            mesh.AddVert(new Vector3(x+width,y+height),color,Vector2.zero);
            mesh.AddVert(new Vector3(x+width,y),color,Vector2.zero);
            mesh.AddTriangle(first,first+1,first+2);
            mesh.AddTriangle(first,first+2,first+3);
        }
        for(int i=0;i<2;i++)
        {
            float y=i==0?rect.yMin:rect.yMax-stroke;
            float x=i==0?rect.xMin:rect.xMax-stroke;
            Strip(rect.xMin,y,Corners?arm:w,stroke);
            Strip(x,rect.yMin,stroke,Corners?arm:h);
            if(!Corners)continue;
            Strip(rect.xMax-arm,y,arm,stroke);
            Strip(x,rect.yMax-arm,stroke,arm);
        }
    }
}
