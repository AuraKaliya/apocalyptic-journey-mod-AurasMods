using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        // No combat scripts or additive overlays. Render just the shipped field textures
        // with Core's current geometry and transition, and use magenta to detect a gap.
        static void RenderFields(Assembly core,Camera camera)
        {
            Check(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null,"preview needs a graphics device");
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
            string folder=Path.Combine(root,"build/gui");
            Directory.CreateDirectory(folder);
            const int width=1280,height=720;
            var swap=core.GetType(Media+"BattlefieldTransition`1",true).MakeGenericType(typeof(GameObject));
            var state=Activator.CreateInstance(swap,true);
            var type=core.GetType(Media+"SceneryBackdrop",true);
            var objects=new List<Object>();
            var target=RenderTexture.GetTemporary(width,height,24);
            var prior=RenderTexture.active;
            var readback=new Texture2D(width,height,TextureFormat.RGB24,false);
            var geometry=new Dictionary<GameObject,object>();
            var retired=new HashSet<GameObject>();
            try
            {
                camera.transform.position=new Vector3(0,0,-10);
                camera.orthographicSize=4;camera.aspect=16f/9;
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;
                camera.targetTexture=target;camera.cullingMask=1<<30;
                GameObject Field(string name)
                {
                    var field=new GameObject(name);
                    objects.Add(field);field.SetActive(false);
                    return field;
                }
                bool Draw(GameObject field)
                {
                    var firstFrame=type.GetMethod("DrawFirstFrame",Instance);
                    if(geometry.TryGetValue(field,out var existing))return (bool)firstFrame.Invoke(existing,null);
                    var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    objects.Add(image);
                    Check(image.LoadImage(File.ReadAllBytes(Path.Combine(root,"src/resource/Terrias/Resources/Media/Scenery",field.name+".png"))),"official scenery texture");
                    image.wrapMode=TextureWrapMode.Clamp;
                    var art=new Material(Shader.Find("Sprites/Default")){mainTexture=image};
                    objects.Add(art);
                    var mesh=Activator.CreateInstance(core.GetType(Media+"SceneryMesh",true),Instance,null,
                        new object[]{"Backdrop",field.transform,art,"Default",100,true},null);
                    var filter=field.GetComponentInChildren<MeshFilter>(true);
                    objects.Add(filter.sharedMesh);filter.gameObject.layer=30;
                    var view=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
                    geometry.Add(field,view);
                    void Set(string k,object v)=>type.GetField(k,Instance).SetValue(view,v);
                    Set("viewCamera",camera);Set("ground",field.transform);Set("backdrop",mesh);
                    Set("image",image);Set("imageRegion",new Rect(0,0,image.width,image.height));
                    return (bool)firstFrame.Invoke(view,null);
                }
                void Retire(GameObject field)
                {
                    Check(retired.Add(field),"retired twice");
                    field.SetActive(false);
                }
                void Start(GameObject next)=>swap.GetMethod("Start",Instance).Invoke(state,new object[]{next,(Action<GameObject>)Retire});
                bool Present(GameObject next)=>(bool)swap.GetMethod("Present",Instance).Invoke(state,new object[]{
                    next,(Func<bool>)(()=>Draw(next)),(Action<GameObject>)(ready=>ready.SetActive(true)),(Action<GameObject>)Retire});
                Color32[] Capture(string stage,bool empty=false)
                {
                    camera.Render();
                    RenderTexture.active=target;
                    readback.ReadPixels(new Rect(0,0,width,height),0,0);readback.Apply();
                    var pixels=readback.GetPixels32();
                    int gaps=0;
                    foreach(var c in pixels)if(c.r==255&&c.g==0&&c.b==255)gaps++;
                    Check(gaps==(empty?width*height:0),stage+" uncovered pixels="+gaps);
                    if(!empty)File.WriteAllBytes(Path.Combine(folder,"BattleField-"+stage+".png"),readback.EncodeToPNG());
                    return pixels;
                }
                void VerifyWaitingFrame()
                {
                    camera.Render();RenderTexture.active=target;
                    readback.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    var data=readback.GetRawTextureData<byte>();
                    for(int i=0;i<data.Length;i+=3)
                        if(data[i]==255&&data[i+1]==0&&data[i+2]==255)
                            throw new InvalidOperationException("Visible gap during the loading interval");
                }
                var first=Field("scorching_canopy");
                var superseded=Field("moon_domain");
                var second=Field("samsara_garden");
                Start(first);Check(Present(first),"initial display");
                var before=Capture("Before");
                Start(superseded);
                camera.transform.rotation=Quaternion.Euler(0,180,0);
                Check(!Present(superseded)&&!superseded.activeSelf&&first.activeSelf,"failed first frame hid old scene");
                camera.transform.rotation=Quaternion.identity;
                Start(second);
                Check(!Present(superseded),"stale scenery published");
                var draw=type.GetMethod("Draw",Instance);
                for(int i=0;i<120;i++)
                {
                    Check(first.activeSelf&&!second.activeSelf&&!superseded.activeSelf,"gap in handoff");
                    Check((bool)draw.Invoke(geometry[first],new object[]{false}),"stable frame");
                    VerifyWaitingFrame();
                }
                var waiting=Capture("Waiting");
                camera.transform.rotation=Quaternion.Euler(0,180,0);
                Check(!Present(second)&&!second.activeSelf&&first.activeSelf,"camera gap released the old frame");
                camera.transform.rotation=Quaternion.identity;
                Check(Present(second),"first frame did not recover");
                var after=Capture("After");
                int changes=0;
                for(int i=0;i<before.Length;i++)
                {
                    Check(before[i].Equals(waiting[i]),"visible frame changed during load");
                    if(!before[i].Equals(after[i]))changes++;
                }
                Check(changes>width*height/2&&retired.Count==2,"empty replacement");
                swap.GetMethod("Clear",Instance).Invoke(state,new object[]{(Action<GameObject>)Retire});
                Capture("Cleared",true);
                Check(retired.Count==3,"incomplete disposal");
                Debug.Log("[BattlePresentation] PASS rendered 1280x720, waitRenders=120, failedFirstFrames=2, gaps=0, changed="+changes+", clear=all");
            }
            finally
            {
                camera.targetTexture=null;RenderTexture.active=prior;RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
                foreach(var obj in objects)if(obj)Object.DestroyImmediate(obj);
            }
        }
    }
}
