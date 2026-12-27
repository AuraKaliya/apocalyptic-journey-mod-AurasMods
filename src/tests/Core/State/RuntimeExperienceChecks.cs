using System;
using System.IO;
using Aura.Core.Hosting;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using static Aura.Runtime.Tests.StateContractChecks;

namespace Aura.Runtime.Tests;

internal static class RuntimeExperienceChecks
{
    internal static void Run(string path)
    {
        var mods=new DirectoryInfo(Path.Combine(path,"game_Data","Mods"));
        Require(ModuleRound.DataDirectory(mods,true)==Path.Combine(mods.Parent!.FullName,"ModsData","AuraCore"),"Game data must be outside Mods");
        Require(!Directory.Exists(mods.FullName),"Resolving a data root should not create the install path");
        long tick=0;
        int errors=0;
        var q=new FrameQueue(2,()=>tick,(_,__)=>errors++);
        string order="";
        Require(q.Add(1,"multi",()=>{order+="a";tick+=2;return tick>=4;},null),"admit");
        Require(!q.Add(1,"multi",()=>true,null),"deduplicate");
        q.Add(1,"dead",()=>throw new Exception(),()=>false);
        q.Add(1,"broken",()=>throw new InvalidOperationException(),null);
        q.Add(1,"b",()=>{order+="b";return true;},null);
        q.Advance(1);
        Require(order==""&&q.Count==4,"same-frame work");
        q.Advance(2);
        Require(order=="a"&&q.Count==4,"budget");
        q.Advance(3);
        Require(order=="aba"&&errors==1&&q.Count==0,"fairness and error isolation");
        q.Add(3,"replace",()=>throw new Exception(),null);
        q.Cancel("replace");
        q.Add(3,"replace",()=>{order+="c";return true;},null);
        q.Advance(4);
        Require(order=="abac"&&errors==1&&!q.HasWork,"cancel must not shadow replacement");
        q.Add(4,"last",()=>false,null);
        q.Cancel("last");q.Advance(5);
        Require(!q.HasWork,"cancelled ticket retained");
        Priorities();
        SustainedInteraction();
        Require(NativeMediaSignals.SealFill("0.55")==0.55f&&NativeMediaSignals.SealFill(null)==1&&
            NativeMediaSignals.SealFill("NaN")==1&&NativeMediaSignals.SealFill("3")==1,"scale must be opt-in and bounded");
        foreach(var row in new[]{(128f,61.9f),(128f,61f),(130f,61f)})
        {
            var fit=SealIconLayout.CompactSeal(.55f,row.Item1,row.Item2,60);
            Require(Math.Abs(row.Item1*fit.Scale-33)<.001f&&fit.Inset==16.5f,
                "The seal must stay within the thumbnail on shop, equipped deck and vault rows.");
        }
        Directory.CreateDirectory(path);
        var file=Path.Combine(path,"published-source.bin");
        var bytes=new byte[]{1,2,3};
        File.WriteAllBytes(file,bytes);
        var source=new PublishedFile(file,"resource",bytes.Length,FileFingerprint.Sha256(new MemoryStream(bytes)));
        Require(source.VerifySource()&&!source.VerifySource(),"repeated resource metadata");
        File.WriteAllBytes(file,new byte[]{3,2,1});
        File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(-5));
        bool rejected=false;
        try{source.VerifySource();}catch(InvalidDataException){rejected=true;}
        Require(rejected,"same-size replacement must be checked");
    }
    private static void SustainedInteraction()
    {
        long tick=0,wait=0;
        int interactions=0,visible=0,opening=0,prefetch=0,cancelled=0,overruns=0;
        var q=new FrameQueue(4,()=>tick,(_,ex)=>throw ex,(_,__)=>overruns++);
        q.WaitMeasured=(priority,ticks,dead)=>{if(dead)cancelled++;else if(priority==FramePriority.Visible)wait=ticks;};
        q.Add(0,"input",()=>{interactions++;tick+=4;return false;},null,FramePriority.Interaction);
        q.Add(0,"visible",()=>{visible++;tick+=4;return true;},null,FramePriority.Visible);
        q.Add(0,"open",()=>{opening++;tick+=4;return true;},null,FramePriority.Opening);
        q.Add(0,"background",()=>{prefetch++;return true;},null,FramePriority.Prefetch);
        for(int frame=1;frame<=120;frame++){q.Advance(frame);q.Advance(frame);}
        Require(visible==1&&opening==1&&interactions==118&&wait==4*(FrameQueue.PromotionAge-1)&&overruns==0,
            "eligible UI waits must be bounded even at exactly the frame budget");
        Require(prefetch==0,"speculation cannot displace interactive work");
        q.Cancel("input");q.Advance(121);
        Require(cancelled==1&&prefetch==1&&!q.HasWork,"retired work releases the queue");
    }
    private static void Priorities()
    {
        long clock=0,overrun=0;
        string order="";
        var q=new FrameQueue(2,()=>clock,(_,ex)=>throw ex,(_,ticks)=>overrun=ticks);
        void Add(string key,FramePriority priority,int cost=1)
        {
            q.Add(0,key,()=>{order+=key;clock+=cost;return true;},null,priority);
        }
        Add("i",FramePriority.Idle);
        Add("p",FramePriority.Prefetch);
        Add("o",FramePriority.Opening);
        Add("v",FramePriority.Visible);
        Add("x",FramePriority.Interaction);
        q.Advance(1);q.Advance(1);
        Require(order=="xv"&&q.Count==3,"separate priority budgets or repeated pump");
        q.Advance(2);q.Advance(3);
        Require(order=="xvopi","loading priority");
        Add("slow",FramePriority.Visible,4);
        q.Advance(4);
        Require(overrun==4&&!q.HasWork,"indivisible overrun was not measured");
        q.Add(4,"cancel",()=>{
            q.Cancel("cancel");
            q.Add(5,"cancel",()=>{order+="r";return true;},null,FramePriority.Prefetch);
            return false;
        },null,FramePriority.Interaction);
        q.Advance(5);
        Require(q.Count==1&&!order.EndsWith("r"),"cancelled job stole its own replacement");
        q.Advance(6);
        Require(order.EndsWith("r")&&!q.HasWork,"replacement did not run");
        Add("cancelled",FramePriority.Prefetch);
        q.Cancel("cancelled");
        Require(!q.HasWork,"cancel retained a dormant closure");
        q.Add(6,"close",()=>{q.Clear();return false;},null,FramePriority.Interaction);
        Add("leaked",FramePriority.Opening);q.Advance(7);
        Require(!q.HasWork&&!order.EndsWith("leaked"),"stopped generation still executed work");
    }
}
