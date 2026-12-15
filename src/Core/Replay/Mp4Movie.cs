using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay;

// Unity renders and mixes only on the host thread. A single frame in flight bounds pipe backpressure.
internal sealed class Mp4Movie : IDisposable
{
    internal const int SampleRate=48000;
    private readonly string encoder,path,wave;
    private readonly VideoProfile profile;
    private readonly int samples;
    private int mixed;
    private FileStream? audio;
    private Process? process;
    private Task? pending;
    private Task<string>? errors;
    private bool closed,disposed;
    private readonly Stopwatch waiting=new();

    internal Mp4Movie(string encoder,string path,VideoProfile profile,int frames,bool sound)
    {
        this.encoder=encoder;this.path=path;this.profile=profile;wave=path+".wav";
        if(!sound)return;
        samples=checked((int)((long)frames*SampleRate/profile.FramesPerSecond));
        int bytes=checked(36+samples*4);
        audio=new FileStream(wave,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try
        {
            using var w=new BinaryWriter(audio,System.Text.Encoding.ASCII,true);
            w.Write(0x46464952);w.Write(bytes);w.Write(0x45564157);w.Write(0x20746D66);
            w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(SampleRate);w.Write(SampleRate*4);
            w.Write((short)4);w.Write((short)16);w.Write(0x61746164);w.Write(bytes-36);
        }
        catch{Dispose();throw;}
    }

    internal bool Ready(ReplaySoundtrack sound,long start)
    {
        if(audio!=null)
        {
            int count=Math.Min(samples-mixed,4096);
            byte[] data=sound.Mix(mixed,count,start);
            audio.Write(data,0,data.Length);mixed+=count;
            if(mixed<samples)return false;
            audio.Dispose();audio=null;
        }
        if(process==null)
        {
            string args=FormattableString.Invariant($"-hide_banner -loglevel error -nostdin -n -f rawvideo -pixel_format rgba -video_size {profile.Width}x{profile.Height} -framerate {profile.FramesPerSecond} -i pipe:0 ")+
                (samples>0?"-i \""+wave+"\" -shortest -c:a aac -b:a 160k ":"-an ")+
                "-vf vflip,scale=in_range=pc:out_range=tv:out_color_matrix=bt709,format=yuv420p,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709 "+
                "-c:v mpeg4 -q:v 3 -pix_fmt yuv420p -color_range tv -colorspace bt709 -color_primaries bt709 -color_trc bt709 "+
                "-movflags +faststart+write_colr -f mp4 \""+path+"\"";
            process=Process.Start(new ProcessStartInfo(encoder,args){WorkingDirectory=Path.GetDirectoryName(encoder),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true})
                ??throw new IOException("无法启动视频编码器。");
            errors=process.StandardError.ReadToEndAsync();
        }
        if(pending!=null)
        {
            if(!pending.IsCompleted)
            {
                if(waiting.Elapsed.TotalSeconds>60)throw new IOException("视频编码器写入超时。");
                return false;
            }
            pending.GetAwaiter().GetResult();pending=null;
        }
        if(!closed&&process.HasExited)throw new IOException("编码器提前退出，无法完成导出。");
        return true;
    }

    internal void Write(byte[] rgba)
    {
        if(rgba.Length!=profile.Width*profile.Height*4)throw new InvalidDataException("回放帧尺寸与导出分辨率不一致。");
        var stream=process!.StandardInput.BaseStream;
        waiting.Restart();
        pending=Task.Run(()=>stream.Write(rgba,0,rgba.Length));
    }
    internal bool Finished()
    {
        if(!closed){process!.StandardInput.Close();closed=true;waiting.Restart();}
        if(!process!.HasExited||!errors!.IsCompleted)
        {
            if(waiting.Elapsed.TotalSeconds>60)throw new IOException("视频编码器收尾超时。");
            return false;
        }
        if(process.ExitCode!=0||!File.Exists(path)||new FileInfo(path).Length==0)
            throw new IOException("编码失败。"+errors.GetAwaiter().GetResult().Trim());
        return true;
    }
    private static void Observe(Task? task)
    {
        if(task==null)return;
        try
        {
            if(!task.Wait(500))_=task.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        }
        catch(AggregateException){ /* cancellation closes the input pipe */ }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try
        {
            if(process!=null)
            {
                // Kill first so a blocked writer can leave the pipe before its owner is disposed.
                if(!process.HasExited)
                {
                    try{process.Kill();}catch(InvalidOperationException) when(process.HasExited){}
                    process.WaitForExit(1500);
                }
                Observe(pending);
                Observe(errors);
                if(!closed)try{process.StandardInput.Close();}catch(IOException){}
            }
        }
        finally
        {
            process?.Dispose();audio?.Dispose();
            if(samples>0)try{File.Delete(wave);}
            catch(Exception error) when(error is IOException or UnauthorizedAccessException)
            {Trace.TraceWarning("Replay audio cleanup: "+error.Message);}
        }
    }
}
