using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    // Load the exact DLLs just built, without copying plugins into Assets or starting the game.
    public static class MediaResourceChecks
    {
        const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
        const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
        const string Media="Aura.Core.Presentation.Media.";

        static void CheckSealRows(Assembly core)
        {
            var type=core.GetType(Media+"SealIconLayout",true);
            var layout=Activator.CreateInstance(type,true);
            var fit=type.GetMethod("FitRow",Instance);
            var canvas=new GameObject("Compact seal rows",typeof(RectTransform),typeof(Canvas));
            var owned=new System.Collections.Generic.List<Object>{canvas};
            var previous=RenderTexture.active;
            RenderTexture buffer=null;
            try
            {
                canvas.layer=30;
                canvas.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
                ((RectTransform)canvas.transform).sizeDelta=new Vector2(656,240);
                var font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",20);owned.Add(font);
                Texture2D Load(string path)
                {
                    var image=new Texture2D(2,2,TextureFormat.RGBA32,false);owned.Add(image);
                    Require(image.LoadImage(File.ReadAllBytes(path)),"seal source "+path);
                    return image;
                }
                var face=Load(Path.Combine(Preview.HostReference.Assets,"GameResources/Icon/Card/法杖敲头.png"));
                var seal=Load(Path.Combine(Application.dataPath,"../../Terrias/ModResource/Images/Buff/ThousandSelves/aspects.png"));
                RectTransform Box(Transform parent,string name,float w,float h,float x,float y)
                {
                    var obj=new GameObject(name,typeof(RectTransform)){layer=30};
                    var rect=(RectTransform)obj.transform;rect.SetParent(parent,false);
                    rect.sizeDelta=new Vector2(w,h);rect.anchoredPosition=new Vector2(x,y);
                    return rect;
                }
                // Match the two native row widths and all three socket sizes. The middle
                // row is a pooled entry returned to its unenchanted state after two binds.
                for(int col=0;col<2;col++)for(int i=0;i<3;i++)
                {
                    float w=col==0?270:338,edge=col==1&&i==2?130:128;
                    var row=Box(canvas.transform,"Item",w,66,col==0?-178:144,74-74*i);
                    row.gameObject.AddComponent<UnityEngine.UI.Image>().color=new Color32(12,9,44,255);
                    var title=Box(row,"Name",w-90,58,-29,0).gameObject.AddComponent<UnityEngine.UI.Text>();
                    title.font=font;title.fontSize=22;title.alignment=TextAnchor.MiddleLeft;
                    title.color=new Color32(234,216,155,255);title.text="法杖敲头";
                    var mask=Box(row,"Mask",col==0?61.9f:61,60,0,0);
                    mask.pivot=new Vector2(1,.5f);mask.anchorMin=mask.anchorMax=mask.pivot;
                    mask.anchoredPosition=col==0?new Vector2(-4,0):new Vector2(-4.5f,1);
                    mask.gameObject.AddComponent<UnityEngine.UI.RawImage>().texture=face;
                    var icon=Box(row,"Ench",edge,edge,w/2-5,col==0?-22:-21);
                    icon.gameObject.AddComponent<UnityEngine.UI.RawImage>().texture=seal;
                    var original=icon.anchoredPosition;
                    void Bind(float fill)=>fit.Invoke(layout,new object[]{icon,mask,fill});
                    Bind(.55f);Bind(.55f);
                    var ink=RectTransformUtility.CalculateRelativeRectTransformBounds(mask,icon);
                    Require(Mathf.Abs(ink.size.x-33)<.01f&&Mathf.Abs(ink.size.y-33)<.01f&&
                        (ink.max.x<=mask.rect.xMax+.01f&&ink.min.x>=mask.rect.xMin-.01f)&&
                        (ink.max.y<=mask.rect.yMax+.01f&&ink.min.y>=mask.rect.yMin-.01f),"Compact seal outside card art");
                    if(i==1)
                    {
                        Bind(1);Require(icon.localScale==Vector3.one&&icon.anchoredPosition==original,"Pooled row retained a seal transform");
                        icon.gameObject.SetActive(false);
                    }
                }
                if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    var lens=new GameObject("Seal camera",typeof(Camera));owned.Add(lens);
                    var cam=lens.GetComponent<Camera>();cam.orthographic=true;cam.orthographicSize=120;
                    cam.cullingMask=1<<30;cam.transform.position=new Vector3(0,0,-10);
                    cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color32(83,68,62,255);
                    buffer=RenderTexture.GetTemporary(656,240,24);
                    cam.targetTexture=buffer;Canvas.ForceUpdateCanvases();cam.Render();cam.targetTexture=null;
                    RenderTexture.active=buffer;
                    var pixels=new Texture2D(656,240,TextureFormat.RGB24,false);owned.Add(pixels);
                    pixels.ReadPixels(new Rect(0,0,656,240),0,0);pixels.Apply();
                    var output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SealRows"));
                    Directory.CreateDirectory(output);File.WriteAllBytes(Path.Combine(output,"rows.png"),pixels.EncodeToPNG());
                }
                type.GetMethod("Restore",Instance).Invoke(layout,null);
                Require(!(bool)type.GetProperty("HasChanges",Instance).GetValue(layout),"Seal placements survived shutdown");
                Debug.Log("[CoreMedia] PASS compact seal placement, rebinding and restoration");
            }
            finally
            {
                RenderTexture.active=previous;
                if(buffer!=null)RenderTexture.ReleaseTemporary(buffer);
                foreach(var item in owned)Object.DestroyImmediate(item);
            }
        }

        static void CheckSamplerPixels(Texture2D tile,Texture2D clamp)
        {
            Require(tile.graphicsFormat==clamp.graphicsFormat&&tile.mipmapCount==clamp.mipmapCount&&
                tile.isReadable==clamp.isReadable,"matching sampler formats");
            void VerifyPixels(Texture2D texture)=>Require(texture.GetPixel(0,0).r>.95f&&texture.GetPixel(3,3).b>.95f,"sampler pixels");
            if(tile.isReadable)
            {
                VerifyPixels(tile);VerifyPixels(clamp);
                Debug.Log("[CoreMedia] PASS readable sampler pixels");
                return;
            }
            var previous=RenderTexture.active;
            var buffer=RenderTexture.GetTemporary(4,4,0);
            var result=new Texture2D(4,4,TextureFormat.RGBA32,false);
            try
            {
                foreach(var image in new[]{tile,clamp})
                {
                    Graphics.Blit(image,buffer);RenderTexture.active=buffer;
                    result.ReadPixels(new Rect(0,0,4,4),0,0);result.Apply();
                    VerifyPixels(result);
                }
                Debug.Log("[CoreMedia] PASS GPU-only sampler pixels");
            }
            finally
            {
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(buffer);Object.DestroyImmediate(result);
            }
        }

        enum Costume { Crown, Clock, Butterflies, Ripples }

        static void CheckBuffSurface(Assembly core,Sprite original,Costume costume)
        {
            bool clock=costume==Costume.Clock, butterflies=costume==Costume.Butterflies, ripples=costume==Costume.Ripples;
            bool shortTransition=butterflies||ripples;
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,
                ripples?"../../Terrias/Resources/Characters/Columbina/Skins/MoonTide/Ripples/Idle.bytes":
                butterflies?"../../Terrias/Resources/Characters/Olimya/Skins/Invitation/Butterflies/Idle.bytes":
                clock?"../../Terrias/Resources/Characters/Loneer/Skins/Starlake/Clock.bytes":
                "../../Terrias/Resources/Characters/Wuna/Skins/WhiteSun/Crown/Idle.bytes"));
            var frames=core.GetType(Media+"RoleFrameTransition",true);
            var surface=core.GetType(Media+"RoleFrameSurface",true);
            string Hash(byte[] bytes)
            {
                using var sha=SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            }
            var digest=Hash(File.ReadAllBytes(path));
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var data=frames.GetMethod("Load",Static).Invoke(null,new object[]{
                path,digest,clock?76:72,default(System.Threading.CancellationToken)});
            timer.Stop();
            double decodeMs=timer.Elapsed.TotalMilliseconds;
            var before=Hash(original.texture.GetRawTextureData());
            Sprite crowned;
            Texture2D texture;
            using(var instance=(IDisposable)Activator.CreateInstance(surface,Instance,null,new[]{data,original},null))
            {
                var draw=surface.GetMethod("Draw",Instance);
                Sprite Show(int index,int step)=>(Sprite)draw.Invoke(instance,new object[]{index,step});
                int source=clock||shortTransition?0:47,sample=shortTransition?20:clock?36:32;
                crowned=Show(source,sample);texture=crowned.texture;
                var hash=Hash(texture.GetRawTextureData());
                Require(crowned!=original&&texture!=original.texture&&crowned.rect==original.rect&&
                    crowned.pixelsPerUnit==original.pixelsPerUnit&&crowned.pivot==original.pivot&&texture.isReadable&&
                    hash==(ripples?"73453c2afcbccde9f60e67a33670b21d3dd05c4f5e13e83dd77bcb79190ff48b":
                        butterflies?"e8f15a55e93cb8f310153c3c21c4490705a6a0916006b21b4e3c363a4dd3671f":
                        clock?"4a8271fe4e688462666746135ff0deba66111ddef47b8e716851fff3f42713d8":
                        "e60d92194a14cef66e60d7869f9c15cdd7f440aaad80f42a6f8f2001ddc35985"),"buff pose upload");
                Require(Show(shortTransition?71:clock?75:48,shortTransition?20:clock?41:16)==crowned&&crowned.texture==texture&&Hash(texture.GetRawTextureData())!=hash&&
                    Show(source,sample)==crowned&&Hash(texture.GetRawTextureData())==hash,"seek and reuse sprite");
                if(clock)
                {
                    Require(Show(0,58)==crowned&&Hash(texture.GetRawTextureData())==
                        "4a60e7f38b6cd7da3bfb3f8d7abe98d7b017f3fe5d6a16c4217a111b5f90d15c","clock opening");
                    Require(Show(75,41)==crowned&&Hash(texture.GetRawTextureData())==
                        "4e7bf343860805f53c0a75d98114bcbd20eb6c04adee6960a919557654a784ac","clock refill during hit");
                }
                if(butterflies)
                {
                    Require(Show(0,10)==crowned&&Hash(texture.GetRawTextureData())==
                        "9daf087f8a61339399bc6ce394335e0acb69fb9dea1ae634a01956092c1489a5","butterflies entering");
                    Require(Show(71,20)==crowned&&Hash(texture.GetRawTextureData())==
                        "1e75fe745f50801a51a488f018bc630e595e282ae584d32eda8eeb032f841caf","butterfly idle end");
                }
                if(ripples)
                {
                    Require(Show(0,10)==crowned&&Hash(texture.GetRawTextureData())==
                        "f7dc58a88f7b928a9930bc4a1f40394a7959c98e102c5882006eb2ead1b95876","ripples entering");
                    Require(Show(71,20)==crowned&&Hash(texture.GetRawTextureData())==
                        "585ea9e662be79a37fdaeb0e2d5619aee581aa2f6116d5d732fc8e262dd065c8","ripple idle end");
                }
                if(clock||shortTransition)
                {
                    var upload=(Func<int,int,Sprite>)draw.CreateDelegate(typeof(Func<int,int,Sprite>),instance);
                    const int samples=66*4;
                    int poses=clock?76:72,steps=clock?66:20;
                    string skin=clock?"Starlake":ripples?"MoonTide":"Invitation";
                    timer.Restart();
                    for(int i=0;i<samples;i++)
                        Require(upload(i%poses,i%steps+1)==crowned,"retain the appearance surface");
                    timer.Stop();
                    Debug.Log($"[CoreMedia] {skin} decode {decodeMs:F1} ms, {samples} sprite uploads averaged {timer.Elapsed.TotalMilliseconds/samples:F3} ms");
                }
            }
            Require(crowned==null&&texture==null&&Hash(original.texture.GetRawTextureData())==before,
                "release only the private transition surface");
            Debug.Log(ripples?"[CoreMedia] PASS MoonTide ripples, seek, texture reuse and release":
                butterflies?"[CoreMedia] PASS Invitation butterflies, seek, texture reuse and release":
                clock?"[CoreMedia] PASS Starlake clock, hit, refill and release":
                "[CoreMedia] PASS battle buff transition, seek, texture reuse and release");
        }

        static void CheckMoonTidePoses(Type fileType)
        {
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../Terrias/Resources/Characters/Columbina/Skins/MoonTide"));
            var decode=fileType.GetMethod("Decode",Static);
            var picture=fileType.GetMethod("Picture",Instance);
            foreach(string pose in new[]{"Attack","Skill","Defend","Hit"})
            {
                Color32[] normal=null;
                foreach(bool lit in new[]{false,true})
                {
                    string name=(lit?"Ripples/":"")+pose+".png";
                    var bytes=File.ReadAllBytes(Path.Combine(root,name));
                    Sprite sprite;
                    using(var image=(IDisposable)decode.Invoke(null,new object[]{bytes,true}))
                    {
                        sprite=(Sprite)picture.Invoke(image,new object[]{100f,null});
                        Require(sprite.rect.size==new Vector2(384,384)&&sprite.pivot==new Vector2(192,192),
                            "MoonTide pose alignment "+name);
                        var pixels=sprite.texture.GetPixels32();
                        // Unity reads from the bottom, while the export measures rows from the top.
                        int lowest=Array.FindIndex(pixels,p=>p.a>25);
                        Require(lowest>=0&&383-lowest/384==(lit?312:308),"MoonTide reflection edge "+name);
                        if(!lit)normal=pixels;
                        else for(int i=0;i<pixels.Length;i++)
                            if(pixels[i].a<normal[i].a)throw new InvalidOperationException("MoonTide silhouette "+name);
                    }
                    Require(sprite==null,"MoonTide pose release "+name);
                }
            }
            Debug.Log("[CoreMedia] PASS MoonTide 8 poses, pivot, silhouette, reflection edge and release");
        }

        static void CheckBattleEntry(Type poolType,Type fileType,IDisposable pool)
        {
            var bytes=File.ReadAllBytes(Path.Combine(Application.dataPath,
                "../../Terrias/Resources/Characters/Wuna/Skins/WhiteSun/Idle/001.png"));
            string digest;
            using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,"../Temp",digest+".png"));
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))stream.Write(bytes,0,bytes.Length);
            try
            {
                var entry=poolType.GetMethod("RoleFrame",Instance);
                var request=poolType.GetMethod("Request",Instance);
                var picture=fileType.GetMethod("Picture",Instance);
                IDisposable Track()=>(IDisposable)request.Invoke(pool,new object[]{path,false,true,false});
                IDisposable First()=>(IDisposable)entry.Invoke(pool,new object[]{path,digest});
                Sprite Frame(IDisposable lease)=>(Sprite)picture.Invoke(Value<object>(lease),new object[]{100f,null});
                using var first=First();
                var idle=Value<Sprite>(first);
                Require(idle.texture.isReadable,"first frame readable for InitBound");
                CheckBuffSurface(poolType.Assembly,idle,Costume.Crown);
                CheckBuffSurface(poolType.Assembly,idle,Costume.Clock);
                CheckBuffSurface(poolType.Assembly,idle,Costume.Butterflies);
                CheckBuffSurface(poolType.Assembly,idle,Costume.Ripples);
                CheckMoonTidePoses(fileType);
                using var track=Track();
                var shared=Frame(track);
                first.Dispose();
                Require(shared!=null&&shared==idle,"opening and movement must share the same sprite");
                track.Dispose();
                Require(shared==null,"last battle lease releases the sprite");
                // The map may still be loading this frame when combat starts.
                using var map=Track();
                using var joined=First();
                var borrowed=Value<Sprite>(joined);
                Require(borrowed.texture.isReadable&&Frame(map)==borrowed,"combat joins an outstanding idle request");
                map.Dispose();
                Require(borrowed!=null,"map exit keeps the battle frame");
                using var chest=Track();
                joined.Dispose();
                Require(borrowed!=null&&Frame(chest)==borrowed,"the visible chest retains the selected skin after battle");
                chest.Dispose();
                Require(borrowed==null,"closing the chest releases the shared idle");
                Debug.Log("[CoreMedia] PASS battle entry, pending map join, idle handoff, chest and release");
            }
            finally {File.Delete(path);}
        }

        // The runtime uses a URP story card. The editor project has no URP package,
        // so exercise the same main/legacy texture slots on an unlit test surface.
        static void CheckChapterSurface(Assembly core)
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            var type=core.GetType("Aura.Core.Adventure.Modes.ChapterSurface",true);
            var face=Activator.CreateInstance(type,true);
            var seal=Activator.CreateInstance(type,true);
            var apply=type.GetMethod("SetSurface",Instance);
            void Restore(object target)=>type.GetMethod("Retire",Instance).Invoke(target,null);
            var scene=new GameObject("Chapter surface test");
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/Editor/ChapterSurfaceCheck.shader");
            var original=new Material(shader);
            var owned=new System.Collections.Generic.List<Object>{scene,original};
            var previous=RenderTexture.active;
            var buffer=RenderTexture.GetTemporary(900,360,24);
            Texture2D Load(string name)
            {
                var source=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
                owned.Add(source);
                Require(source.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath,"../../Terrias/ModResource",name+".png"))),"chapter "+name);
                return source;
            }
            Renderer Quad(Transform parent,string name,int x,int w,int h)
            {
                var obj=GameObject.CreatePrimitive(PrimitiveType.Quad);
                obj.name=name;obj.layer=30;obj.transform.SetParent(parent,false);
                obj.transform.localPosition=new Vector3(x,0,0);
                obj.transform.localScale=new Vector3(w,h,1);
                var r=obj.GetComponent<Renderer>();r.sharedMaterial=original;
                return r;
            }
            try
            {
                var card=Quad(scene.transform,"background",-336,195,347);
                var glyph=Quad(scene.transform,"icon",-336,96,96);
                var symbol=Quad(scene.transform,"seal",-112,64,64);
                var scroll=Load("Images/MapNode/SolarMemory");
                var dial=Load("Images/Relic/Terrias/solar_phase_dial");
                apply.Invoke(face,new object[]{card,scroll,false});
                apply.Invoke(seal,new object[]{symbol,dial,true});
                Require(card.sharedMaterial.GetTexture("_BaseMap")==scroll&&card.sharedMaterial.GetTexture("_MainTex")==scroll&&
                    !glyph.gameObject.activeSelf&&symbol.sharedMaterial.mainTexture==dial&&symbol.transform.localScale.x==128&&
                    original.mainTexture!=scroll,"chapter image and icon ownership");
                int x=112;
                foreach(var actor in new[]{"SecondSunWeel_e","WuNa_e"})
                {
                    var frame=Load("AnimationLib/"+actor+"/Map/Map_00");
                    Require(frame.width==320&&frame.height==476,"map frame bounds");
                    var material=new Material(shader){mainTexture=frame};owned.Add(material);
                    var icon=Quad(scene.transform,actor,x,384,384);
                    icon.sharedMaterial=material;
                    var fit=core.GetType(Media+"MapArtworkBounds",true).GetMethod("FightFrame",Static);
                    icon.transform.localScale=(Vector3)fit.Invoke(null,new object[]{frame.width,frame.height,icon.transform.localScale.z});
                    Require(icon.transform.localScale==new Vector3(160,238,1),"native prefab frame aspect");
                    x+=224;
                }
                var cameraObject=new GameObject("Map samples");owned.Add(cameraObject);
                var lens=cameraObject.AddComponent<Camera>();lens.orthographic=true;lens.orthographicSize=180;
                lens.cullingMask=1<<30;lens.transform.position=new Vector3(0,0,-10);
                lens.clearFlags=CameraClearFlags.SolidColor;lens.backgroundColor=new Color(.09f,.07f,.14f,1);
                lens.targetTexture=buffer;lens.Render();lens.targetTexture=null;
                RenderTexture.active=buffer;
                var pixels=new Texture2D(900,360,TextureFormat.RGB24,false);owned.Add(pixels);
                pixels.ReadPixels(new Rect(0,0,900,360),0,0);pixels.Apply();
                var output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SolarChapters"));
                Directory.CreateDirectory(output);File.WriteAllBytes(Path.Combine(output,"surfaces.png"),pixels.EncodeToPNG());
                for(int i=0;i<4;i++)
                {
                    int visible=0;
                    for(int col=0;col<210;col+=3)for(int row=0;row<360;row+=3)
                        if(pixels.GetPixel(8+i*224+col,row)!=pixels.GetPixel(0,0))visible++;
                    Require(visible>150,"empty chapter image "+i);
                }
                Restore(face);Restore(seal);
                Require(card.sharedMaterial==original&&glyph.gameObject.activeSelf&&symbol.sharedMaterial==original&&
                    symbol.transform.localScale.x==64,"chapter image restoration");
                Debug.Log("[CoreMedia] PASS chapter face, seal, two boss frames and restoration");
            }
            finally
            {
                Restore(face);Restore(seal);RenderTexture.active=previous;RenderTexture.ReleaseTemporary(buffer);
                foreach(var item in owned)Object.DestroyImmediate(item);
            }
        }

        public static void Verify()
        {
            string[] args=Environment.GetCommandLineArgs();
            int option=Array.IndexOf(args,"-auraConfiguration");
            string configuration=option>=0?args[option+1]:"Release";
            if(configuration!="Release"&&configuration!="Debug")throw new ArgumentException(nameof(configuration));
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/bin/Aura.Core",configuration,"netstandard2.1"));
            Assembly Load(string name)=>Assembly.Load(File.ReadAllBytes(Path.Combine(folder,name+".dll")));
            Load("Aura.Foundation");
            Load("Aura.Core.Api");
            var core=Load("Aura.Core");
            CheckSealRows(core);
            CheckChapterSurface(core);
            BattlePresentationChecks.Verify(core);
            var poolType=core.GetType(Media+"MediaResourcePool",true);
            var fileType=core.GetType(Media+"MediaFile",true);
            var texture=poolType.GetMethod("Texture",Instance,null,new[]{typeof(string),typeof(Func<byte[]>),typeof(TextureWrapMode),typeof(bool)},null);
            var sprite=poolType.GetMethod("Sprite",Instance,null,new[]{typeof(string),typeof(Func<byte[]>),typeof(float)},null);
            int opened=0,reusedCount=0;
            Action<bool,long> count=(hit,start)=>{if(hit)reusedCount++;else opened++;};
            var pool=(IDisposable)Activator.CreateInstance(poolType,Instance,null,new object[]{null,(Action<Exception>)Debug.LogException,count},null);
            var fixture=new Texture2D(4,4,TextureFormat.RGBA32,false);
            Sprite borrowed=null;
            AudioClip sound=null;
            try
            {
                for(int i=0;i<4;i++)for(int j=0;j<4;j++)fixture.SetPixel(i,j,i<2?Color.red:Color.blue);
                fixture.Apply();
                var bytes=fixture.EncodeToPNG();
                string digest;
                using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                int reads=0;
                Func<byte[]> read=()=>{reads++;return bytes;};
                IDisposable Image(TextureWrapMode wrap,bool cpu=false)=>(IDisposable)texture.Invoke(pool,new object[]{digest,read,wrap,cpu});
                IDisposable Icon(float ppu)=>(IDisposable)sprite.Invoke(pool,new object[]{digest,read,ppu});
                var first=Image(TextureWrapMode.Repeat);
                var other=Image(TextureWrapMode.Repeat);
                var clamp=Image(TextureWrapMode.Clamp);
                var icon=Icon(100);
                var scaled=Icon(64);
                var named=poolType.GetMethod("NamedFrame",Instance);
                var idle=(IDisposable)named.Invoke(pool,new object[]{digest,bytes,"Idle"});
                var movement=(IDisposable)named.Invoke(pool,new object[]{digest,bytes,"Walk"});
                var idleSprite=Value<Sprite>(idle);
                var walkSprite=Value<Sprite>(movement);
                var tile=Value<Texture2D>(first);
                var picture=Value<Sprite>(icon);
                var pixel=Value<Texture2D>(clamp);
                var thumbnail=Value<Sprite>(scaled);
                Require(reads==1&&tile==Value<Texture2D>(other)&&pixel!=tile,"source sharing");
                Require(tile.wrapMode==TextureWrapMode.Repeat&&pixel.wrapMode==TextureWrapMode.Clamp,"sampler isolation");
                CheckSamplerPixels(tile,pixel);
                Require(picture.texture==pixel&&thumbnail.texture==pixel&&picture!=thumbnail&&thumbnail.pixelsPerUnit==64,"sprite geometry");
                Require(idleSprite!=walkSprite&&idleSprite.name=="Idle"&&walkSprite.name=="Walk"&&
                    idleSprite.texture==pixel&&walkSprite.texture==pixel,"independent replay frame names");
                Require(opened==1&&reusedCount==6,"acquisition counters");
                idle.Dispose();movement.Dispose();
                first.Dispose();first.Dispose();other.Dispose();clamp.Dispose();icon.Dispose();
                Require(pixel!=null&&thumbnail!=null&&thumbnail.texture==pixel,"premature release");
                scaled.Dispose();
                Require(pixel==null&&tile==null&&picture==null&&thumbnail==null&&idleSprite==null&&walkSprite==null,"last release");
                var probe=fileType.GetMethod("ProbeFrame",Static);
                Require((bool)probe.Invoke(null,new object[]{bytes}),"capture frame probe");

                CheckBattleEntry(poolType,fileType,pool);
                var cpu=Image(TextureWrapMode.Clamp,true);
                var reused=Icon(100);
                var pixels=Value<Texture2D>(cpu);
                Require(reads==2&&pixels.isReadable&&Value<Sprite>(reused).texture==pixels&&pixels.GetPixel(0,0).r>.9f,"CPU access");
                borrowed=Sprite.Create(fixture,new Rect(0,0,4,4),Vector2.one*.5f);
                sound=AudioClip.Create("fixture",32,1,22050,false);
                foreach(Object host in new Object[]{borrowed,sound})
                {
                    var borrow=fileType.GetMethod("Borrow",Static,null,new[]{host.GetType()},null);
                    var file=(IDisposable)borrow.Invoke(null,new object[]{host});
                    file.Dispose();file.Dispose();
                    Require(host!=null&&fixture!=null,"borrowed asset destroyed");
                }
                pool.Dispose();
                Require(pixels==null,"runtime shutdown");
                cpu.Dispose();reused.Dispose();
            }
            finally
            {
                pool.Dispose();
                if(sound!=null)Object.DestroyImmediate(sound);
                if(borrowed!=null)Object.DestroyImmediate(borrowed);
                Object.DestroyImmediate(fixture);
            }
            Debug.Log($"[CoreMedia] PASS {configuration} {core.ManifestModule.ModuleVersionId} sharing, sampling, sprites, named replay frames, capture frame, CPU access, borrowing, release and shutdown");
        }

        static T Value<T>(object lease)=>(T)lease.GetType().GetProperty("Value",Instance).GetValue(lease);
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Core media failed: "+message);
        }
    }
}
