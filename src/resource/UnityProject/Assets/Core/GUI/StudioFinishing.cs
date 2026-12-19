#nullable disable
using System;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Highlight only the changed run. Both sources may contain literal TMP tags.
    public sealed class StudioDifference:MonoBehaviour
    {
        TMP_Text caption;
        public int Begin {get;private set;}
        public int End {get;private set;}
        public Color32 Ink {get;private set;}
        internal void Bind(TMP_Text text,string other,Color32 color)
        {
            if(!caption){caption=text;caption.OnPreRenderText+=Highlight;}
            Ink=color;
            var value=caption.text;
            int start=0,limit=Math.Min(value.Length,other.Length);
            while(start<limit&&value[start]==other[start])start++;
            int tail=0;
            while(tail<limit-start&&value[value.Length-1-tail]==other[other.Length-1-tail])tail++;
            int end=value.Length-tail;
            if(start<end)
            {
                while(start>0&&char.IsDigit(value[start-1])&&char.IsDigit(value[start]))start--;
                while(end<value.Length&&char.IsDigit(value[end])&&char.IsDigit(value[end-1]))end++;
                if(start>0&&char.IsLowSurrogate(value[start]))start--;
                if(end<value.Length&&char.IsLowSurrogate(value[end]))end++;
            }
            Begin=start;End=end;
            caption.SetVerticesDirty();
        }
        void Highlight(TMP_TextInfo info)
        {
            for(int i=0;i<info.characterCount;i++)
            {
                var c=info.characterInfo[i];
                if(c.index>=End)break;
                if(c.index<Begin||!c.isVisible)continue;
                var colors=info.meshInfo[c.materialReferenceIndex].colors32;
                for(int j=0;j<4;j++)colors[c.vertexIndex+j]=Ink;
            }
        }
        void OnDestroy(){if(caption)caption.OnPreRenderText-=Highlight;}
    }

    // The workbench supplies semantic slots. Both the overlay and F7/F8 size the same
    // controls after binding, including a rebound scroll viewport or a swapped proof.
    public static class StudioFinishing
    {
        static readonly Color32 Gold=new(242,217,149,255),Text=new(240,234,223,255),
            Muted=new(204,197,217,255),Warning=new(255,193,132,255),Mint=new(119,226,193,255);
        static string Key(Transform t)=>t.name.StartsWith("Studio.",StringComparison.Ordinal)?t.name.Substring(7):t.name;
        public static bool Multiline(string name)=>name is "Description" or "WorkNote" or "PersonalNote" or "PublicNote";

        static void Width(LayoutElement e,float min,float preferred,float stretch=0)
        {
            e.minWidth=min;e.preferredWidth=preferred;e.flexibleWidth=stretch;
        }
        static void Height(LayoutElement e,float value,float stretch=0)
        {
            e.minHeight=e.preferredHeight=value;e.flexibleHeight=stretch;
        }
        static void Panel(Transform t,Func<string,Sprite> art,string id="SubtleSheet")
        {
            if(!t.TryGetComponent<Image>(out var img))return;
            img.sprite=art(id);img.type=Image.Type.Sliced;
            img.color=img.sprite?Color.white:new Color32(20,17,48,255);
        }
        static void Field(TMP_Text title,int size,Color color,TextAlignmentOptions alignment=TextAlignmentOptions.MidlineLeft)
        {
            if(!title)return;
            title.fontSize=title.fontSizeMax=size;title.fontSizeMin=Math.Min(size,16);
            title.color=color;title.alignment=alignment;
            title.richText=false;
        }
        public static void Illustrate(RectTransform frame,Sprite sprite)
        {
            var target=new GameObject("Illustration",typeof(RectTransform),typeof(Image)){layer=frame.gameObject.layer};
            var rect=(RectTransform)target.transform;rect.SetParent(frame,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=new Vector2(7,Key(frame)=="ArtOriginal"?7:55);
            rect.offsetMax=new Vector2(-7,-7);
            var img=target.GetComponent<Image>();img.sprite=sprite;img.raycastTarget=false;img.preserveAspect=true;
        }

        static void Backdrop(Transform frame,Func<string,Sprite> art)
        {
            if(frame.Find("ProofDial"))return;
            var dial=StudioLayout.Decor(frame,"ProofDial",art("AstralDial"));
            dial.color=new Color(1,.84f,.66f,.27f);
            dial.preserveAspect=true;
            dial.rectTransform.SetAsFirstSibling();
        }

        static void Reading(TMP_Text text,LayoutElement size,int minimum,int columns)
        {
            if(!text)return;
            text.textWrappingMode=TextWrappingModes.Normal;
            text.overflowMode=TextOverflowModes.Overflow;
            size.preferredHeight=-1;size.minHeight=minimum;size.flexibleHeight=0;
            if(text.font)return;
            // The font-free showcase substitutes Unity Text after building the view.
            int lines=0;
            foreach(var line in text.text.Split('\n'))lines+=Math.Max(1,(line.Length+columns-1)/columns);
            size.preferredHeight=Math.Max(minimum,lines*Mathf.CeilToInt(text.fontSize*1.48f)+8);
        }

        static void Selection(Transform t,Func<string,Sprite> art,bool caption)
        {
            if(t.Find("Selection") is not RectTransform frame||frame.Find("ChoiceCorners"))return;
            frame.anchorMin=Vector2.zero;frame.anchorMax=Vector2.one;
            frame.offsetMin=frame.offsetMax=Vector2.zero;
            var fill=frame.GetComponent<Image>();
            if(fill){fill.sprite=art("SegmentSelected");fill.type=Image.Type.Sliced;fill.color=Color.white;}
            StudioLayout.Decor(frame,"ChoiceCorners",art("FocusCorners"));
            if(!caption)return;
            var jewel=StudioLayout.Decor(frame,"Pick",art("SelectedLozenge")).rectTransform;
            jewel.anchorMin=jewel.anchorMax=Vector2.up;
            jewel.anchoredPosition=new Vector2(18,-19);jewel.sizeDelta=new Vector2(15,18);
        }

        internal static void Skin(RectTransform root,Func<string,Sprite> art)
        {
            bool match=false;
            foreach(Transform c in root)
                if(Key(c) is "PropertySheet" or "LargePreview" or "GalleryEditor" or "ArtEditor" or "CropEditor" or "ResizePrompt")
                    {match=true;break;}
            if(!match)return;
            TMP_Text manual=null,automatic=null;
            void Visit(Transform t,string parent)
            {
                var id=Key(t);
                bool scroll=t.TryGetComponent<ScrollRect>(out var viewport);
                Transform body=scroll?viewport.content:t;
                var row=body.GetComponent<HorizontalOrVerticalLayoutGroup>();
                bool grid=body.TryGetComponent<DetailGridLayout>(out var tiles);
                if(grid)tiles.Gap=10;
                if(!t.TryGetComponent<LayoutElement>(out var e))e=t.gameObject.AddComponent<LayoutElement>();
                e.layoutPriority=12;
                var text=t.GetComponent<TMP_Text>();
                if(row&&!scroll&&!t.TryGetComponent<CommandRow>(out _))
                {
                    if(t.TryGetComponent<Image>(out var bg))bg.color=Color.clear;
                    row.childForceExpandHeight=false;
                    row.childControlHeight=row.childControlWidth=true;
                    row.childForceExpandWidth=!(row is HorizontalLayoutGroup);
                    row.padding=new RectOffset();row.spacing=12;row.childAlignment=TextAnchor.MiddleLeft;
                }
                if(row&&scroll)
                {
                    Panel(t,art);
                    row.childAlignment=TextAnchor.UpperLeft;
                    row.childForceExpandWidth=true;
                    row.childForceExpandHeight=false;
                    row.padding=new RectOffset(28,28,22,22);row.spacing=14;
                }
                if(id.StartsWith("CopyPaper/",StringComparison.Ordinal)&&row)
                {
                    Panel(t,art,"SearchWell");
                    row.padding=new RectOffset(21,21,15,15);
                    row.childAlignment=TextAnchor.UpperLeft;
                    e.minHeight=parent=="ComparedVersions"?108:138;
                    e.preferredHeight=-1;e.flexibleHeight=0;
                }
                if(parent=="Brushes"){Brush(t,id,e);Selection(t,art,false);}
                if(parent=="ArtTiles"||id=="ArtOriginal")
                {
                    Height(e,id=="ArtOriginal"?254:182);
                    if(parent=="ArtTiles")
                    {
                        Selection(t,art,true);
                        Panel(t,art);
                        if(t.Find("ButtonRim") is {} rim)rim.gameObject.SetActive(false);
                    }
                    var label=t.GetComponentInChildren<TMP_Text>(true);
                    Field(label,18,Text,TextAlignmentOptions.Midline);
                    if(label)
                    {
                        var area=label.rectTransform;
                        area.anchorMin=area.anchorMax=Vector2.zero;
                        area.anchorMax=Vector2.right;area.pivot=new Vector2(.5f,0);
                        area.sizeDelta=new Vector2(-10,55);area.anchoredPosition=Vector2.zero;
                        label.margin=Vector4.zero;
                        label.enableAutoSizing=true;
                        label.textWrappingMode=TextWrappingModes.NoWrap;
                        label.overflowMode=TextOverflowModes.Ellipsis;
                    }
                    if(id=="ArtOriginal"&&t.TryGetComponent<CanvasGroup>(out var opacity))opacity.alpha=1;
                }
                switch(id)
                {
                    case "ArtEditor":case "GalleryEditor":case "CropEditor":
                        Height(e,60,1);row.spacing=12; break;
                    case "ArtTabs":Height(e,46);break;
                    case "DrawMode":case "GameArt":case "ImportImage":Width(e,132,164);break;
                    case "CanvasSize":Width(e,94,100);break;
                    case "ArtBoard":case "CropBoard":case "Gallery":case "PropertySheet":case "LargePreview":case "ResizeImages":
                        Height(e,100,1);row.childForceExpandHeight=true;
                        row.spacing=id=="PropertySheet"?24:14;
                        if(id=="PropertySheet")row.padding=new RectOffset(45,45,0,0);
                        if(id=="LargePreview"){row.padding=new RectOffset(64,64,30,30);Panel(t,art);}
                        break;
                    case "Props":Width(e,785,900,1);row.spacing=22;row.padding=new RectOffset(42,42,24,30);break;
                    case "ProofColumn":Width(e,385,621);row.spacing=13;break;
                    case "field.Name":case "PriceAndRarity":case "UseAndTags":case "CopyMode":case "CopyActions":
                    case "ExampleHeader":case "BasicHeader":case "CropActions":case "ResizeActions":case "ArtFilters":
                        Height(e,50);break;
                    case "caption.Name":case "CardType":case "Energy":Width(e,106,126);Field(text,20,Text);break;
                    case "Name":Height(e,48);Width(e,200,330,1);break;
                    case "Cost":
                        Width(e,69,104,1);Height(e,48);
                        foreach(var c in t.GetComponentsInChildren<TMP_Text>(true))Field(c,22,Text,TextAlignmentOptions.Midline);
                        break;
                    case "Grade":Width(e,64,136);Field(text,20,Text,TextAlignmentOptions.MidlineRight);break;
                    case "Costs":Width(e,180,230);row.spacing=0;Height(e,48);break;
                    case "Less":case "MoreEnergy":Width(e,48,48);Height(e,48);break;
                    case "Grades":case "Targeting":Width(e,316,380,1);Height(e,48);break;
                    case "CopySwitch":Width(e,256,298);Height(e,46);break;
                    case "WorkBurnout":case "WorkRetain":Width(e,108,139);Height(e,46);break;
                    case "Basic":case "Example":case "Keywords":case "Copy":case "Flavor":
                    case "UseTitle":case "CropTitle":case "SideTitle":case "PaletteTitle":case "ResultTitle":
                        Field(text,22,Gold);Height(e,41);break;
                    case "FlavorText":Field(text,21,Muted);Reading(text,e,70,29);break;
                    case "ActionSpace":Width(e,10,40,1);Height(e,6);break;
                    case "PreviewActions":Height(e,48);row.childAlignment=TextAnchor.MiddleCenter;break;
                    case "KeepCopy":case "UseGenerated":case "ViewGraph":case "CopyGenerated":case "CompareCopy":
                    case "LocateIssue":case "RestoreTarget":Width(e,175,228);Height(e,46);break;
                    case "Description":case "WorkNote":
                        Height(e,id=="Description"?138:110);
                        if(t.TryGetComponent<TMP_InputField>(out var input))
                        {
                            input.lineType=TMP_InputField.LineType.MultiLineNewline;
                            var editor=input.textComponent??t.Find("Viewport/Value")?.GetComponent<TMP_Text>();
                            if(editor)
                            {
                                Field(editor,20,Text,TextAlignmentOptions.TopLeft);
                                editor.textWrappingMode=TextWrappingModes.Normal;
                                editor.margin=new Vector4(10,13,10,8);
                            }
                        }
                        break;
                    case "FullName":Field(text,36,Gold);Reading(text,e,63,17);break;
                    case "FullMeta":Field(text,21,Text);Height(e,46);break;
                    case "EffectTitle":Field(text,22,Gold);Height(e,49);break;
                    case "EffectBody":case "AutomaticDescription":case "ManualVersion":case "AutomaticVersion":
                        if(id=="ManualVersion")manual=text;
                        if(id=="AutomaticVersion")automatic=text;
                        Field(text,id=="EffectBody"?23:20,Text);
                        Reading(text,e,52,parent=="FullText"?28:parent.Contains("Version")?18:40);
                        break;
                    case "ManualTitle":case "AutomaticTitle":case "OriginalSize":case "ConvertedSize":Field(text,18,Muted);break;
                    case "NameWarning":case "TargetConflict":case "FlavorWarning":case "ReviewWarning":case "LongCopy":case "CopyWarning":
                    case "Unfinished":case "ResizeHint":Field(text,19,Warning);Height(e,36);break;
                    case "Keyword/Burnout":case "Keyword/Retain":Field(text,19,Text);Height(e,40);break;
                    case "Proof":Height(e,502);Backdrop(t,art);break;
                    case "Enlarge":Width(e,170,180);Height(e,44);break;
                    case "ExpandedProof":Width(e,480,690,1);Height(e,300,1);Backdrop(t,art);break;
                    case "FullText":Width(e,545,810,1);row.padding=new RectOffset(42,42,78,40);row.spacing=25;break;
                    case "ProofTitle":Field(text,30,Gold);break;
                    case "ProofHeader":case "ProofActions":Height(e,66);row.spacing=18;break;
                    case "StudioMessage" when parent=="ProofActions":
                        Height(e,62);Width(e,200,670,1);Field(text,20,Text);
                        if(text)text.textWrappingMode=TextWrappingModes.Normal;
                        break;
                    case "Craft" when parent=="ProofActions":
                    case "ConfirmCraft":case "CancelCraft":case "ReturnToCanvas":Width(e,210,235);Height(e,52);break;
                    case "Brushes":Width(e,114,132);Panel(t,art);row.padding=new RectOffset(9,9,13,13);row.spacing=10;break;
                    case "InkSide":Width(e,340,426);Panel(t,art);row.padding=new RectOffset(26,26,14,14);row.spacing=9;break;
                    case "CanvasArea":Width(e,430,600,1);Panel(t,art);row.padding=new RectOffset(10,10,8,8);break;
                    case "Paint":case "CropFrame":Height(e,160,1);break;
                    case "Navigation":case "Zoom":case "ArtPages":Height(e,48);break;
                    case "Scale" when parent is "Navigation" or "Zoom":
                    case "ArtPage":
                        Width(e,100,126);Field(text,21,Text,TextAlignmentOptions.Midline);break;
                    case "InkProof":Height(e,215,1);break;
                    case "Swatches":Height(e,168);break;
                    case "RecentTitle":Field(text,18,Muted);Height(e,30);break;
                    case "RecentColors":Height(e,42);break;
                    case "CropSource":case "CropSettings":
                        if(id=="CropSource")Width(e,515,807,1);else Width(e,470,608);
                        Panel(t,art);row.spacing=19;row.padding=new RectOffset(34,34,22,22);break;
                    case "CropResult":Height(e,184,1);break;
                    case "Dimensions":case "Fit":Height(e,48);break;
                    case "GalleryCatalog":Width(e,695,960,1);Panel(t,art);row.padding=new RectOffset(25,25,16,10);break;
                    case "ArtSearch":Width(e,220,360,1);Height(e,46);break;
                    case "ArtSource":Width(e,420,558);Height(e,46);break;
                    case "ArtScroll":row.padding=new RectOffset(2,2,4,5);Height(e,90,1);break;
                    case "ArtTiles":if(grid)tiles.Gap=10;break;
                    case "ImageActions":Width(e,520,666);row.spacing=12;break;
                    case "ArtComparison":Height(e,330);row.childForceExpandHeight=true;break;
                    case "OriginalColumn":case "SampleColumn":row.spacing=6;row.childAlignment=TextAnchor.UpperCenter;break;
                    case "ArtConverted":Height(e,254);break;
                    case "ArtName":Field(text,25,Gold);Height(e,41);break;
                    case "ArtProvider":case "ArtAliases":Field(text,18,Muted);Reading(text,e,36,26);break;
                    case "ArtTrialProof":Height(e,410);break;
                    case "OriginalTitle":case "ConvertedTitle":Field(text,20,Text,TextAlignmentOptions.Midline);Height(e,33);break;
                    case "ArtSize":case "TrialArt":case "Recreate":Height(e,46);break;
                    case "ResizePrompt":row.padding=new RectOffset(332,332,65,65);row.spacing=22;Panel(t,art);Height(e,260,1);break;
                    case "BeforeCanvas":case "AfterCanvas":Width(e,260,406,1);break;
                    case "BeforeArt":case "AfterArt":Height(e,190,1);break;
                    case "BeforeLabel":case "AfterLabel":Field(text,21,Gold,TextAlignmentOptions.Midline);Height(e,45);break;
                }
                if(t.TryGetComponent<StudioDivider>(out var divider))divider.Apply();
                if(!row&&!grid)return;
                foreach(Transform child in body)
                    if(child.gameObject.activeSelf&&(!child.TryGetComponent<LayoutElement>(out var layout)||!layout.ignoreLayout))
                        Visit(child,id);
            }
            foreach(Transform part in root)
                if(part.gameObject.activeSelf&&Key(part)!="WindowFrame"&&Key(part)!="StudioHeader")
                    Visit(part,"");
            if(manual&&automatic)
            {
                (manual.GetComponent<StudioDifference>()??manual.gameObject.AddComponent<StudioDifference>()).Bind(manual,automatic.text,Warning);
                (automatic.GetComponent<StudioDifference>()??automatic.gameObject.AddComponent<StudioDifference>()).Bind(automatic,manual.text,Mint);
            }
        }

        static void Brush(Transform t,string key,LayoutElement size)
        {
            Height(size,58,1);
            var title=t.GetComponentInChildren<TMP_Text>(true);
            Field(title,18,key=="ClearArt"?Warning:Text,TextAlignmentOptions.Midline);
            if(title)title.margin=new Vector4(2,29,2,0);
            if(t.Find("StudioGlyph"))return;
            DiagramGlyph.Add(t,key switch{
                "Pencil"=>"Pencil","Erase"=>"Erase","Flood"=>"Flood","Picker"=>"Picker",
                "Pan"=>"Pan","CenterArt"=>"Fit","Grid"=>"Grid",_=>"Delete"
            },new Vector2(0,13),25,key=="ClearArt"?Warning:Gold,.5f);
        }
    }
}
