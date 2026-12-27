using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using Aura.Foundation.Storage;

namespace Aura.Core.Presentation.Media;

// Raw Deflate of [magic, width, height, pose count, step count], in Unity
// texture order. Both encodings allow random access without a prior pose.
internal sealed class RoleFrameTransition
{
    private const int MaxBytes=64*1024*1024;
    private const int Runs=0x31414652,Tiles=0x32414652;
    private readonly byte[][] blocks=Array.Empty<byte[]>();
    private readonly TileSet? tiles;
    internal readonly int Width,Height,Steps,Count;
    internal int PixelBytes=>Width*Height*4;

    internal static RoleFrameTransition Load(string path,string digest,int count,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        using var file=File.OpenRead(path);
        if(file.Length is <=0 or >MaxBytes)throw new InvalidDataException("Invalid role transition file size.");
        using var reader=new BinaryReader(file);
        var data=reader.ReadBytes((int)file.Length);
        if(AtomicFileStore.Digest(data)!=digest)throw new InvalidDataException("Role transition bytes changed.");
        using var input=new MemoryStream(data,false);
        return new RoleFrameTransition(input,count,token);
    }

    internal RoleFrameTransition(Stream source,int expected,CancellationToken token=default)
    {
        using var stream=new DeflateStream(source,CompressionMode.Decompress,true);
        using var input=new BinaryReader(stream);
        int format=input.ReadInt32();
        if(format!=Runs&&format!=Tiles)throw new InvalidDataException("Unknown role transition format.");
        Width=input.ReadInt32();Height=input.ReadInt32();Count=input.ReadInt32();Steps=input.ReadInt32();
        if(Width is <1 or >1024||Height is <1 or >1024||Count!=expected||Count is <1 or >128||Steps is <2 or >120)
            throw new InvalidDataException("Invalid role transition dimensions.");
        if(format==Tiles)
        {
            tiles=new TileSet(input,Width,Height,Count*Steps,token);
            if(stream.ReadByte()!=-1)throw new InvalidDataException("Extra role frames.");
            return;
        }
        // RFA1 has one basis and N independent RGBA patches per pose.
        blocks=new byte[Count*(Steps+1)][];
        int budget=MaxBytes;
        for(int i=0;i<blocks.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            int length=input.ReadInt32();
            if(length<0||length>budget||length>PixelBytes*3||length%4!=0||i%(Steps+1)==0&&length==0)
                throw new InvalidDataException("Invalid role frame size.");
            budget-=length;
            var block=blocks[i]=input.ReadBytes(length);
            if(block.Length!=length)throw new EndOfStreamException();
            for(int pos=0,end=0;pos<length;)
            {
                if(length-pos<8)throw new InvalidDataException("Truncated role frame.");
                int offset=BitConverter.ToInt32(block,pos),size=BitConverter.ToInt32(block,pos+4);
                if(offset<end||offset%4!=0||size<=0||size%4!=0||size>length-pos-8||offset>PixelBytes-size)
                    throw new InvalidDataException("Invalid role frame span.");
                end=offset+size;pos+=8+size;
            }
        }
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Extra role frames.");
    }

    internal void Draw(int index,int step,byte[] pixels)
    {
        if(index<0||index>=Count||step<1||step>Steps||pixels.Length!=PixelBytes)throw new ArgumentOutOfRangeException();
        Array.Clear(pixels,0,pixels.Length);
        if(tiles!=null){tiles.Draw(index*Steps+step-1,pixels);return;}
        int start=index*(Steps+1);
        Apply(blocks[start],pixels);Apply(blocks[start+step],pixels);
    }

    private static void Apply(byte[] block,byte[] pixels)
    {
        for(int pos=0;pos<block.Length;)
        {
            int offset=BitConverter.ToInt32(block,pos),size=BitConverter.ToInt32(block,pos+4);
            Buffer.BlockCopy(block,pos+8,pixels,offset,size);
            pos+=8+size;
        }
    }

    // RFA2 shares 16x16 tiles between poses. Each tile references sixteen
    // 4x4 RGBA cells, so even a moving highlight can reuse the surrounding
    // pixels. Index zero is transparent at either level.
    private sealed class TileSet
    {
        private const int Side=16,Cell=4,Line=Cell*4,Size=Cell*Line,CellsPerTile=16;
        private readonly int columns,rows,stride,frameBytes;
        private readonly byte[] atlas,indices;
        private readonly int[] offsets;

        internal TileSet(BinaryReader input,int width,int height,int frames,CancellationToken token)
        {
            if(width%Side!=0||height%Side!=0)throw new InvalidDataException("Unaligned role tiles.");
            columns=width/Side;rows=height/Side;stride=width*4;frameBytes=columns*rows*2;
            int count=input.ReadInt32(),cells=input.ReadInt32();
            if(count is <1 or >ushort.MaxValue||cells<1||
                (long)cells*Size+count*CellsPerTile*4+frames*frameBytes>MaxBytes)
                throw new InvalidDataException("Invalid role tile budget.");
            atlas=Read(input,cells*Size,token);
            // Transparent cells and tiles have a canonical zero index. Reject
            // empty aliases so a malformed frame cannot hide the wearer.
            for(int start=0;start<atlas.Length;start+=Size)
            {
                if((start&65535)==0)token.ThrowIfCancellationRequested();
                int alpha=start+3;
                while(alpha<start+Size&&atlas[alpha]==0)alpha+=4;
                if(alpha>=start+Size)throw new InvalidDataException("Empty role cell.");
            }
            offsets=new int[count*CellsPerTile];
            var buffer=new byte[65536];
            for(int start=0;start<offsets.Length;start+=buffer.Length/4)
            {
                int bytes=Math.Min(buffer.Length,(offsets.Length-start)*4);
                ReadInto(input,buffer,bytes,token);
                bool visible=false;
                for(int pos=0;pos<bytes;pos+=4)
                {
                    uint id=BitConverter.ToUInt32(buffer,pos);
                    if(id>cells)throw new InvalidDataException("Invalid role cell index.");
                    offsets[start+pos/4]=((int)id-1)*Size;
                    visible|=id!=0;
                    if((pos/4+1)%CellsPerTile==0)
                    {
                        if(!visible)throw new InvalidDataException("Empty role tile.");
                        visible=false;
                    }
                }
            }
            indices=Read(input,frames*frameBytes,token);
            for(int start=0;start<indices.Length;start+=frameBytes)
            {
                token.ThrowIfCancellationRequested();
                bool visible=false;
                for(int pos=start;pos<start+frameBytes;pos+=2)
                {
                    int id=Id(pos);
                    if(id>count)throw new InvalidDataException("Invalid role tile index.");
                    visible|=id!=0;
                }
                if(!visible)throw new InvalidDataException("Empty role tile frame.");
            }
        }

        private int Id(int pos)=>indices[pos]|(indices[pos+1]<<8);
        private static byte[] Read(BinaryReader input,int length,CancellationToken token)
        {
            var result=new byte[length];
            ReadInto(input,result,length,token);
            return result;
        }
        private static void ReadInto(BinaryReader input,byte[] result,int length,CancellationToken token)
        {
            for(int pos=0;pos<length;)
            {
                token.ThrowIfCancellationRequested();
                int n=input.Read(result,pos,Math.Min(length-pos,65536));
                if(n==0)throw new EndOfStreamException("Truncated role tiles.");
                pos+=n;
            }
        }

        internal void Draw(int frame,byte[] pixels)
        {
            int pos=frame*frameBytes;
            for(int y=0;y<rows;y++)
            for(int x=0;x<columns;x++,pos+=2)
            {
                int id=Id(pos);
                if(id==0)continue;
                int cell=(id-1)*CellsPerTile,origin=y*Side*stride+x*Side*4;
                for(int dy=0;dy<Side;dy+=Cell)
                for(int dx=0;dx<Side;dx+=Cell,cell++)
                {
                    int source=offsets[cell];
                    if(source<0)continue;
                    int target=origin+dy*stride+dx*4;
                    for(int row=0;row<Cell;row++,source+=Line,target+=stride)
                        Buffer.BlockCopy(atlas,source,pixels,target,Line);
                }
            }
        }
    }
}

internal sealed class RoleBuffPlayback
{
    internal double Progress {get;private set;}
    internal bool Active {get;private set;}
    internal void Snap(bool active){Active=active;Progress=active?1:0;}
    // A static pose has already shown the destination. Returning to idle
    // must not send it back through intermediate fragments a second time.
    internal bool ShowPose(){Snap(Active);return Active;}
    internal void Advance(bool active,double elapsed,double enter,double exit)
    {
        Active=active;
        Progress=Math.Clamp(Progress+Math.Max(0,elapsed)*(active?1/enter:-1/exit),0,1);
    }
    internal int Step(int steps)=>(int)Math.Round(Progress*steps,MidpointRounding.AwayFromZero);
}
