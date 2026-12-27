using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static readonly (string label,string sample)[] MediaExamples={
            ("完整卡牌对照","VisualCards"),("牌面尺寸","VisualScale"),("动态特效","VisualEffects"),("已应用外观","VisualApplied"),
            ("批量操作","VisualBatch"),("持续规则","VisualRule"),("个人素材","VisualMaterials"),
            ("角色试穿","RoleSelection"),("动作预览","RoleOptions"),("战斗表现","RoleBattle"),("地图形象","RoleMap"),
            ("表情作品库","EmojiHome"),("像素画板","EmojiCanvas"),("自定义颜色","EmojiColor"),("洋葱皮与选区","EmojiOnion"),("收藏列表","EmojiFavorites"),("更新收藏","EmojiUpdate"),("适配两秒","EmojiFit"),("时间轴","EmojiPlayback")
        };
        static bool MediaExample(string name)=>name.StartsWith("Visual",StringComparison.Ordinal)||
            name.StartsWith("Emoji",StringComparison.Ordinal)||name.StartsWith("Role",StringComparison.Ordinal)&&name!="RoleOverview"&&name!="RoleGeneral";
#pragma warning disable 649
        [Serializable] sealed class BitmapExample
        {
            public int Width,Height,Limit;
            public string[] Frames;
            public int[] Ms;
            public bool Repeat,Hover;
        }
        [Serializable] sealed class PixelExample
        {
            public int Width,Height;
            public int[] Selection;
            public uint BrushRgba;
            public string Gesture,Rgba;
        }
#pragma warning restore 649
        static object Drawing(PixelExample source)
        {
            Type Contract(string name)=>StudioRuntime.Api.GetType("Aura.Core.Api.Presentation."+name,true);
            if(source==null)throw new InvalidDataException("Missing pixel art. Refresh the studio samples.");
            var raw=Convert.FromBase64String(source.Rgba);
            var type=Contract("PixelCanvas");
            if(source.Gesture=="Palette")
            {
                var colors=Enumerable.Range(0,raw.Length/4).Select(i=>(uint)(raw[4*i]<<24|raw[4*i+1]<<16|raw[4*i+2]<<8|raw[4*i+3])).ToArray();
                return type.GetMethod("Swatches").Invoke(null,new object[]{source.Width,source.Height,colors,source.BrushRgba});
            }
            var viewport=Activator.CreateInstance(Contract("PixelCanvasViewport"));
            var model=Activator.CreateInstance(type,source.Width,source.Height,raw,source.BrushRgba,Enum.Parse(Contract("PixelCanvasGesture"),source.Gesture),viewport);
            return source.Selection?.Length==4?type.GetMethod("WithSelection").Invoke(model,source.Selection.Cast<object>().ToArray()):model;
        }
        static void StudioMedia(RectTransform host,StudioPart part,List<Object> assets,LayoutElement size)
        {
            if(part.Kind=="Slider")
            {
                size.minHeight=size.preferredHeight=36;
                void Layer(string name,float low,float high,float y,Color tint)
                {
                    var r=Rect(name,host);Anchor(r,low,.5f,high,.5f,0,-y,0,y);
                    var image=r.gameObject.AddComponent<Image>();image.color=tint;image.raycastTarget=false;
                }
                Layer("Track",.04f,.96f,5,new Color32(44,38,70,255));
                float value=.04f+.92f*part.Fraction;
                Layer("Filled",.04f,value,3,new Color32(208,159,86,255));
                Layer("Grip",value-.014f,value+.014f,10,new Color32(255,218,143,255));return;
            }
            var rect=Rect("Image",host);Anchor(rect,0,0,1,1);
            var data=part.Bitmap;
            var fit=rect.gameObject.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;fit.aspectRatio=(float)data.Width/data.Height;
            rect.gameObject.AddComponent<FrameStrip>().Bind(data.Width,data.Height,data.Frames.Select(Convert.FromBase64String).ToArray(),
                data.Ms??new[]{150},data.Repeat,data.Hover,data.Limit);
            size.minHeight=80;size.preferredHeight=180;
        }
        static void CheckPortraitLayers(Camera camera,Canvas canvas,RectTransform screen,
            Dictionary<string,RectTransform> nodes,List<Object> assets)
        {
            var stage=nodes["Stage"];
            var dial=stage.Find("StarChart");
            var preview=nodes["PreviewImage"];
            const string original="Terrias/Resources/Characters/Wuna/StatusPortrait.png";
            const string saint="Terrias/Resources/Characters/Wuna/Skins/WhiteSun/Status.png";
            // The stage survives a selection. Replace the image and revisit the existing siblings
            // in the same order as a retained refresh, including a second round trip.
            foreach(var path in new[]{original,saint,original,saint})
            {
                var next=Object.Instantiate(preview,stage,false);
                Object.DestroyImmediate(preview.gameObject);
                preview=next;
                for(int i=preview.childCount-1;i>=0;i--)Object.DestroyImmediate(preview.GetChild(i).gameObject);
                ExamplePicture(preview,path,assets);
                int slot=StudioLayout.FirstContentIndex(stage);
                nodes["Views"].SetSiblingIndex(slot++);
                preview.SetSiblingIndex(slot++);
                nodes["Poses"].SetSiblingIndex(slot);
                Canvas.ForceUpdateCanvases();
                if(!dial||dial.GetSiblingIndex()!=0||preview.GetSiblingIndex()!=2||stage.childCount!=4)
                    throw new InvalidDataException("Portrait backdrop moved during selection of "+path);
            }
            // Show only the live stage. The surrounding catalog is the editor's generic test data.
            stage.SetParent(canvas.transform,false);
            screen.gameObject.SetActive(false);
            nodes["Views"].gameObject.SetActive(false);
            nodes["Poses"].gameObject.SetActive(false);
            Anchor(stage,0,0,1,1);
            Render(camera,canvas,"Wuna-WhiteSun-Layers",1140,900);
        }

        static string SourceFile(string relative)=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../",relative));
        static Sprite ProjectImage(string relative,List<Object> assets)=>ExampleSprite(relative,SourceFile(relative),assets);
        const string Costume="Terrias/Resources/Media/Skins/Terrias_wuna_wuna/summer_cool/";
        static void MotionExample(RectTransform parent,string pose,List<Object> assets)
        {
            var slot=Rect("Pose",parent);Anchor(slot,0,0,1,1);
            var image=slot.gameObject.AddComponent<Image>();image.preserveAspect=true;image.raycastTarget=false;
            var frames=Directory.GetFiles(SourceFile(Costume+pose),"*.png").OrderBy(p=>p).Select(p=>ExampleSprite(p,p,assets)).ToArray();
            image.sprite=frames[pose=="Idle"?3:0];
            if(frames.Length>1)slot.gameObject.AddComponent<PreviewMotion>().Bind(frames);
        }
        static readonly string[] SampleCards={"solar_coronation","solar_ignition","solar_return","solar_eclipse","burning_crown_oath","solar_scorching_light","solar_prayer","crown_radiance","blazing_crown_collapse"};
        static Sprite CardExampleArt(string id,List<Object> assets)
        {
            int.TryParse(id.Replace("Sun",""),out int index);
            return ProjectImage("Terrias/ModResource/Images/Card/Terrias/"+SampleCards[Mathf.Clamp(index,0,SampleCards.Length-1)]+".png",assets);
        }
        static void ExampleThumbnail(RectTransform button,string id,List<Object> assets)
        {
            var image=Rect("Illustration",button);Anchor(image,.04f,.28f,.96f,.96f);
            var picture=image.gameObject.AddComponent<Image>();picture.preserveAspect=true;picture.sprite=CardExampleArt(id,assets);picture.raycastTarget=false;
            var label=button.GetComponentInChildren<TMP_Text>(true);
            if(label)
            {
                Anchor(label.rectTransform,0,0,1,.27f,3,0,-3,0);
                label.enableAutoSizing=true;label.fontSizeMax=19;label.fontSizeMin=14;label.margin=Vector4.zero;
            }
        }
        static void StyleExample(RectTransform face,ProofSample card,List<Object> assets)
        {
            InventoryLayout.Illustrate(face,CardExampleArt(card.Subject,assets));
            const string basePath="Terrias/Resources/Media/Cards/Frames/";
            string theme=card.Theme switch{"PaletteLab/Moon"=>"radiant-moon","PaletteLab/Star"=>"morning-star",_=>"solar"};
            var frame=ProjectImage(basePath+theme+"/frame.png",assets);
            face.GetComponent<CardDisplay>().SetFrame(frame,theme!="solar"?null:ProjectImage(basePath+"solar/background.png",assets));
            if(card.Effect!="PaletteLab/Foil")return;
            var path=SourceFile("Terrias/Resources/Media/Cards/Effects/auratools_visuals");
            var bundle=AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(b=>b.name=="auratools_visuals");
            bool opened=!bundle;if(opened)bundle=AssetBundle.LoadFromFile(path);
            if(!bundle)return;
            try
            {
                var origin=bundle.LoadAsset<Material>("assets/auratoolsexp/visuals/materials/cardframeeffectui.mat");
                if(!origin||!origin.shader||!origin.shader.isSupported){Debug.LogWarning("[Visual] Unsupported UI shader");return;}
                var paint=new Material(origin){hideFlags=HideFlags.HideAndDontSave};assets.Add(paint);
                paint.mainTexture=frame.texture;paint.SetTexture("_FoilTex",ProjectImage("Terrias/Resources/Media/Cards/Effects/foil-holo/foil.png",assets).texture);
                paint.SetFloat("_TerriasOverlayMode",0);paint.SetFloat("_TerriasFrameOnlyOverlay",0);
                paint.SetFloat("_TerriasEffectMode",.23f);paint.SetFloat("_TerriasFoilMode",1.603f);paint.SetFloat("_TerriasFlowScale",1.603f);
                paint.SetColor("_TerriasHoloColorA",new Color32(255,240,166,255));paint.SetColor("_TerriasHoloColorB",new Color32(166,242,255,255));
                paint.SetColor("_TerriasHoloColorC",new Color32(231,169,197,255));
                paint.SetFloat("_TerriasEffectIntensity",1.2f);paint.SetFloat("_TerriasFlowSpeed",-1.5f);paint.SetFloat("_TerriasRainbowStrength",.8f);
                var frameLayer=face.Find("Frame");
                var front=Rect("Effect",frameLayer);Anchor(front,0,0,1,1);
                var overlay=front.gameObject.AddComponent<Image>();overlay.sprite=frame;overlay.raycastTarget=false;
                overlay.material=paint;
            }
            finally{if(opened)bundle.Unload(false);}
        }
    }

    [ExecuteAlways]
    internal sealed class PreviewMotion:MonoBehaviour
    {
        Sprite[] sprites;
        float start;
        internal void Bind(Sprite[] images){sprites=images;start=Time.realtimeSinceStartup;}
        void Update()
        {
            if(sprites==null)return;
            GetComponent<Image>().sprite=sprites[(3+(int)((Time.realtimeSinceStartup-start)*5))%sprites.Length];
        }
    }
}
