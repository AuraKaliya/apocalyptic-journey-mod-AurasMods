using System;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        static void VerifyCard(Assembly core)
        {
            var type=core.GetType(Media+"CardDeparture",true);
            var progress=core.GetType(Media+"BurnProgress",true);
            var capture=progress.GetMethod("Capture",BindingFlags.Static|BindingFlags.NonPublic);
            var shader=Shader.Find("Hidden/Aura/BattlePresentationTest");
            Check(shader,"editor burn material");
            var driver=new Material(shader);
            var seal=new Material(shader);
            var edge=new Material(shader);
            var other=new Material(shader);
            var card=new GameObject("Departure");
            var second=new GameObject("Same card, another root");
            Transform Child(Transform parent,string name,Material surface=null)
            {
                var item=new GameObject(name);
                item.transform.SetParent(parent,false);
                if(surface)item.AddComponent<MeshRenderer>().sharedMaterial=surface;
                return item.transform;
            }
            object Watch(GameObject root)=>capture.Invoke(null,new object[]{root.transform});
            try
            {
                var front=Child(card.transform,"Front");
                var icon=Child(front,"icon",driver);
                var border=Child(front,"FrontBack",edge);
                var slot=Child(Child(Child(front,"Icons"),"Ench"),"Item",seal);
                Check(Watch(second)==null,"incomplete second card");
                slot.gameObject.SetActive(false);
                Check(Watch(card)==null,"hidden enchantment");
                slot.gameObject.SetActive(true);
                slot.GetComponent<MeshRenderer>().sharedMaterial=driver;
                Check(Watch(card)==null,"shared host material");
                slot.GetComponent<MeshRenderer>().sharedMaterial=seal;
                var burn=Watch(card);
                Check(burn!=null,"capture native driver");
                var sync=(Action)Delegate.CreateDelegate(typeof(Action),burn,progress.GetMethod("Synchronize",Instance));
                for(int i=0;i<=90;i++)
                {
                    float x=Mathf.Lerp(50,-90,i/90f);
                    driver.SetFloat("_Fade",x);
                    sync();
                    Check(seal.GetFloat("_Fade")==x,"seal out of time at sample "+i);
                }
                seal.SetFloat("_Fade",11);
                driver.SetFloat("_Fade",-20);sync();
                Check(seal.GetFloat("_Fade")==11,"took over a new tween");
                seal.SetFloat("_Fade",-90);sync();
                Check(seal.GetFloat("_Fade")==-90,"resumed after another owner");
                var next=Watch(card);
                slot.GetComponent<MeshRenderer>().sharedMaterial=other;
                progress.GetMethod("Synchronize",Instance).Invoke(next,null);
                Check(other.GetFloat("_Fade")==50&&seal.GetFloat("_Fade")==-90,"changed replacement material");

                // The editor has no live CardItem. Exercise the exact built component's
                // ownership and callbacks without constructing a host MonoBehaviour.
                object Create()=>System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
                object Call(object target,string name,params object[] args)=>type.GetMethod(name,Instance).Invoke(target,args);
                var exit=Create();var concurrent=Create();
                int released=0,otherReleased=0;
                Call(exit,"Begin",(Action)(()=>released++),true);
                Call(exit,"Begin",(Action)(()=>released+=100),true);
                Call(concurrent,"Begin",(Action)(()=>otherReleased++),false);
                driver.mainTexture=Texture2D.blackTexture;edge.mainTexture=Texture2D.grayTexture;
                Call(exit,"Protect",icon,driver.mainTexture,border,edge.mainTexture);
                var late=(Action)Call(exit,"BeforeRepaint");
                driver.mainTexture=edge.mainTexture=Texture2D.whiteTexture;
                late();
                Check(driver.mainTexture==Texture2D.blackTexture&&edge.mainTexture==Texture2D.grayTexture,"flip rewrote burning face");
                late=(Action)Call(exit,"BeforeRepaint");
                border.GetComponent<MeshRenderer>().sharedMaterial=other;
                other.mainTexture=Texture2D.whiteTexture;late();
                Check(other.mainTexture==Texture2D.whiteTexture,"repaint overwrote replacement material");
                Call(exit,"OnDisable");Call(exit,"OnDestroy");Call(exit,"Finish");
                Check(released==1&&otherReleased==0,"interrupted or concurrent release");
                Call(exit,"Begin",(Action)(()=>released++),false);
                driver.mainTexture=Texture2D.whiteTexture;late();
                Check(driver.mainTexture==Texture2D.whiteTexture&&Call(exit,"BeforeRepaint")==null,"stale flip updated reused card");
                Call(concurrent,"OnDestroy");Call(exit,"Finish");
                Check(released==2&&otherReleased==1,"recycled release");
                Debug.Log("[BattlePresentation] PASS burn samples=91, flip, replacement, cancellation, simultaneous roots and reuse");
            }
            finally
            {
                Object.DestroyImmediate(card);Object.DestroyImmediate(second);
                foreach(var material in new[]{driver,seal,edge,other})Object.DestroyImmediate(material);
            }
        }
    }
}
