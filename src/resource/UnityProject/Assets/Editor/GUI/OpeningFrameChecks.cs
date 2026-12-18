using System;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Match the native player's tight Sprite import. The exported .asset rect may
        // already be trimmed. The source PNG still has its original transparent margins.
        static Sprite OpeningFrame(string metal,List<Object> temporary)
        {
            string key="HostFrame/"+metal;
            foreach(var asset in temporary)if(asset is Sprite existing&&existing&&existing.name==key)return existing;
            var file=Path.Combine(ReferenceAssets,"Resources/icon/cardtemplate/newtemplate",metal+".png");
            if(!File.Exists(file))
            {
                if(Directory.Exists(ReferenceAssets))throw new InvalidDataException("Missing native frame "+metal);
                // Offline project checkouts can still exercise tight import with the same canvas.
                file=Path.Combine(Application.dataPath,"../../AuraTools/Resources/Media/Cards/Frames/solar/frame.png");
            }
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Point};
            temporary.Add(texture);
            if(!texture.LoadImage(File.ReadAllBytes(file)))throw new InvalidDataException(file);
            var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,1,SpriteMeshType.Tight);
            sprite.name=key;
            temporary.Add(sprite);
            return sprite;
        }

        static void VerifyFrame(Image image)
        {
            var mesh=image.canvasRenderer.GetMesh();
            var size=image.rectTransform.rect.size;
            if(!image.enabled||!image.sprite||!mesh||mesh.vertexCount!=4)
                throw new InvalidDataException("Missing rendered card border");
            var uv=mesh.uv;
            // All test images use a single, unpacked 384 canvas. The source crop must
            // include the outermost pixel, regardless of the importer's transparent padding.
            bool Near(Vector2 value,int x,int y)=>(value*384-new Vector2(x,y)).sqrMagnitude<1;
            if(mesh.bounds.size.x<size.x*.95f||mesh.bounds.size.y<size.y*.99f||
                !Near(uv[0],81,30)||!Near(uv[2],296,364))
                throw new InvalidDataException($"Incomplete border {image.sprite.name}: {mesh.bounds.size} in {size}, UV {uv[0]}..{uv[2]}");
        }

        static void CheckOpeningFrames(Camera camera,Canvas canvas,RectTransform screen,
            Dictionary<string,RectTransform> nodes,List<Object> temporary)
        {
            string[] metals={"铜卡","金卡","彩卡","银卡"};
            Debug.Log(Directory.Exists(ReferenceAssets)?"[CardFrames] local host frames":"[CardFrames] tight project substitute");
            const int w=1600,h=900;
            canvas.scaleFactor=w/1920f;
            screen.sizeDelta=new Vector2(w,h)/canvas.scaleFactor-Vector2.one*28;
            var themeFrame=nodes["Pick.4"].Find("Frame").GetComponent<Image>().sprite;
            var themePaper=nodes["Pick.4"].Find("Paper").GetComponent<Image>().sprite;
            for(int i=0;i<metals.Length;i++)
            {
                var card=nodes["Pick."+i].GetComponent<CardDisplay>();
                var native=OpeningFrame(metals[i],temporary);
                if(UnityEngine.Sprites.DataUtility.GetPadding(native).x<1)
                    throw new InvalidDataException("Frame test did not exercise tight packing");
                card.SetFrame(null,null);
                Canvas.ForceUpdateCanvases();
                card.SetFrame(native,null);
            }
            Render(camera,canvas,"CustomStartFrames",w,h);
            for(int i=0;i<=metals.Length;i++)
            {
                var image=nodes["Pick."+i].Find("Frame").GetComponent<Image>();
                VerifyFrame(image);
                Debug.Log($"[CardFrames] {image.sprite.name} mesh={image.canvasRenderer.GetMesh().bounds.size}");
                nodes["Pick."+i].GetComponent<CardDisplay>().SetFrame(themeFrame,themePaper);
            }
            Render(camera,canvas,null,w,h);
            for(int i=0;i<metals.Length;i++)
            {
                var image=nodes["Pick."+i].Find("Frame").GetComponent<Image>();
                if(image.sprite!=themeFrame)throw new InvalidDataException("Stale host frame");
                VerifyFrame(image);
                VerifyFrame(nodes["Pick."+i].Find("Paper").GetComponent<Image>());
            }
            // Check the other two frame slot sizes without mounting a live shop or changing
            // the player's selection. The same CardDisplay creates all three surfaces.
            foreach(var (style,width,height) in new[]{("Card",217,328),("Large",320,484)})
            {
                var surface=new GameObject("FrameSizeProbe",typeof(RectTransform));
                try
                {
                    var rect=(RectTransform)surface.transform;
                    rect.SetParent(canvas.transform,false);
                    rect.sizeDelta=new Vector2(width,height);
                    var label=surface.AddComponent<TMPro.TextMeshProUGUI>();
                    label.font=nodes["Pick.0"].Find("Title").GetComponent<TMPro.TMP_Text>().font;
                    var model=new InventoryCell{Style=style,W=width,H=height,Kind="Text"};
                    InventoryLayout.Bind(rect,model,nodes["Pick.0"].GetComponent<CardDisplay>().PreviewTheme,null);
                    var display=surface.GetComponent<CardDisplay>();
                    display.SetFrame(OpeningFrame("铜卡",temporary),null);
                    Render(camera,canvas,null,w,h);
                    VerifyFrame(rect.Find("Frame").GetComponent<Image>());
                    display.SetFrame(themeFrame,themePaper);
                    Render(camera,canvas,null,w,h);
                    VerifyFrame(rect.Find("Frame").GetComponent<Image>());
                    VerifyFrame(rect.Find("Paper").GetComponent<Image>());
                    Debug.Log($"[CardFrames] {width}x{height} frame and paper passed");
                }
                finally{Object.DestroyImmediate(surface);}
            }
        }
    }
}
