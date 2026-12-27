#nullable enable
using System;
using System.IO;

namespace Aura.Core.Api.Adventure.Worlds
{
    public enum WorldCue
    {
        Wind, StoneA, StoneB, StoneC, WaterA, WaterB, Page, Gate, Chime, Charge, Strike, Bell
    }

    /// <summary>Each journey uses its own verified, bounded PCM recordings.</summary>
    public static class WorldSound
    {
        public const int Rate=24000;
        public static float[] Decode(byte[] data)
        {
            // The world asset baker emits a canonical RIFF header with no auxiliary chunks.
            int Read(int n)=>BitConverter.ToInt32(data,n);
            if(data.Length<=44||data.Length>44+Rate*2*20||data.Length%2!=0||Read(0)!=0x46464952||
                Read(4)!=data.Length-8||Read(8)!=0x45564157||Read(12)!=0x20746d66||Read(16)!=16||
                Read(20)!=0x00010001||Read(24)!=Rate||Read(28)!=Rate*2||Read(32)!=0x00100002||
                Read(36)!=0x61746164||Read(40)!=data.Length-44)
                throw new InvalidDataException("Expected mono 24 kHz 16-bit RIFF sound");
            var samples=new float[(data.Length-44)/2];
            for(int i=0;i<samples.Length;i++)samples[i]=BitConverter.ToInt16(data,44+i*2)/32768f;
            return samples;
        }
    }
}
