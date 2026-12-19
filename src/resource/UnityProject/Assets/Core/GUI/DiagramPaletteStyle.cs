using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    /// <summary>Shared by the production node library and the editable preview. The caller owns all events.</summary>
    public static class DiagramPaletteStyle
    {
        static string Topic(string id)=>id.Split('/')[^1] switch
        {
            "Favorite"=>"Fav","Recent"=>"Clock","Entry"=>"Star","Effect"=>"Blade","Data"=>"Eye","Actor"=>"Team",
            "Value"=>"Add","Condition"=>"Less","Flow"=>"Branch","Variable"=>"Record","Fragments"=>"Stack","Combinations"=>"Layers",_=>"Note"
        };

        public static void Apply(GameObject textButton,string category,bool heading,bool expanded)
        {
            var size=textButton.GetComponent<LayoutElement>();
            size.minHeight=size.preferredHeight=heading?38:33;
            var fill=textButton.GetComponent<Image>();
            fill.sprite=null;
            fill.color=heading?new Color32(45,36,68,144):new Color32(28,23,51,60);
            var caption=textButton.GetComponentInChildren<TMP_Text>(true);
            caption.alignment=TextAlignmentOptions.MidlineLeft;
            caption.color=heading?new Color32(241,216,163,255):new Color32(227,222,233,255);
            caption.fontSize=heading?18:16;
            caption.margin=new Vector4(heading?38:52,0,5,0);
            caption.textWrappingMode=TextWrappingModes.NoWrap;
            caption.overflowMode=TextOverflowModes.Ellipsis;
            var data=category.Split('|');
            var style=data[0].Split('.');
            if(!heading)
            {
                var node=DiagramGlyph.Add(textButton.transform,style.Length>1?style[1]:"Star",new Vector2(33,0),18,DiagramGlyph.Tint(style[0]));
                node.name=data.Length>1?"NodeType:"+data[1]:"NodeType";
                if(data.Length>1)textButton.AddComponent<DiagramPaletteDrag>();
                return;
            }
            DiagramGlyph.Add(textButton.transform,Topic(textButton.name),new Vector2(18,0),21,caption.color);
            var arrow=DiagramGlyph.Add(textButton.transform,"Right",new Vector2(-15,0),17,caption.color,1);
            arrow.name="Disclosure";
            Point(textButton,expanded);
        }

        public static void Point(GameObject heading,bool expanded)
        {
            var arrow=heading.transform.Find("Disclosure");
            if(arrow!=null)arrow.localRotation=Quaternion.Euler(0,0,expanded?-90:0);
        }
    }

    // Preserve the outer list's vertical scroll. Only an intentional drag out of the library can place a node.
    internal sealed class DiagramPaletteDrag:MonoBehaviour,IInitializePotentialDragHandler,IBeginDragHandler,IDragHandler,IEndDragHandler
    {
        ScrollRect list=null!;
        GameObject destination=null!;
        public void OnInitializePotentialDrag(PointerEventData e)
        {
            list=GetComponentInParent<ScrollRect>();
            if(list)list.OnInitializePotentialDrag(e);
        }
        public void OnBeginDrag(PointerEventData e)
        {
            e.eligibleForClick=false;
            destination=null!;
            var d=e.position-e.pressPosition;
            if(list&&Mathf.Abs(d.y)>Mathf.Abs(d.x)*1.6f)
            {
                list.OnBeginDrag(e);
                e.pointerDrag=list.gameObject;
                return;
            }
            var panes=GetComponentInParent<StudioPanes>();
            if(!panes)return;
            foreach(var drop in panes.GetComponentsInChildren<IDropHandler>())
            {
                if(drop is not UnityEngine.Component surface||drop is not IInitializePotentialDragHandler begin)continue;
                destination=surface.gameObject;
                begin.OnInitializePotentialDrag(e);
                break;
            }
        }
        public void OnDrag(PointerEventData e){}
        public void OnEndDrag(PointerEventData e)
        {
            if(destination)ExecuteEvents.Execute(destination,e,ExecuteEvents.endDragHandler);
            destination=null!;list=null!;
        }
    }
}
