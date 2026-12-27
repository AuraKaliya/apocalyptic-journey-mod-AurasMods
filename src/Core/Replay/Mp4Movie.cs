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
    private readonly Action<string>? log;
    internal int DeliveredFrames { get; private set; }
    internal Task PipesClosed { get; private set; }=Task.CompletedTask;

    internal Mp4Movie(string encoder,string path,VideoProfile profile,int frames,bool sound,Action<string>? log=null)
    {
        this.log=log;this.encoder=encoder;this.path=path;this.profile=profile;wave=path+".wav";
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
        if(disposed)throw new ObjectDisposedException(nameof(Mp4Movie));
        if(audio!=null)
        {
            using var mix=Diag.Time(log,"replay.export.mix");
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
            DeliveredFrames++;
            // Measure through the next host poll. No diagnostics or Unity objects enter the writer.
            Diag.Owner(log)?.Measure("replay.export.delivery",1,waiting.Elapsed.TotalMilliseconds,profile.Width*profile.Height*4L);
        }
        if(!closed&&process.HasExited)throw new IOException("编码器提前退出，无法完成导出。");
        return true;
    }

    internal void Write(byte[] rgba)
    {
        if(disposed)throw new ObjectDisposedException(nameof(Mp4Movie));
        if(process==null||closed||pending!=null)throw new InvalidOperationException("视频编码器尚未准备好接收下一帧。");
        if(rgba.Length!=profile.Width*profile.Height*4)throw new InvalidDataException("回放帧尺寸与导出分辨率不一致。");
        var stream=process!.StandardInput.BaseStream;
        waiting.Restart();
        pending=Task.Run(()=>stream.Write(rgba,0,rgba.Length));
    }
    internal bool Finished()
    {
        if(disposed)throw new ObjectDisposedException(nameof(Mp4Movie));
        if(pending!=null)return false;
        if(!closed){process!.StandardInput.Close();closed=true;waiting.Restart();}
        if(!process!.HasExited||!errors!.IsCompleted)
        {
            if(waiting.Elapsed.TotalSeconds>60)throw new IOException("视频编码器收尾超时。");
            return false;
        }
        Diag.Owner(log)?.Measure("replay.export.finalize",1,waiting.Elapsed.TotalMilliseconds);
        if(process.ExitCode!=0||!File.Exists(path)||new FileInfo(path).Length==0)
            throw new IOException("编码失败。"+errors.GetAwaiter().GetResult().Trim());
        return true;
    }
    // Only pipe handles for this terminated process can outlive a cancellation. Neither the
    // replay nor the output files are touched by this continuation, even during session close.
    private static async Task ClosePipes(Process encoder,bool closed,Task? writer,Task? reader)
    {
        try
        {
            using(encoder)
            {
                if(writer!=null)
                    try{await writer.ConfigureAwait(false);}
                    catch(Exception){ /* Cancellation broke the input pipe. */ }
                // Close stdin before awaiting stderr, also allowing EOF if Kill raced with exit.
                if(!closed)try{encoder.StandardInput.Close();}catch(IOException){}
                if(reader!=null)
                    try{await reader.ConfigureAwait(false);}
                    catch(Exception){ /* Process termination interrupted stderr. */ }
                encoder.StandardError.Dispose();
            }
        }
        catch(Exception error){Trace.TraceWarning("Replay pipe cleanup: "+error.GetType().Name);}
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try
        {
            if(process!=null&&!process.HasExited)
            {
                using var stop=Diag.Time(log,"replay.export.stop");
                try{process.Kill();}catch(InvalidOperationException) when(process.HasExited){}
                // Keep the file ownership barrier. The writer and stderr drain need no host waits.
                if(!process.WaitForExit(1500))throw new IOException("视频编码器未能及时退出。");
            }
        }
        finally
        {
            if(process!=null)
            {
                PipesClosed=ClosePipes(process,closed,pending,errors);
                process=null;pending=null;errors=null;
            }
            audio?.Dispose();
            if(samples>0)try{File.Delete(wave);}
            catch(Exception error) when(error is IOException or UnauthorizedAccessException)
            {Trace.TraceWarning("Replay audio cleanup: "+error.Message);}
        }
    }
}
