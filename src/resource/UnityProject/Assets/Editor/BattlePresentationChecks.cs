using System;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
        const string Media="Aura.Core.Presentation.Media.";

        static void Check(bool valid,string message)
        {
            if(!valid)throw new InvalidOperationException("Battle presentation: "+message);
        }

        internal static void Verify(Assembly core)
        {
            var scene=new GameObject("Field test");
            var lens=new GameObject("Field camera",typeof(Camera));
            var material=new Material(Shader.Find("Sprites/Default"));
            Mesh mesh=null;
            try
            {
                var camera=lens.GetComponent<Camera>();
                camera.transform.position=new Vector3(0,0,-10);
                camera.orthographic=true;
                camera.orthographicSize=4;
                camera.aspect=16f/9;
                var geometry=Activator.CreateInstance(core.GetType(Media+"SceneryMesh",true),Instance,null,
                    new object[]{"Backdrop",scene.transform,material,"Default",100,true},null);
                mesh=scene.GetComponentInChildren<MeshFilter>().sharedMesh;
                var type=core.GetType(Media+"SceneryBackdrop",true);
                var view=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
                void Set(string key,object value)=>type.GetField(key,Instance).SetValue(view,value);
                Set("backdrop",geometry);
                Set("viewCamera",camera);
                Set("image",Texture2D.whiteTexture);
                Set("imageRegion",new Rect(0,0,Texture2D.whiteTexture.width,Texture2D.whiteTexture.height));
                Set("ground",scene.transform);
                Set("live",(Func<bool>)(()=>true));
                var step=(Action)Delegate.CreateDelegate(typeof(Action),view,type.GetMethod("LateUpdate",Instance));
                Benchmark(step,mesh,camera,scene.transform);
                VerifyCard(core);
                VerifyFamiliar(core);
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-auraBattlePreview")>=0)
                {
                    RenderFields(core,camera);
                    Canopy(core,camera);
                }
            }
            finally
            {
                Object.DestroyImmediate(scene);
                Object.DestroyImmediate(lens);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
            }
        }

        static void Benchmark(Action step,Mesh mesh,Camera camera,Transform root)
        {
            for(int i=0;i<100;i++)step();
            Check(mesh.vertexCount==4&&Mathf.Abs(mesh.bounds.size.x-8*camera.aspect)<.001f,"first frame");
            var timer=new Stopwatch();
            var samples=new double[7];
            for(int trial=0;trial<samples.Length;trial++)
            {
                timer.Restart();
                for(int i=0;i<5000;i++)step();
                timer.Stop();
                samples[trial]=timer.Elapsed.TotalMilliseconds;
            }
            Array.Sort(samples);
            Debug.Log($"[BattlePresentation] stationary 5000 updates medianMs={samples[3]:F3} range={samples[0]:F3}..{samples[6]:F3}");
            // A stationary tick must not submit a replacement mesh.
            mesh.bounds=new Bounds(Vector3.up,new Vector3(1,1,1));
            step();
            Check(mesh.bounds.center==Vector3.up,"stationary mesh resubmitted");
            camera.transform.position+=Vector3.right;
            step();
            Check(Mathf.Abs(mesh.bounds.center.x-1)<.001f,"camera moved");
            root.position+=2*Vector3.right;
            step();
            Check(Mathf.Abs(mesh.bounds.center.x+1)<.001f,"parent moved");
            camera.aspect=4f/3;
            step();
            Check(Mathf.Abs(mesh.bounds.size.x-8*camera.aspect)<.001f,"window resized");
            camera.orthographicSize=3;
            step();
            Check(Mathf.Abs(mesh.bounds.size.y-6)<.001f,"camera zoom");
        }
    }
}
