using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static bool measuredCollection;
        // Cost of Unity object creation and field binding on the editor thread. A non-rendered
        // parent deliberately keeps these samples separate from player frame/Canvas timings.
        static void MeasureCollection(Dictionary<string,RectTransform> views,Action<bool,string> require)
        {
            if(measuredCollection)return;
            measuredCollection=true;
            const int n=10;
            var samples=Enumerable.Range(0,n).Select(i=>views["Pick."+i]).ToArray();
            var images=samples.Select(t=>t.Find("InventoryArt").GetComponent<Image>().sprite).ToArray();
            var cells=samples.Select(t=>t.GetComponent<InventoryPosition>().Data).ToArray();
            var font=samples[0].Find("Title").GetComponent<TMP_Text>().font;
            var theme=samples[0].GetComponent<CardDisplay>().PreviewTheme;
            var owner=new GameObject("MeasureCollection",typeof(RectTransform));
            var slots=new RectTransform[n];
            int creates=0,returns=0;
            long probe=GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new byte[4096]);
            bool tracksAllocations=GC.GetAllocatedBytesForCurrentThread()>probe;
            void Create(int i,int k)
            {
                var obj=new GameObject("Display",typeof(RectTransform));
                var rect=(RectTransform)obj.transform;rect.SetParent(owner.transform,false);
                obj.AddComponent<TextMeshProUGUI>().font=font;
                InventoryLayout.Bind(rect,cells[k],theme,null);
                InventoryLayout.Illustrate(rect,images[k]);
                slots[i]=rect;creates++;
            }
            void Drop(int i)
            {
                InventoryLayout.ClearTile(slots[i]);
                UnityEngine.Object.DestroyImmediate(slots[i].gameObject);
                returns++;
            }
            void Measure(string key,int count,Action<int> step)
            {
                var times=new double[count];
                int before=creates,closed=returns;
                long startBytes=GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<count;i++)
                {
                    long start=Stopwatch.GetTimestamp();
                    step(i);
                    times[i]=1000.0*(Stopwatch.GetTimestamp()-start)/Stopwatch.Frequency;
                }
                long bytes=GC.GetAllocatedBytesForCurrentThread()-startBytes;
                double first=times[0];
                Array.Sort(times);
                string allocation=tracksAllocations?(bytes/count).ToString(System.Globalization.CultureInfo.InvariantCulture):"unavailable";
                Debug.Log(FormattableString.Invariant($"[DisplayMeasure] {key} count={count} firstMs={first:F4} medianMs={times[count/2]:F4} p95Ms={times[(int)Math.Ceiling(count*.95)-1]:F4} maxMs={times[count-1]:F4} bytesPerStep={allocation} create={creates-before} release={returns-closed}"));
            }
            try
            {
                Measure("open-close-10",20,_=>{
                    for(int j=0;j<n;j++)Create(j,j);
                    for(int j=0;j<n;j++)Drop(j);
                    require(owner.transform.childCount==0,"window retained a card");
                });
                for(int j=0;j<n;j++)Create(j,j);
                int Index(int step,int slot)=>step%2==0?(slot+5)%n:slot;
                Measure("recreate-10",100,i=>{
                    for(int j=0;j<n;j++){Drop(j);Create(j,Index(i,j));}
                });
                var ids=slots.Select(s=>s.GetInstanceID()).ToArray();
                Measure("rebind-10",100,i=>{
                    for(int j=0;j<n;j++)
                    {
                        int k=Index(i,j);
                        InventoryLayout.PatchTile(slots[j],cells[k]);
                        InventoryLayout.Illustrate(slots[j],images[k]);
                    }
                });
                var original=cells[0];
                var amounts=Enumerable.Range(1,100).Select(i=>new InventoryCell{
                    Key=original.Key,Kind=original.Kind,Style="Card",W=196,H=296,Text=original.Text,
                    Art=original.Art,ArtKind=original.ArtKind,Rank=original.Rank,Tag=original.Tag,Note=original.Note,
                    Cost=original.Cost,Emphasis=original.Emphasis,Badge="×"+i}).ToArray();
                Measure("badge-1",100,i=>InventoryLayout.PatchTile(slots[0],amounts[i]));
                require(ids.SequenceEqual(slots.Select(s=>s.GetInstanceID()))&&
                    slots[0].Find("InventoryArt").GetComponent<Image>().sprite==images[0],"slot identity changed");
                var editor=ExampleEditor(ExampleSession(),"CustomStartCards");
                editor.Render();
                Measure("search-clear",30,i=>{
                    editor.Invoke("Search","引燃");var found=editor.Render();
                    editor.Invoke("Search","");var all=editor.Render();
                    require(found.Cells.Any(x=>x.Art=="solar_ignition")&&all.Cells.Count(x=>x.Style=="Card")==10,"search lost a card");
                });
                for(int i=0;i<n;i++)Drop(i);
                require(creates==returns,"unreturned display slots");
            }
            finally{UnityEngine.Object.DestroyImmediate(owner);}
        }
    }
}
