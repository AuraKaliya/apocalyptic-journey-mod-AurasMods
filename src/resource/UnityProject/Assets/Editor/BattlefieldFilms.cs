using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Terrias.Presentation;
using UnityEngine;
using Object=UnityEngine.Object;
using Process=System.Diagnostics.Process;
using StartInfo=System.Diagnostics.ProcessStartInfo;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        internal static object FieldModel(Assembly core,int kind)
        {
            var type=core.GetType(Media+"SceneryBackdrop",true);
            bool fire=kind==0,garden=kind==1;
            var (motif,primary,accent,particles)=kind switch
            {
                0=>("Embers","#EF7946","#FFC676",32),
                1=>("Petals","#73C9AE","#F1ACCD",24),
                2=>("Stars","#9BAEEF","#E5D8FF",28),
                _=>throw new ArgumentOutOfRangeException(nameof(kind))
            };
            var api=type.GetField("style",Instance).FieldType.Assembly;
            Type Contract(string id)=>api.GetType("Aura.Core.Api.Presentation."+id,true);
            var empty=Activator.CreateInstance(api.GetType("Aura.Core.Api.Content.PublishedResourceRef",true));
            object layers;
            if(fire)
            {
                var glow=Activator.CreateInstance(Contract("BattlefieldGlow"),CanopySheet.LightX,CanopySheet.LightY,CanopySheet.GlowAt,CanopySheet.FlareAt,CanopySheet.WhiteAt);
                layers=Activator.CreateInstance(Contract("BattlefieldLayers"),empty,555,CanopySheet.Marks(),glow,false);
            }
            else
            {
                var points=garden?GardenSheet.Lilies():MoonSheet.Stones();
                var detail=Contract("BattlefieldDetail");
                var entries=Array.CreateInstance(detail,points.Length);
                for(int i=0;i<points.Length;i++)
                {
                    var p=points[i];entries.SetValue(Activator.CreateInstance(detail,p.X,p.Y,p.Size),i);
                }
                layers=Contract("BattlefieldLayers").GetMethod("Water").Invoke(null,new object[]{empty,555,entries});
            }
            var style=Activator.CreateInstance(Contract("BattlefieldAtmosphere"),Enum.Parse(Contract("BattlefieldMotif"),motif),primary,accent,particles);
            style=style.GetType().GetMethod("WithLayers").Invoke(style,new[]{layers});
            return style;
        }

        // Real Core geometry, shader, event envelope and camera. Supply a repeatable clock and example field receipts.
        static void FieldFilms(Assembly core,Camera camera,Transform line,Transform root,object mask,Func<string,Texture2D> image,string project)
        {
            var folder=Directory.CreateDirectory(Path.Combine(project,"build/gui/Battlefields/StageD")).FullName;
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"-auraFieldEncoder");
            string ffmpeg=index<0?null:args[index+1];
            Type type=core.GetType(Media+"SceneryBackdrop",true);
            var cue=core.GetType("Aura.Core.Combat.Careers.FieldCue",true);
            var shader=Shader.Find("Sprites/Default");
            var previous=RenderTexture.active;
            camera.transform.position=new Vector3(0,0,-5);
            camera.orthographic=false;camera.fieldOfView=95;
            camera.cullingMask=1<<30;
            float half=5*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);
            line.position=Vector3.down*half*(555f/450-1);
            root.gameObject.layer=30;
            int count=1;
            void Film(int kind,string label,string asset)
            {
                bool fire=kind==0,garden=kind==1;
                var sky=image(asset);var sheet=image(label+"Layers");
                var sprite=Sprite.Create(sky,new Rect(0,0,sky.width,sky.height),Vector2.one*.5f);
                var view=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
                object Call(string name,params object[] values)=>type.GetMethod(name,Instance).Invoke(view,values);
                var style=FieldModel(core,kind);
                int n=fire?240:garden?240:252;
                string Step(int frame)
                {
                    if(fire)
                    {
                        count=Math.Min(9,1+frame/20);
                        if(frame==179)return "Applied";
                        if(frame<179&&frame%20==0)return frame==0?"Enter":"Increase";
                    }
                    else if(garden)
                    {
                        count=Math.Min(5,1+frame/36);
                        if(frame==192)return "Healing, Bonus";
                        if(frame==108)return "Increase, Healing";
                        if(frame<=144&&frame%36==0)return frame==0?"Enter":"Increase";
                    }
                    else
                    {
                        count=1;
                        if(frame==0)return "Enter";
                    }
                    return null;
                }
                var stills=fire?new Dictionary<int,string>{{13,"1"},{74,"4"},{130,"7"},{174,"9"},{191,"Heat"}}:
                    garden?new Dictionary<int,string>{{25,"1"},{70,"2"},{96,"3"},{122,"4"},{174,"5"},{211,"Rebirth"}}:
                    new Dictionary<int,string>{{36,"Still"}};
                void Mount(bool quiet,bool paint)
                {
                    Call("Initialize",root,shader,paint?sprite:null,camera,line.transform,style,paint,quiet,.8f,(Func<bool>)(()=>true),(Func<int>)(()=>count));
                    if(paint)Call("SetLayers",root,shader,sheet,mask);
                    foreach(var renderer in root.GetComponentsInChildren<Renderer>())renderer.gameObject.layer=30;
                    if(paint)
                    {
                        Check(root.childCount==5,label+" batch count");
                        foreach(string key in new[]{"Backdrop","Landing","Wings"})
                            Check(root.Find(key).GetComponent<MeshRenderer>().sharedMaterial.shader.name=="Hidden/Aura/BattlefieldSurface",label+" GPU "+key);
                    }
                }
                int Draw(int frame,bool force)
                {
                    float time=frame/30f;
                    var signal=Step(frame);
                    if(signal!=null)Call("Respond",Enum.Parse(cue,signal),time);
                    Check((bool)Call("DrawAt",force,time),label+" draw");
                    int total=0;
                    foreach(var filter in root.GetComponentsInChildren<MeshFilter>())total+=filter.sharedMesh.vertexCount;
                    return total;
                }
                int peak=0;
                void Capture(int width,int height,string wide)
                {
                    var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
                    var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);
                    Process encoder=null;
                    byte[] frameData=null;
                    try
                    {
                        camera.targetTexture=target;camera.aspect=(float)width/height;
                        if(wide==null&&ffmpeg!=null)
                        {
                            string file=Path.Combine(folder,label+".mp4");
                            var info=new StartInfo(ffmpeg,"-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s "+width+"x"+height+
                                " -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart \""+file+"\"")
                                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=folder};
                            frameData=new byte[width*height*3];
                            encoder=Process.Start(info);
                        }
                        for(int frame=0;frame<(wide==null?n:1);frame++)
                        {
                            if(wide==null&&encoder==null&&!stills.ContainsKey(frame)&&frame%20!=0&&Step(frame)==null)continue;
                            int vertices=Draw(wide==null?frame:fire?172:garden?168:36,frame==0);
                            peak=Math.Max(vertices,peak);
                            if(wide==null&&encoder==null&&!stills.ContainsKey(frame))continue;
                            camera.Render();RenderTexture.active=target;
                            pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);pixels.Apply(false);
                            if(encoder!=null)
                            {
                                var raw=pixels.GetRawTextureData<byte>();
                                raw.CopyTo(frameData);
                                encoder.StandardInput.BaseStream.Write(frameData,0,frameData.Length);
                            }
                            string suffix=wide;
                            if(wide==null&&!stills.TryGetValue(frame,out suffix))continue;
                            foreach(var color in pixels.GetPixels32())
                                if(color.r>250&&color.b>250&&color.g<5)throw new InvalidDataException("Exposed camera clear "+label+suffix);
                            File.WriteAllBytes(Path.Combine(folder,label+"-"+suffix+".png"),pixels.EncodeToPNG());
                        }
                        if(encoder!=null)
                        {
                            encoder.StandardInput.Close();
                            if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Movie export failed "+label);
                        }
                    }
                    finally
                    {
                        if(encoder!=null){encoder.StandardInput.Close();encoder.Dispose();}
                        camera.targetTexture=null;RenderTexture.active=previous;
                        RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(pixels);
                    }
                }
                void CheckMotion(bool quiet=false)
                {
                    // Even a directly injected cue must leave the scene identical at the same instant.
                    const int width=640,height=360;
                    // Compare linear float channels before 8-bit blending/quantization. A stationary
                    // garden can differ by one code value in an 8-bit target even at the same time.
                    Check(SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)&&
                        SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat),"Float target required for exact pixel comparisons");
                    var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                    var pixels=new Texture2D(width,height,TextureFormat.RGBAFloat,false,true);
                    void Sample(float t,byte[] rgba,bool force=true)
                    {
                        Check((bool)Call("DrawAt",force,t),label+" sample");
                        var active=RenderTexture.active;
                        try
                        {
                            camera.Render();RenderTexture.active=target;
                            pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
                            pixels.GetRawTextureData<byte>().CopyTo(rgba);
                        }
                        finally{RenderTexture.active=active;}
                    }
                    try
                    {
                        camera.targetTexture=target;camera.aspect=(float)width/height;
                        var baseline=new byte[width*height*16];
                        var actual=new byte[baseline.Length];
                        Sample(10.3f,baseline);
                        if(quiet)
                        {
                            Sample(10.3f,actual,false);
                            Check(baseline.AsSpan().SequenceEqual(actual),label+" same-time render control changed pixels");
                            Call("Respond",Enum.Parse(cue,"Applied, Healing, Bonus, Charged, Bloom, Crystal"),10.4f);
                            Sample(11.3f,actual,false);
                            Check(baseline.AsSpan().SequenceEqual(actual),label+" reduced mode changed pixels");
                            Sample(12.3f,actual);
                            Check(baseline.AsSpan().SequenceEqual(actual),label+" forced repaint of stationary scene changed pixels");
                            Debug.Log("[BattlePresentation] PASS "+label+" stationary RGBAFloat control, time and forced repaint");
                            return;
                        }
                        foreach(string signal in new[]{"Charged","Bloom","Crystal","Charged, Bloom, Crystal"})
                        {
                            Call("ClearResponse");
                            Call("Respond",Enum.Parse(cue,signal),10f);
                            Sample(10.3f,actual);
                            Check(baseline.AsSpan().SequenceEqual(actual),"Moon reaction changed landscape pixels: "+signal);
                        }
                        Sample(11.3f,actual);
                        Check(!baseline.AsSpan().SequenceEqual(actual),"Ambient moon motion was frozen");
                        Debug.Log("[BattlePresentation] PASS Moon ambient motion, identical pixels for 3 reactions and combined");
                    }
                    finally
                    {
                        camera.targetTexture=null;RenderTexture.active=previous;
                        RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(pixels);
                    }
                }
                void Reflection()
                {
                    var actor=new GameObject("Wuna fixture"){layer=30};
                    var body=actor.AddComponent<SpriteRenderer>();
                    var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    Sprite frame=null;
                    try
                    {
                        string file=Path.Combine(project,"src/resource/Terrias/ModResource/AnimationLib/WuNa/Idle/frame_0022.png");
                        Check(texture.LoadImage(File.ReadAllBytes(file)),"reflection source");
                        float unit=half/450;
                        frame=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.0586f),1/(unit*.8f));
                        actor.transform.position=line.position-Vector3.right*(215*unit);
                        body.sprite=frame;body.sortingOrder=330;
                        var list=new List<SpriteRenderer>{body,body};
                        bool idle=true;
                        Predicate<SpriteRenderer> visible=s=>s==body&&idle;
                        Call("BindReflections",list,visible);Call("BindReflections",list,visible);
                        Call("ClearResponse");
                        Capture(1600,900,"Reflection");
                        var copy=root.Find("Water reflection").GetComponent<SpriteRenderer>();
                        Check(root.childCount==6&&copy.enabled&&copy.sprite==frame&&copy.sharedMaterial.GetVector("_Mood").z==2,label+" single mirror pass");
                        camera.aspect=4f/3;
                        Draw(180,true);
                        var water=copy.sharedMaterial.GetVector("_Mirror").x;
                        Check(Mathf.Abs(water-(line.position.y-unit*(garden?43:13)))<.0001f,label+" 4:3 waterline");
                        idle=false;Draw(182,true);
                        Check(!copy.enabled&&copy.sprite==null,label+" non-idle actor reflected");
                        idle=true;body.forceRenderingOff=true;
                        Draw(184,true);
                        Check(!copy.enabled&&copy.sprite==null,label+" hidden actor reflected");
                        body.forceRenderingOff=false;body.flipX=true;
                        Draw(185,true);
                        Check(copy.enabled&&copy.transform.localScale.x<0,label+" facing");
                        Call("SetEffects",true,.8f);
                        Check((bool)Call("DrawAt",false,7f)&&copy.sharedMaterial.GetVector("_Phase").y==0&&
                            copy.enabled&&copy.sprite==frame,label+" live reduction did not quiet the mirror");
                        Call("SetEffects",false,.8f);
                        Check((bool)Call("DrawAt",false,7.1f)&&copy.sharedMaterial.GetVector("_Phase").y>0,label+" mirror motion did not resume");
                        list.Clear();Call("BindReflections",list,visible);
                        Check(!copy.enabled&&copy.sprite==null&&body.enabled&&body.sprite==frame,label+" mirror revoked without modifying actor");
                    }
                    finally{Object.DestroyImmediate(actor);if(frame!=null)Object.DestroyImmediate(frame);Object.DestroyImmediate(texture);}
                }
                try
                {
                    Mount(false,true);
                    Capture(1600,900,null);
                    camera.transform.position+=Vector3.right*.65f;
                    Capture(1280,960,"Tall");Capture(1680,1050,"Standard");Capture(2100,900,"Wide");
                    camera.transform.position-=Vector3.right*.65f;
                    if(fire||garden)
                    {
                        Call("Respond",Enum.Parse(cue,fire?"Applied":"Healing"),10f);
                        Check((bool)Call("DrawAt",true,10.1f)&&(float)type.GetField("pulse",Instance).GetValue(view)>0,label+" expected settlement");
                    }
                    else CheckMotion();
                    Call("ClearResponse");
                    Call("Respond",Enum.Parse(cue,"Increase"),10.2f);
                    Check((bool)Call("DrawAt",true,10.3f)&&(float)type.GetField("pulse",Instance).GetValue(view)==0,label+" false settlement on increase");
                    if(!fire)Reflection();
                    Call("ClearResponse");
                    var airMesh=root.Find("Atmosphere").GetComponent<MeshFilter>().sharedMesh;
                    var landMesh=root.Find("Landing").GetComponent<MeshFilter>().sharedMesh;
                    var glowMesh=root.Find("Ground light").GetComponent<MeshFilter>().sharedMesh;
                    Call("Respond",Enum.Parse(cue,"Applied, Healing, Bonus"),11.8f);
                    Call("PreviewStrength",0f);
                    Check((bool)Call("DrawAt",false,12f)&&airMesh.vertexCount==0&&glowMesh.vertexCount==0&&landMesh.vertexCount>0,
                        label+" stale light or missing background at zero strength");
                    Call("PreviewStrength",.8f);
                    Check((bool)Call("DrawAt",false,12.1f)&&airMesh.vertexCount>0&&glowMesh.vertexCount>0&&
                        (float)type.GetField("pulse",Instance).GetValue(view)==0,label+" light did not resume cleanly after zero strength");
                    Call("SetEffects",true,.8f);
                    CheckMotion(true);
                    Call("SetEffects",false,.8f);
                    Check(root.Find("Landing").GetComponent<MeshFilter>().sharedMesh==landMesh,label+" preference rebuilt the scene");
                    count=fire?9:garden?5:1;
                    MeasureField(view,camera,root,sprite,label,!fire,false);
                    Call("ReleaseResources");
                    Check(root.childCount==0,label+" failed to release all scene meshes");
                    Mount(true,true);
                    int still=Draw(0,true);
                    var air=root.Find("Atmosphere").GetComponent<MeshFilter>().sharedMesh;
                    var start=air.vertices;
                    Call("Respond",Enum.Parse(cue,"Applied, Healing, Bonus, Charged, Bloom, Crystal"),2f);
                    Check((bool)Call("DrawAt",false,2.3f)&&air.vertexCount==start.Length&&
                        (float)type.GetField("pulse",Instance).GetValue(view)==0&&still>0,label+" quiet mode");
                    CheckMotion(true);
                    count=fire?9:garden?5:1;
                    MeasureField(view,camera,root,sprite,label,!fire,true);
                    Call("ReleaseResources");
                    Mount(false,false);
                    Check(root.childCount==2&&Draw(0,true)>0,label+" ambient only");
                    if(!fire&&!garden)CheckMotion();
                    Debug.Log("[BattlePresentation] PASS "+label+" GPU, landing, 4 formats, reduced, ambient, peak vertices="+peak+
                        (ffmpeg==null?"":" frames="+n));
                }
                finally{Call("ReleaseResources");Object.DestroyImmediate(sprite);}
            }
            Film(0,"Canopy","scorching_canopy");
            Film(1,"Garden","samsara_garden");
            Film(2,"Moon","moon_domain");
        }
    }
}
