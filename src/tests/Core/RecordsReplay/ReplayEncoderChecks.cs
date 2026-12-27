using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Records;
using Aura.Core.Replay;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static class ReplayEncoderChecks
{
    internal static void Run(string root)
    {
        var folder=new DirectoryInfo(root);
        while(folder!=null&&!File.Exists(Path.Combine(folder.FullName,"AuraMods.sln")))folder=folder.Parent;
        if(folder==null)throw new InvalidOperationException("未识别当前测试所属工作树。");
        string tools=Path.Combine(folder.FullName,"src","resource","AuraTools","Resources","Encoder","win-x64");
        var manifest=JObject.Parse(File.ReadAllText(Path.Combine(tools,"manifest.json")));
        foreach(var entry in manifest["files"]!.Children())
        {
            string name=(string)entry["path"]!;
            if(Path.GetFileName(name)!=name)throw new InvalidDataException("编码工具名无效。");
            using var hash=System.Security.Cryptography.SHA256.Create();
            using var data=File.OpenRead(Path.Combine(tools,name));
            string digest=BitConverter.ToString(hash.ComputeHash(data)).Replace("-","");
            Checks.Check(data.Length==(long)entry["bytes"]!&&string.Equals(digest,(string)entry["sha256"]!,StringComparison.OrdinalIgnoreCase),
                "invalid replay encoder fixture "+name);
        }
        var profile=new VideoProfile(320,180,30);
        var silent=new ReplaySoundtrack(Array.Empty<RecordObservation>(),new RecordInfo(),0,400,true);
        string partial=Path.Combine(root,"cancelled.mp4");
        var cancel=new Mp4Movie(Path.Combine(tools,"ffmpeg.exe"),partial,profile,12,true);
        using(cancel)
        {
            var timer=Stopwatch.StartNew();
            while(!cancel.Ready(silent,0))
                if(timer.ElapsedMilliseconds>30000)throw new TimeoutException("编码器未就绪。");
            var frame=new byte[profile.Width*profile.Height*4];
            cancel.Write(frame);
            bool refused=false;
            try{cancel.Write(frame);}catch(InvalidOperationException){refused=true;}
            Checks.Check(refused&&cancel.DeliveredFrames==0&&!cancel.Finished(),"submitted frames cannot count as delivered or permit another in-flight write");
        }
        cancel.Dispose();
        Checks.Check(cancel.PipesClosed.Wait(5000)&&!File.Exists(partial+".wav"),"cancel must release in-flight audio and encoder");
        bool closed=false;
        try{cancel.Ready(silent,0);}catch(ObjectDisposedException){closed=true;}
        Checks.Check(closed,"an old tick cannot restart a canceled encoder");
        if(File.Exists(partial))
        {
            using var released=File.Open(partial,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Checks.Check(released.CanWrite,"cancellation left the partial video locked");
        }
        foreach(bool audio in new[]{false,true})
        {
            string path=Path.Combine(root,audio?"sound test.mp4":"video test.mp4");
            var limit=Stopwatch.StartNew();
            using(var encoder=new Mp4Movie(Path.Combine(tools,"ffmpeg.exe"),path,profile,12,audio))
            {
                int index=0;
                while(true)
                {
                    if(limit.ElapsedMilliseconds>30000)throw new TimeoutException("MP4 编码未完成。");
                    if(encoder.Ready(silent,0))
                    {
                        Checks.Check(encoder.DeliveredFrames==index,"progress advances only after the previous write completed");
                        if(index<12){encoder.Write(new byte[profile.Width*profile.Height*4]);index++;}
                        else if(encoder.Finished())break;
                    }
                    Thread.Sleep(1);
                }
            }
            using var probe=Process.Start(new ProcessStartInfo(Path.Combine(tools,"ffprobe.exe"),
                "-v error -count_frames -show_entries stream=codec_name,nb_read_frames,width,height,sample_rate -of json \""+path+"\"")
                {WorkingDirectory=tools,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true});
            var streams=JObject.Parse(probe.StandardOutput.ReadToEnd())["streams"]!.Children().ToArray();
            probe.WaitForExit();
            Checks.Check(probe.ExitCode==0&&!File.Exists(path+".wav")&&streams.Length==(audio?2:1)&&
                streams.Any(v=>(string?)v["codec_name"]=="mpeg4"&&(int?)v["nb_read_frames"]==12&&(int?)v["width"]==320&&(int?)v["height"]==180)&&
                (!audio||streams.Any(v=>(string?)v["codec_name"]=="aac"&&(int?)v["sample_rate"]==48000)),
                "MP4 decode, 12 frames, "+(audio?"48 kHz AAC":"no audio"));
        }
    }
}
