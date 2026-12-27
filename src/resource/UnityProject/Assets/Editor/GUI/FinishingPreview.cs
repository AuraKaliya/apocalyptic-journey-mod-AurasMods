using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Only the editor fixture can resolve this closed list of local example names.
        static Texture2D LoadStudy(string id)
        {
            const string prefix="Terrias_terrias_";
            if(id.StartsWith(prefix,StringComparison.Ordinal))id=id.Substring(prefix.Length);
            if(id=="gilded_butterfly")id="gold_butterfly";
            string file=id switch {
                "garden"=>"Resources/Media/Scenery/samsara_garden.png",
                "void_study"=>"../AuraTools/GUI/Masters/CardStudio/Finishing/VoidStudy.png",
                "gold_butterfly"=>"ModResource/Images/Card/Gold/鎏金蝴蝶.png",
                "morning_star_stage" or "star_map"=>"ModResource/Images/Card/MorningStar/"+id+".png",
                "spark" or "afterglow_omen_card" or "burning_crown_oath" or "draw_flame" or
                "gathered_flame_shield" or "morning_light_bulwark" or "solar_coronation" or
                "radiant_flame_slash" or "ember_tower" or "solar_prayer" or
                "solar_ignition"=>"ModResource/Images/Card/Terrias/"+id+".png",
                _=>throw new InvalidDataException("Unknown studio illustration "+id)
            };
            var bytes=File.ReadAllBytes(Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias",file)));
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
            if(texture.LoadImage(bytes))return texture;
            Object.DestroyImmediate(texture);
            throw new InvalidDataException("Invalid art sample "+file);
        }

        static Tuple<int,int,byte[]> ReadSampleImage(string id)
        {
            var texture=LoadStudy(id);
            try
            {
                var pixels=texture.GetPixels32();
                var bytes=new byte[pixels.Length*4];
                int i=0;
                foreach(var c in pixels)
                {
                    bytes[i++]=c.r;bytes[i++]=c.g;bytes[i++]=c.b;bytes[i++]=c.a;
                }
                return Tuple.Create(texture.width,texture.height,bytes);
            }
            finally{Object.DestroyImmediate(texture);}
        }
        static Sprite StudySprite(Texture2D texture,List<Object> temporary)
        {
            temporary.Add(texture);
            var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
            temporary.Add(sprite);
            return sprite;
        }
        static void IllustrateSample(RectTransform frame,string id,List<Object> temporary)
        {
            var name="StudioArt/"+id;
            var sprite=temporary.OfType<Sprite>().FirstOrDefault(s=>s&&s.name==name);
            if(!sprite)
            {
                sprite=StudySprite(LoadStudy(id),temporary);
                sprite.name=name;
            }
            StudioFinishing.Illustrate(frame,sprite);
        }
        static void DisplayProof(RectTransform view,ProofSample card,List<Object> temporary)
        {
            var bytes=Convert.FromBase64String(card.Rgba);
            var texture=StudioRuntime.Core.GetType("Aura.Core.Presentation.PixelTexture",true);
            var artwork=(Texture2D)texture.GetMethod("Create",BindingFlags.NonPublic|BindingFlags.Static)
                .Invoke(null,new object[]{card.Width,card.Height,bytes});
            InventoryLayout.Illustrate(view,StudySprite(artwork,temporary));
        }
        static void DrawPixels(RectTransform slot,object source,bool enabled,Func<bool> active,Action<string> paint,List<Object> temporary)
        {
            var surface=Rect("Pixels",slot);
            Anchor(surface,0,0,1,1);
            var contract=source.GetType();
            object Field(string id)=>contract.GetProperty(id).GetValue(source);
            if(Field("Viewport")==null)
            {
                var fit=surface.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=(int)Field("Width")/(float)(int)Field("Height");
            }
            var type=StudioRuntime.Core.GetType("Aura.Core.Presentation.PixelCanvasView",true);
            var element=surface.gameObject.AddComponent(type);
            type.GetMethod("Bind",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(element,
                new object[]{source,enabled&&active!=null,paint,active});
            if(!Application.isPlaying)
                foreach(var image in surface.GetComponentsInChildren<RawImage>())if(image.texture)temporary.Add(image.texture);
        }

        static void RenderFinishing(string filename,Camera camera,Canvas canvas,Dictionary<string,RectTransform> nodes,RectTransform screen)
        {
            void Verify(Texture2D output)
            {
                foreach(string key in new[]{"Proof","ExpandedProof","InkProof","ArtConverted","Paint","CropResult","CropFrame"})
                {
                    if(!nodes.TryGetValue(key,out var node))continue;
                    if(!node.gameObject.activeInHierarchy||node.rect.width<100||node.rect.height<100)
                        throw new InvalidDataException(filename+" collapsed "+key+" "+node.rect);
                    if(key.EndsWith("Proof",StringComparison.Ordinal))
                    {
                        if(!node.GetComponentInChildren<CardDisplay>())throw new InvalidDataException("missing card face "+key);
                    }
                    else if(!node.GetComponentsInChildren<RawImage>().Any(r=>r.texture))
                        throw new InvalidDataException("empty pixel surface "+key);
                }
                foreach(var pair in nodes.Where(p=>p.Key.StartsWith("LibraryProof/",StringComparison.Ordinal)||p.Key is "Spot/Template" or "Mini/Recent" or "Edition/Before" or "IncomingProof"))
                {
                    var face=pair.Value.GetComponentInChildren<CardDisplay>();
                    if(!face)throw new InvalidDataException(filename+" missing "+pair.Key);
                    var size=((RectTransform)face.transform).rect.size*face.transform.localScale.x;
                    if(size.x<68||size.y<100||size.x>pair.Value.rect.width+1||size.y>pair.Value.rect.height+1)
                        throw new InvalidDataException(filename+" "+pair.Key+" "+size+" outside "+pair.Value.rect);
                }
                if(filename=="CardStudioExport")
                {
                    var rows=nodes.Where(p=>p.Key.StartsWith("Unmark/",StringComparison.Ordinal)).ToArray();
                    if(rows.Length!=3||rows.Any(p=>p.Value.rect.height<38||p.Value.rect.width<58))
                        throw new InvalidDataException("Batch export needs three visible actions");
                }
                if(filename=="CardStudioHome"&&nodes["Moonlight"].GetComponent<Image>().sprite?.name!="MoonlitSky")
                    throw new InvalidDataException("Home decoration missing");
                if(filename=="CardStudioGallery"&&nodes.Keys.Count(k=>k.StartsWith("ArtPick/",StringComparison.Ordinal))<10)
                    throw new InvalidDataException("Missing gallery choices");
                if(nodes.TryGetValue("Paint",out var board))
                {
                    var paper=(RectTransform)board.Find("Pixels/Transparency");
                    var swatches=nodes["Swatches"].GetComponentInChildren<MaskableGraphic>();
                    if(!paper||paper.rect.height<Mathf.Min(board.rect.height,board.rect.width)*.75f||
                        !swatches||!(swatches.canvasRenderer.GetMesh()?.vertexCount>=32*4))
                        throw new InvalidDataException(filename+" drawing surface or palette has not finished layout");
                }
                var selected=filename=="CardStudioAliases"?"ArtPick/void_study":"ArtPick/Terrias_terrias_morning_light_bulwark";
                if(nodes.TryGetValue(selected,out var choice))
                {
                    var name=choice.GetComponentInChildren<Text>(true);
                    string expected=filename=="CardStudioAliases"?"无力感\n游戏主体":"晨光壁垒\nTerrias";
                    if(!name||name.text!=expected||!name.gameObject.activeInHierarchy||
                        !(name.canvasRenderer.GetMesh()?.vertexCount>=4*expected.Count(ch=>!char.IsWhiteSpace(ch)))||
                        !choice.Find("Selection/ChoiceCorners").gameObject.activeInHierarchy)
                        throw new InvalidDataException(filename+" selected artwork must identify its title and source");
                }
                Debug.Log("[CoreCommon] Card studio "+filename+" at "+output.width+"x"+output.height);
            }
            Render(camera,canvas,filename,verify:Verify);
            if(filename is not ("CardStudioProperties" or "CardStudioPainting" or "CardStudioCrop" or "CardStudioGallery" or "CardStudioPreview" or "CardStudioHome" or "CardStudioLibraryCompact"
                or "CardStudioImport" or "CardStudioPublish" or "CardStudioVersions" or "CardStudioCompact" or "CardStudioTrace" or "CardStudioChoice" or "CardStudioReplacement" or "CardStudioUpdate"))return;
            foreach(var size in new[]{new Vector2Int(1280,720),new Vector2Int(1600,900),new Vector2Int(2520,1080)})
            {
                var scale=Mathf.Sqrt((size.x/1920f)*(size.y/1080f));
                canvas.scaleFactor=scale;
                screen.sizeDelta=new Vector2(size.x,size.y)/scale-Vector2.one*28;
                Render(camera,canvas,filename+"-"+size.x+"x"+size.y,size.x,size.y,Verify);
            }
        }
    }
}
