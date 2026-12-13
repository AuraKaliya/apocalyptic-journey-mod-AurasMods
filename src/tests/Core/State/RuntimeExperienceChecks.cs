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
        Require(NativeMediaSignals.SealFill("0.55")==0.55f&&NativeMediaSignals.SealFill(null)==1&&
            NativeMediaSignals.SealFill("NaN")==1&&NativeMediaSignals.SealFill("3")==1,"scale must be opt-in and bounded");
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
}
