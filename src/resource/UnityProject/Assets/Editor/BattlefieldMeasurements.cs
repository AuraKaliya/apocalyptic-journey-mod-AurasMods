using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;
using Watch=System.Diagnostics.Stopwatch;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        // Time the compiled production method with a simulated clock. Exclude lookup, test camera
        // motion, rasterization, readback and file I/O. The first 120 updates warm up the same path.
        static void MeasureField(object view,Camera camera,Transform root,Sprite sprite,string label,bool water,bool quiet)
        {
            var type=view.GetType();
            var draw=(Func<bool,float,bool>)Delegate.CreateDelegate(typeof(Func<bool,float,bool>),view,type.GetMethod("DrawAt",Instance));
            var start=camera.transform.position;
            float aspect=camera.aspect;
            var bodies=new List<SpriteRenderer>(6);
            Predicate<SpriteRenderer> idle=s=>true;
            void Bind()=>type.GetMethod("BindReflections",Instance).Invoke(view,new object[]{bodies,idle});
            try
            {
                camera.aspect=16f/9;
                if(water)
                {
                    for(int i=0;i<6;i++)
                    {
                        var actor=new GameObject("Mirror sample").AddComponent<SpriteRenderer>();
                        bodies.Add(actor);
                        actor.sprite=sprite;actor.transform.position=Vector3.right*(i-2);
                    }
                    Bind();
                }
                Check(draw(true,15),label+" measurement setup");
                if(water)
                {
                    int drawn=0;
                    foreach(var copy in root.GetComponentsInChildren<SpriteRenderer>())
                        if(copy.enabled&&copy.sprite==sprite)drawn++;
                    Check(root.childCount==11&&drawn==6,label+" sample mirrors");
                }
                Run(false);
                if(!quiet)Run(true);
            }
            finally
            {
                camera.transform.position=start;camera.aspect=aspect;
                foreach(var body in bodies)Object.DestroyImmediate(body.gameObject);
                bodies.Clear();
                if(water)Bind();
            }

            void Run(bool pan)
            {
                const int frames=240;
                var times=new double[7];
                var bytes=new long[7];
                int frame=0;
                bool valid=true;
                long Step()
                {
                    float now=16+frame++/60f;
                    if(pan)camera.transform.position=start+Vector3.right*(.65f*Mathf.Sin(now*1.6f));
                    long begin=Watch.GetTimestamp();
                    valid&=draw(false,now);
                    return Watch.GetTimestamp()-begin;
                }
                for(int i=0;i<120;i++)Step();
                for(int trial=0;trial<times.Length;trial++)
                {
                    long ticks=0;
                    long before=Allocated();
                    for(int i=0;i<frames;i++)ticks+=Step();
                    long after=Allocated();
                    bytes[trial]=before<0||after<0?-1:after-before;
                    times[trial]=ticks*1000d/Watch.Frequency/frames;
                }
                Check(valid,label+" measurement lost a frame");
                Array.Sort(times);Array.Sort(bytes);
                var mode=quiet?"Reduced":pan?"Pan":"Stable";
                Debug.Log(FormattableString.Invariant($"[BattlePresentation] DrawAt {label} {mode} mirrors={bodies.Count} batches=7 frames={frames} meanMedianMs={times[3]:F6} minMs={times[0]:F6} maxMs={times[6]:F6} allocatedPerBatch={bytes[3]}"));
            }
            static long Allocated()
            {
                try{return GC.GetAllocatedBytesForCurrentThread();}
                catch(NotSupportedException){return -1;}
            }
        }
    }
}
