using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Shared between the actual window and the editor gallery. Sides yield space before the canvas.
    // Width and frame are owned by the row. Native dialog sprites include a large
    // transparent gutter and lose most of the text padding in compact rows.
    [DisallowMultipleComponent]
    public sealed class CommandRow : MonoBehaviour { }
    [DisallowMultipleComponent]
    public sealed class StudioPanes : MonoBehaviour { }

    internal sealed class CommandTrim : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r=GetPixelAdjustedRect();
            if(r.width<12||r.height<12)return;
            void Ring(float inset,float cut)
            {
                float x=r.xMin+inset,y=r.yMin+inset,w=r.xMax-inset,h=r.yMax-inset;
                void Add(float a,float b)=>mesh.AddVert(new Vector3(a,b,0),color,Vector2.zero);
                Add(x+cut,y);Add(x,y+cut);Add(x,h-cut);Add(x+cut,h);
                Add(w-cut,h);Add(w,h-cut);Add(w,y+cut);Add(w-cut,y);
            }
            Ring(0,4);Ring(1.4f,3);
            for(int i=0;i<8;i++)
            {
                int next=(i+1)%8;
                mesh.AddTriangle(i,next,8+i);
                mesh.AddTriangle(8+i,next,8+next);
            }
        }
    }

    public static class StudioLayout
    {
        public static bool IsRegion(string r)=>r=="gui.toolbar"||r=="gui.strip"||
            r=="gui.studio"||r=="gui.studioL"||r=="gui.studioR"||r=="gui.studioLR";

        public static void Apply(string key,HorizontalOrVerticalLayoutGroup row,Image surface)
        {
            bool strip=key=="gui.strip",bar=key=="gui.toolbar"||strip;
            if(bar)row.gameObject.AddComponent<CommandRow>();
            else row.gameObject.AddComponent<StudioPanes>();
            surface.color=bar?(strip?new Color32(30,25,54,255):new Color32(17,14,41,255)):new Color32(10,9,29,255);
            row.padding=bar?new RectOffset(10,10,5,5):new RectOffset(4,4,4,4);
            row.childAlignment=TextAnchor.MiddleLeft;
            row.spacing=bar?9:8;
            row.childForceExpandHeight=!bar;
            row.childForceExpandWidth=false;
            row.childControlHeight=row.childControlWidth=true;
        }

        public static bool IsCommand(Transform parent)=>parent.TryGetComponent<CommandRow>(out _)||
            parent.GetComponentInParent<StudioPanes>(true)!=null;

        public static void Availability(GameObject control,bool available)
        {
            // Dim the complete control including the glyph, trim and caption. The root
            // Button owns interaction. Fading its target image alone leaves bright gold text.
            if(!control.TryGetComponent<CanvasGroup>(out var layer))
            {
                if(available)return;
                layer=control.AddComponent<CanvasGroup>();
            }
            layer.alpha=available?1:.53f;
        }

        public static void PaneList(HorizontalOrVerticalLayoutGroup layout,Image fill)
        {
            layout.padding=new RectOffset(10,10,6,12);
            layout.childAlignment=TextAnchor.UpperLeft;
            layout.spacing=6;
            fill.color=new Color32(19,16,45,255);
        }

        public static void Command(Image face,TMPro.TMP_Text title,bool primary,bool danger=false)
        {
            face.sprite=null;
            face.color=danger?new Color32(63,28,48,255):primary?new Color32(111,78,50,255):new Color32(44,38,72,255);
            title.margin=new Vector4(8,3,8,3);
            title.textWrappingMode=TMPro.TextWrappingModes.NoWrap;
            title.overflowMode=TMPro.TextOverflowModes.Ellipsis;
            title.fontSize=20;
            title.enableAutoSizing=true;
            title.fontSizeMax=20;title.fontSizeMin=17;
            if(primary)title.fontStyle=TMPro.FontStyles.Bold;
            var trim=new GameObject("CommandTrim",typeof(RectTransform),typeof(CanvasRenderer)){layer=face.gameObject.layer};
            trim.transform.SetParent(face.transform,false);
            var graphic=trim.AddComponent<CommandTrim>();
            graphic.raycastTarget=false;
            graphic.color=danger?new Color32(201,121,128,255):primary?new Color32(252,213,139,255):new Color32(190,161,120,200);
            var t=graphic.rectTransform;
            t.anchorMin=Vector2.zero;t.anchorMax=Vector2.one;t.offsetMin=t.offsetMax=Vector2.zero;
        }

        public static void Cell(string key,GameObject item,int index,bool label,string title)
        {
            if(!item.TryGetComponent<LayoutElement>(out var size))size=item.AddComponent<LayoutElement>();
            size.layoutPriority=8;
            if(key=="gui.toolbar"||key=="gui.strip")
            {
                float measure=0;
                foreach(char c in title)measure+=c<128?12:23;
                size.minWidth=label?0:Mathf.Clamp(measure+20,50,114);
                size.preferredWidth=label?0:Mathf.Clamp(measure+40,76,210);
                size.flexibleWidth=label?1:0;
                if(item.TryGetComponent<TMPro.TMP_InputField>(out _))
                {
                    size.minWidth=66;size.preferredWidth=96;size.flexibleWidth=1;
                }
                else if(!label)size.minHeight=size.preferredHeight=42;
                if(label)
                {
                    var text=item.GetComponent<TMPro.TMP_Text>();
                    if(text!=null)
                    {
                        text.textWrappingMode=TMPro.TextWrappingModes.NoWrap;
                        text.overflowMode=TMPro.TextOverflowModes.Ellipsis;
                        text.color=new Color32(239,216,168,255);
                    }
                }
                return;
            }
            bool left=index==0&&key.Contains("L");
            bool right=key.EndsWith("R",System.StringComparison.Ordinal)&&index==(key.Contains("L")?2:1);
            size.minWidth=left?188:right?226:460;
            size.preferredWidth=left?270:right?320:620;
            size.flexibleWidth=left||right?0:1;
            size.minHeight=size.preferredHeight=80;
            size.flexibleHeight=1;
        }
    }
}
