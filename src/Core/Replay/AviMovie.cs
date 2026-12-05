using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay
{
    // AVI 1.0, interleaved Motion JPEG and optional signed 16-bit stereo PCM.
    // idx1 offsets are relative to the four bytes spelling 'movi'.
    internal sealed class AviMovie : IDisposable
    {
        internal const int SampleRate = 48000;
        private readonly BinaryWriter writer;
        private readonly FileStream file;
        private readonly VideoProfile profile;
        private readonly bool sound;
        private readonly List<(string Code, int Offset, int Size)> index = new List<(string,int,int)>();
        private readonly long riff, movie, totalFrames, videoFrames, audioLength, byteRate, maxChunk;
        private int frames, samples, largest;

        internal AviMovie(string path, VideoProfile profile, bool sound)
        {
            this.profile = profile; this.sound = sound;
            file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            writer = new BinaryWriter(file, Encoding.ASCII, true);
            try
            {
                riff = Start("RIFF"); Tag("AVI ");
                long header = List("hdrl");
                long main = Start("avih");
                U(1000000 / profile.FramesPerSecond); byteRate = Reserve(); U(0); U(0x10);
                totalFrames = Reserve(); U(0); U(sound ? 2 : 1); maxChunk = Reserve();
                U(profile.Width); U(profile.Height); U(0); U(0); U(0); U(0); End(main);
                long video = List("strl"); videoFrames = StreamHeader("vids","MJPG",1,profile.FramesPerSecond,0);
                long format = Start("strf"); U(40); U(profile.Width); U(profile.Height);
                writer.Write((ushort)1); writer.Write((ushort)24); Tag("MJPG"); U(profile.Width * profile.Height * 3);
                U(0); U(0); U(0); U(0); End(format); End(video);
                if (sound)
                {
                    long audio = List("strl"); audioLength = StreamHeader("auds",null,4,SampleRate*4,4);
                    format = Start("strf"); writer.Write((ushort)1); writer.Write((ushort)2);
                    U(SampleRate); U(SampleRate*4); writer.Write((ushort)4); writer.Write((ushort)16);
                    End(format); End(audio);
                }
                End(header); movie = List("movi");
            }
            catch { Dispose(); throw; }
        }
        private long StreamHeader(string type,string? codec,int scale,int rate,int sampleSize)
        {
            long h = Start("strh"); Tag(type); if (codec == null) U(0); else Tag(codec);
            U(0); U(0); U(0); U(scale); U(rate); U(0); long length = Reserve(); U(0); U(-1); U(sampleSize);
            writer.Write((short)0); writer.Write((short)0);
            writer.Write((short)(type=="vids"?profile.Width:0)); writer.Write((short)(type=="vids"?profile.Height:0)); End(h);
            return length;
        }
        private void Tag(string text) => writer.Write(Encoding.ASCII.GetBytes(text));
        private void U(int number) => writer.Write(number);
        private long Reserve() { long at = file.Position; U(0); return at; }
        private long Start(string code) { Tag(code); return Reserve(); }
        private long List(string type) { long at=Start("LIST"); Tag(type); return at; }
        private void Patch(long at,int number)
        { long end = file.Position; file.Position=at; U(number); file.Position=end; }
        private void End(long size)
        {
            long bytes = file.Position - size - 4;
            Patch(size,checked((int)bytes));
            if ((bytes & 1) != 0) writer.Write((byte)0);
        }
        private void Data(string code, byte[] payload)
        {
            if (file.Position + payload.Length + (long)(index.Count+2)*16 + 64 >= int.MaxValue)
                throw new InvalidDataException("AVI 1.0 单文件大小已达上限。请选择更短的连续区间或较小的画面。");
            int offset=checked((int)(file.Position-movie-4));
            Tag(code); U(payload.Length); writer.Write(payload);
            if ((payload.Length&1)!=0) writer.Write((byte)0);
            index.Add((code,offset,payload.Length)); largest=Math.Max(largest,payload.Length);
        }
        internal void Write(byte[] jpeg,byte[]? pcm)
        {
            if (jpeg.Length<4 || jpeg[0]!=0xff || jpeg[1]!=0xd8 || jpeg[jpeg.Length-2]!=0xff || jpeg[jpeg.Length-1]!=0xd9)
                throw new InvalidDataException("图像编码器未返回完整 JPEG 帧。");
            if (sound && (pcm==null || pcm.Length%4!=0)) throw new InvalidDataException("PCM 声道未按帧对齐。");
            Data("00dc",jpeg); frames++;
            if (sound && pcm!=null) { Data("01wb",pcm); samples=checked(samples+pcm.Length/4); }
        }
        internal void Finish()
        {
            End(movie);
            long table=Start("idx1");
            foreach (var entry in index)
            { Tag(entry.Code); U(entry.Code=="00dc"?0x10:0); U(entry.Offset); U(entry.Size); }
            End(table); End(riff);
            Patch(totalFrames,frames); Patch(videoFrames,frames); if(sound) Patch(audioLength,samples);
            Patch(maxChunk,largest); Patch(byteRate,checked(largest*profile.FramesPerSecond+(sound?SampleRate*4:0)));
            file.Flush(true);
        }
        public void Dispose() { writer.Dispose(); file.Dispose(); }
    }
}
