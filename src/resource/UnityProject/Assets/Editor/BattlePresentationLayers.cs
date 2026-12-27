using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Terrias.Presentation;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        static void Canopy(Assembly core,Camera camera)
        {
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
            var scene=new GameObject("Forest");
            Transform Child(string id,Transform parent)
            {
                var go=new GameObject(id);go.transform.SetParent(parent,false);return go.transform;
            }
            var com=Child("com",scene.transform);
            var landing=Child("groundPos",com);landing.position=new Vector3(0,-1.27f,0);
            var far=Child("远景",com).gameObject.AddComponent<SpriteRenderer>();
            var mid=Child("中景",com).gameObject.AddComponent<SpriteRenderer>();
            var near=Child("前景",com).gameObject.AddComponent<SpriteRenderer>();
            var actor=Child("Player",com).gameObject.AddComponent<SpriteRenderer>();
            var mirror=Child("Reflection",actor.transform).gameObject.AddComponent<SpriteRenderer>();
            near.forceRenderingOff=true;
            var art=Child("Canopy",scene.transform);
            const BindingFlags lookup=BindingFlags.NonPublic|BindingFlags.Static;
            var adapter=core.GetType(Media+"BattlefieldDecorations",true);
            string Layer(Renderer r)=>r==far?"background":r==mid?"middleground":r==near?"foreground":"role";
            object Inspect()=>adapter.GetMethod("Inspect",lookup).Invoke(null,new object[]{scene,(Func<Renderer,string>)Layer});
            var type=core.GetType(Media+"SceneryBackdrop",true);
            var view=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
            object Call(string name,params object[] args)=>type.GetMethod(name,Instance).Invoke(view,args);
            var cleanup=new List<Object>();
            Texture2D Image(string file)
            {
                var tex=new Texture2D(2,2,TextureFormat.RGBA32,false);
                cleanup.Add(tex);
                Check(tex.LoadImage(File.ReadAllBytes(Path.Combine(root,"src/resource/Terrias/Resources/Media/Scenery",file+".png"))),"layer image");
                tex.wrapMode=TextureWrapMode.Clamp;tex.filterMode=FilterMode.Bilinear;
                return tex;
            }
            var prior=RenderTexture.active;
            try
            {
                Check(Inspect()!=null,"Forest group recognition");
                scene.name="Unknown";Check(Inspect()==null,"unrecognized scene suppressed");
                scene.name="Castle";landing.SetParent(scene.transform,true);Check(Inspect()!=null,"sibling groundPos");
                scene.name="PuppetTheater";far.name="background";mid.name="Ground";near.name="Center";
                Check(Inspect()!=null,"puppet stage");
                scene.name="SlotMachScene";far.name="Background";mid.name="Middle";near.name="Fore";
                Check(Inspect()!=null,"slot stage");
                scene.name="BalancedHolySee";far.name="远景";mid.name="unexpected";near.name="前景";
                Check(Inspect()==null,"unknown renderer group accepted");mid.name="中景";
                var mask=Inspect();Check(mask!=null,"verified adapter");
                var shader=Shader.Find("Sprites/Default");var sky=Image("scorching_canopy");var atlas=Image("CanopyLayers");
                var sprite=Sprite.Create(sky,new Rect(0,0,sky.width,sky.height),Vector2.one*.5f);cleanup.Add(sprite);
                var api=type.GetField("style",Instance).FieldType.Assembly;
                Type Contract(string id)=>api.GetType("Aura.Core.Api.Presentation."+id,true);
                var empty=Activator.CreateInstance(api.GetType("Aura.Core.Api.Content.PublishedResourceRef",true));
                var glow=Activator.CreateInstance(Contract("BattlefieldGlow"),CanopySheet.LightX,CanopySheet.LightY,CanopySheet.GlowAt,CanopySheet.FlareAt,CanopySheet.WhiteAt);
                var layers=Activator.CreateInstance(Contract("BattlefieldLayers"),empty,CanopySheet.GroundRow,CanopySheet.Marks(),glow,false);
                var style=Activator.CreateInstance(Contract("BattlefieldAtmosphere"),Enum.Parse(Contract("BattlefieldMotif"),"Embers"),"#EF7946","#FFC676",32);
                style=style.GetType().GetMethod("WithLayers").Invoke(style,new[]{layers});
                camera.orthographic=false;camera.fieldOfView=95;camera.transform.position=new Vector3(0,0,-5);
                camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;
                int count=1;
                void Start(bool paint)=>Call("Initialize",art,shader,paint?sprite:null,camera,landing,style,paint,false,.8f,(Func<bool>)(()=>true),(Func<int>)(()=>count));
                Start(true);
                float Pulse()=>(float)type.GetField("pulse",Instance).GetValue(view);
                Check(Pulse()==0,"binding replayed gameplay feedback");
                var signal=core.GetType("Aura.Core.Combat.Careers.FieldCue",true);
                Call("Respond",Enum.Parse(signal,"Applied"),Time.unscaledTime);
                bool rejected=false;
                try{Call("SetLayers",art,shader,sky,mask);}catch(TargetInvocationException ex)when(ex.InnerException is ArgumentException){rejected=true;}
                Check(rejected&&!far.forceRenderingOff,"wrong-sized sheet altered the host");
                Call("SetLayers",art,shader,atlas,mask);
                foreach(var renderer in art.GetComponentsInChildren<Renderer>())renderer.gameObject.layer=30;
                camera.aspect=16f/9;
                Check((bool)Call("DrawFirstFrame")&&!far.forceRenderingOff,"original retired before activation");
                Check(Pulse()>0,"acknowledged pulse lost");
                Call("HideDecorations");Call("OnEnable");
                Check(far.forceRenderingOff&&mid.forceRenderingOff&&!actor.forceRenderingOff,"layer ownership");
                var mirrors=new List<SpriteRenderer>{mirror,near};
                adapter.GetMethod("UpdateMirrors",Instance).Invoke(mask,new object[]{mirrors});
                Check(mirror.forceRenderingOff&&!actor.forceRenderingOff,"mirror masking");
                mirrors.Clear();adapter.GetMethod("UpdateMirrors",Instance).Invoke(mask,new object[]{mirrors});
                Check(!mirror.forceRenderingOff&&near.forceRenderingOff,"mirror handback");
                Call("OnDisable");Check(!far.forceRenderingOff&&!mid.forceRenderingOff&&near.forceRenderingOff,"original flags");
                Call("OnEnable");Check(mid.forceRenderingOff,"parent reactivation");
                var mesh=art.Find("Landing").GetComponent<MeshFilter>().sharedMesh;
                var wings=art.Find("Wings").GetComponent<MeshFilter>().sharedMesh;
                Check(mesh.vertexCount==16&&wings.vertexCount==8,"one fissure");
                mesh.bounds=new Bounds(Vector3.right,new Vector3(1,1,1));
                for(int i=0;i<120;i++)Check((bool)Call("Draw",false),"static field");
                Check(mesh.bounds.center==Vector3.right,"stationary landing resubmitted");
                void Capture(int width,int height,int stacks,string name)
                {
                    var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
                    var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);
                    try
                    {
                        camera.targetTexture=target;camera.aspect=(float)width/height;count=stacks;
                        Check((bool)Call("DrawFirstFrame"),"projection "+name);
                        Check(mesh.vertexCount==12+4*stacks&&art.GetComponentsInChildren<MeshFilter>().Length==5,"bounded batches");
                        var vertices=mesh.vertices;
                        float line=Mathf.Lerp(vertices[1].y,vertices[0].y,(CanopySheet.GroundRow-540)/360f);
                        Check(Mathf.Abs(line-landing.position.y)<.0001f&&camera.WorldToViewportPoint(vertices[0]).y<.0001f,"floating bridge "+name);
                        camera.Render();RenderTexture.active=target;
                        pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();
                        foreach(var p in pixels.GetPixels32())if(p.r>250&&p.b>250&&p.g<5)throw new InvalidDataException("Visible camera clear in "+name);
                        File.WriteAllBytes(Path.Combine(root,"build/gui/BattleCanopy-"+name+".png"),pixels.EncodeToPNG());
                    }
                    finally
                    {
                        camera.targetTexture=null;RenderTexture.active=prior;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(pixels);
                    }
                }
                Capture(1600,900,1,"1");Capture(1600,900,4,"4");Capture(1600,900,7,"7");Capture(1600,900,9,"9");
                camera.transform.position+=Vector3.right;landing.position+=Vector3.up*.33f;
                Capture(1280,960,9,"Tall");camera.transform.position+=2*Vector3.left;Capture(2100,900,9,"Wide");
                Call("ReleaseResources");
                Check(!far.forceRenderingOff&&near.forceRenderingOff&&!mesh&&!wings&&art.childCount==0,"release geometry and restore");
                Start(false);
                Check(Pulse()==0,"personal setting replayed a pulse");
                Check((bool)Call("DrawFirstFrame")&&art.childCount==2&&!far.forceRenderingOff,"ambient-only without textures");
                Call("ReleaseResources");
                FieldFilms(core,camera,landing,art,mask,Image,root);
                Debug.Log("[BattlePresentation] PASS canopy 1/4/7/9, 4:3 and 21:9 pans, landing, 120 stable draws, masks, mirrors and ambient-only");
            }
            finally
            {
                Call("ReleaseResources");
                Object.DestroyImmediate(scene);
                for(int i=cleanup.Count-1;i>=0;i--)if(cleanup[i])Object.DestroyImmediate(cleanup[i]);
            }
        }
    }
}
