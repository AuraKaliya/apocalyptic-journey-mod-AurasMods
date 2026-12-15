using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    /// <summary>Shared by the production node library and the editable preview. The caller owns all events.</summary>
    public static class DiagramPaletteStyle
    {
        static Color Tone(string category)
        {
            switch(category)
            {
                case "Warm":return new Color32(246,193,111,255);
                case "Rose":return new Color32(233,156,159,255);
                case "Aqua":return new Color32(131,199,219,255);
                case "Green":return new Color32(166,214,156,255);
                case "Purple":return new Color32(205,169,230,255);
                case "Teal":return new Color32(120,193,170,255);
                default:return new Color32(220,201,166,255);
            }
        }

        static RectTransform Mark(Transform parent,string name,Vector2 point,Vector2 size,float angle,Color tone)
        {
            var mark=new GameObject(name,typeof(RectTransform),typeof(Image));
            var rect=(RectTransform)mark.transform;
            rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=new Vector2(0,.5f);
            rect.sizeDelta=size;
            rect.anchoredPosition=point;
            rect.localRotation=Quaternion.Euler(0,0,angle);
            var fill=mark.GetComponent<Image>();fill.raycastTarget=false;fill.color=tone;
            return rect;
        }

        public static void Apply(GameObject textButton,string category,bool heading,bool expanded)
        {
            var size=textButton.GetComponent<LayoutElement>();
            size.minHeight=size.preferredHeight=heading?42:36;
            var fill=textButton.GetComponent<Image>();
            fill.sprite=null;
            fill.color=heading?new Color32(45,36,68,255):new Color32(28,23,51,225);
            var caption=textButton.GetComponentInChildren<TMP_Text>(true);
            caption.alignment=TextAlignmentOptions.MidlineLeft;
            caption.color=heading?new Color32(241,216,163,255):new Color32(227,222,233,255);
            caption.fontSize=heading?21:19;
            caption.margin=new Vector4(heading?30:36,0,5,0);
            caption.textWrappingMode=TextWrappingModes.NoWrap;
            caption.overflowMode=TextOverflowModes.Ellipsis;
            if(!heading)
            {
                Mark(textButton.transform,"NodeType",new Vector2(23,0),new Vector2(6,6),45,Tone(category));
                return;
            }
            var arrow=Mark(textButton.transform,"Disclosure",new Vector2(16,0),new Vector2(14,14),0,Color.clear);
            Mark(arrow,"Top",new Vector2(7,2.75f),new Vector2(10,2.5f),-45,caption.color);
            Mark(arrow,"Base",new Vector2(7,-2.75f),new Vector2(10,2.5f),45,caption.color);
            Point(textButton,expanded);
        }

        public static void Point(GameObject heading,bool expanded)
        {
            var arrow=heading.transform.Find("Disclosure");
            if(arrow!=null)arrow.localRotation=Quaternion.Euler(0,0,expanded?-90:0);
        }
    }
}
