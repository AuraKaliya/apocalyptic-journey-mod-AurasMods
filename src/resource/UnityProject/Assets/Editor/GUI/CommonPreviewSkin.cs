using System;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static CommonTheme Theme(Library library)=>library.theme??=new CommonTheme(library.Prefab("ControlTheme").transform);

        // Prefer the actual view role exported by the test player. For hand-authored
        // uGUI samples use their structural slots, including the nested clear button.
        static CommonSkin PreviewControl(CommonTheme art, Image surface, StudioPart part=null)
        {
            if(surface.TryGetComponent<CommonSkin>(out var bound))return bound;
            var t=surface.transform;
            var label=t.Find("Label")?.GetComponent<TMP_Text>();
            bool step=t.parent&&(t.parent.TryGetComponent<DetailStepper>(out _)||t.parent.name=="Stepper");
            bool selected=part?.Selected??(t.Find("Selection") is {} s&&s.gameObject.activeSelf);
            var key=surface.name;
            ControlFace face;
            if(surface.TryGetComponent<TMP_InputField>(out _))
                face=step?ControlFace.Number:t.Find("Clear")?ControlFace.Search:ControlFace.Input;
            else if(label&&t.Find("Emblem"))
                face=part?.Resource=="settings.heading"||t.Find("Emblem/Inset")?ControlFace.Heading:ControlFace.Section;
            else if(!t.Find("Busy"))return null;
            else if(t.Find("Track"))
            {
                face=ControlFace.Switch;
                selected=part?.Selected??((RectTransform)t.Find("Track/Travel/Handle")).anchorMin.x>.5f;
            }
            else if(t.Find("Check"))
            {
                face=ControlFace.Check;
                selected=part?.Selected??t.Find("Checkmark").gameObject.activeSelf;
            }
            else if(step)
            {
                face=t.GetSiblingIndex() switch {0=>ControlFace.Decrease,2=>ControlFace.Increase,_=>ControlFace.Check};
                if(t.Find("ToolGlyph") is {} glyph)glyph.gameObject.SetActive(false);
                if(face==ControlFace.Check&&label)label.fontSize=23;
            }
            else if(t.parent&&t.parent.TryGetComponent<DetailCard>(out _))face=ControlFace.DetailEntry;
            else if(t.Find("ToolGlyph")||StudioLayout.UsesOwnFace(t)||t.Find("NodeType")||t.Find("Disclosure")||
                    DetailLayout.IsTileAction(t))return null;
            else if(t.Find("Frame"))
                face=part?.Role=="Category"||key.StartsWith("Category-",StringComparison.Ordinal)?ControlFace.Category:ControlFace.Segment;
            else if(key=="Clear")face=ControlFace.Clear;
            else if(part?.HeaderClose==true)face=ControlFace.Close;
            else if(part?.HeaderBack==true)face=ControlFace.DetailBack;
            else if(part?.Resource=="detail.selection/Catalog")face=ControlFace.DetailEntry;
            else if(part?.Resource=="detail.disclosure")face=ControlFace.DetailDisclosure;
            else if(part?.Resource=="detail.link")face=ControlFace.DetailLink;
            else if(part?.Role=="Danger"||key=="Confirm"&&t.parent.name is "ConfirmDialog" or "ReplaceDialog")face=ControlFace.Danger;
            else if(part?.Role=="Primary"||key=="Confirm")face=ControlFace.Primary;
            else face=ControlFace.Ordinary;
            var skin=art.Bind(surface,face,selected);
            skin.Paint(selected,key=="Hover",key=="Pressed",key is "Focused" or "Edited" or "Cancel",part!=null?!part.Enabled:key is "Disabled" or "Waiting");
            return skin;
        }

        static void PrepareArt(GameObject root,Library library)
        {
            var art=Theme(library);
            foreach(var image in root.GetComponentsInChildren<Image>(true))
            {
                if(image.transform.parent&&image.transform.parent.TryGetComponent<CommonSkin>(out _)&&image.name!="Clear")continue;
                PreviewControl(art,image);
            }
        }
    }
}
