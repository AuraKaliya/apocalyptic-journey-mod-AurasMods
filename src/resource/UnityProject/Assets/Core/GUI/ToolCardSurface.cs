#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    /// <summary>Shared by the live settings page and its Unity gallery. Child controls retain their own events.</summary>
    [DisallowMultipleComponent]
    public sealed class ToolCardSurface : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        const int CommandWidth=104, FoldWidth=34, Gap=6;
        static readonly Color Idle=new Color32(24,22,52,255);
        static readonly Color Raised=new Color32(42,36,72,255);
        static readonly Color IdleTint=new Color(Idle.r/Raised.r,Idle.g/Raised.g,Idle.b/Raised.b);
        public static readonly Color Ivory=new Color32(231,210,165,255);
        static readonly Color Edge=new Color32(107,91,79,165);
        Image? surface;

        static Image Decoration(Transform parent,string name,Color tint)
        {
            var item=new GameObject(name,typeof(RectTransform)){layer=parent.gameObject.layer};
            item.transform.SetParent(parent,false);
            var image=item.AddComponent<Image>();
            image.color=tint;
            image.raycastTarget=false;
            return image;
        }

        void Attach(Image background)
        {
            surface=background;
            surface.color=Raised;
            surface.canvasRenderer.SetColor(IdleTint);
            surface.raycastTarget=true;
            // Leave a quiet one-pixel outline even when the host scales the whole canvas down.
            foreach(var axis in new[]{0,1})
            foreach(var side in new[]{0,1})
            {
                var line=Decoration(transform,"Fillet",Edge);
                line.gameObject.AddComponent<LayoutElement>().ignoreLayout=true;
                var edge=line.rectTransform;
                var min=Vector2.zero;
                var max=Vector2.one;
                min[axis]=max[axis]=side;
                edge.anchorMin=min;
                edge.anchorMax=max;
                var inset=(axis==0?Vector2.right:Vector2.up)*1.4f;
                edge.offsetMin=side==0?Vector2.zero:-inset;
                edge.offsetMax=side==0?inset:Vector2.zero;
            }
        }

        public void OnPointerEnter(PointerEventData e){if(surface!=null)surface.CrossFadeColor(Color.white,.11f,true,false);}
        public void OnPointerExit(PointerEventData e){if(surface!=null)surface.CrossFadeColor(IdleTint,.11f,true,false);}
        void OnDisable(){if(surface!=null)surface.CrossFadeColor(IdleTint,0,true,false);}

        public static bool Panel(string role,HorizontalOrVerticalLayoutGroup layout,Image background)
        {
            if(role!="tool.card"&&role!="tool.header"&&role!="tool.identity"&&role!="tool.actions"&&
                role!="tool.slot"&&role!="tool.details")return false;
            background.color=Color.clear;
            background.raycastTarget=false;
            layout.childControlWidth=layout.childControlHeight=true;
            layout.childForceExpandWidth=role=="tool.card"||role=="tool.details";
            layout.childForceExpandHeight=false;
            layout.childAlignment=role=="tool.actions"?TextAnchor.MiddleRight:TextAnchor.MiddleLeft;
            layout.spacing=role switch{"tool.header"=>10,"tool.identity"=>13,"tool.actions"=>Gap,"tool.details"=>5,_=>0};
            layout.padding=role switch
            {
                "tool.header"=>new RectOffset(17,10,12,12),
                "tool.details"=>new RectOffset(14,14,6,12),
                _=>new RectOffset()
            };
            if(role=="tool.actions")layout.gameObject.AddComponent<CommandRow>();
            if(role=="tool.card")layout.gameObject.AddComponent<ToolCardSurface>().Attach(background);
            if(role=="tool.details")background.color=new Color32(13,12,38,135);
            return true;
        }

        static LayoutElement Size(GameObject cell,float width)
        {
            if(!cell.TryGetComponent<LayoutElement>(out var size))size=cell.AddComponent<LayoutElement>();
            size.layoutPriority=4;
            size.minWidth=size.preferredWidth=width;
            size.flexibleWidth=width==0?1:0;
            size.flexibleHeight=0;
            return size;
        }

        // Retained views reapply these assignments after inserting, removing or reordering individual cells.
        public static bool Cell(string role,GameObject cell,int index,int commands=0)
        {
            switch(role)
            {
                case "tool.card":
                    Size(cell,0);
                    return true;
                case "tool.header":
                    Size(cell,index==0?0:commands*(CommandWidth+Gap)+FoldWidth);
                    return true;
                case "tool.identity":
                    var icon=Size(cell,index==0?36:0);
                    if(index==0)icon.minHeight=icon.preferredHeight=36;
                    return true;
                case "tool.actions":
                    if(!cell.activeSelf)return true;
                    var control=Size(cell,index==2?FoldWidth:CommandWidth);
                    control.minHeight=control.preferredHeight=index==0?40:48;
                    return true;
                default:return false;
            }
        }

        public static Graphic Symbol(Image background,bool restore,bool expanded)
        {
            background.color=Color.clear;
            var item=new GameObject(restore?"Restore":"Chevron",typeof(RectTransform),typeof(CanvasRenderer)){layer=background.gameObject.layer};
            item.transform.SetParent(background.transform,false);
            var mark=item.AddComponent<ToolCardMark>();
            mark.rectTransform.sizeDelta=new Vector2(24,24);
            mark.Restore=restore;
            mark.color=Ivory;
            mark.raycastTarget=false;
            Point(mark,expanded);
            return mark;
        }

        public static void Point(Graphic mark,bool expanded)=>
            mark.rectTransform.localRotation=Quaternion.Euler(0,0,expanded?180:0);
    }

    internal sealed class ToolCardMark : MaskableGraphic
    {
        internal bool Restore;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            void Line(Vector2 from,Vector2 to)
            {
                int start=mesh.currentVertCount;
                var half=Vector2.Perpendicular(to-from).normalized*1.25f;
                mesh.AddVert(from+half,color,Vector2.zero);
                mesh.AddVert(to+half,color,Vector2.zero);
                mesh.AddVert(to-half,color,Vector2.zero);
                mesh.AddVert(from-half,color,Vector2.zero);
                mesh.AddTriangle(start,start+1,start+2);
                mesh.AddTriangle(start,start+2,start+3);
            }
            if(!Restore)
            {
                Line(new Vector2(-8,4),new Vector2(.8f,-4.8f));
                Line(new Vector2(8,4),new Vector2(-.8f,-4.8f));
                return;
            }
            Vector2 Tip(int step)
            {
                var angle=(15*step-135)*Mathf.Deg2Rad;
                return 8*new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            }
            for(int step=0;step<19;step++)Line(Tip(step),Tip(step+1));
            Line(new Vector2(-8,9),new Vector2(-8,2));
            Line(new Vector2(-9,2),new Vector2(-2,2));
        }
    }
}
