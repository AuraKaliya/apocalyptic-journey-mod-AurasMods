using System;
using System.IO;
using System.Text;

namespace Aura.Core.Replay.LegacyV17.Movies;

// The original two producers generated self-contained ISO BMFF files. Never follow a media track into another file or URL.
internal static class V17MovieBox
{
    private readonly struct Box
    {
        internal readonly string Type;
        internal readonly long Content,End;
        internal Box(string type,long content,long end){Type=type;Content=content;End=end;}
    }
    private static uint Big32(BinaryReader input)
    {
        uint value=0;
        for(int i=0;i<4;i++)value=(value<<8)|input.ReadByte();
        return value;
    }
    private static Box Read(BinaryReader input,long end)
    {
        long start=input.BaseStream.Position;
        if(end-start<8)throw new InvalidDataException("旧录像的 MP4 块头不完整。");
        ulong length=Big32(input);
        string name=Encoding.ASCII.GetString(input.ReadBytes(4));
        if(length==1)
        {
            if(end-start<16)throw new InvalidDataException("旧录像的长块头不完整。");
            length=((ulong)Big32(input)<<32)|Big32(input);
        }
        long content=input.BaseStream.Position;
        if(length==0)length=(ulong)(end-start);
        if(length>(ulong)(end-start)||length<(ulong)(content-start))throw new InvalidDataException("旧录像的容器块越界。");
        return new Box(name,content,start+(long)length);
    }
    internal static void Check(Stream file)
    {
        file.Position=0;using var input=new BinaryReader(file,Encoding.UTF8,true);
        bool ftyp=false,data=false;int movies=0,tracks=0,localTracks=0;
        void Visit(long end,string parent,int depth)
        {
            while(file.Position<end)
            {
                V17ReadCancellation.Check();
                var box=Read(input,end);
                switch(parent+"/"+box.Type)
                {
                    case "/ftyp": ftyp=true;break;
                    case "/mdat": data|=box.End>box.Content;break;
                    case "/moov":movies++;Visit(box.End,"moov",depth+1);break;
                    case "moov/trak":
                        tracks++;int before=localTracks;Visit(box.End,"trak",depth+1);
                        if(localTracks!=before+1)throw new InvalidDataException("旧录像有无法确认本地数据来源的轨道。");
                        break;
                    case "trak/mdia":Visit(box.End,"mdia",depth+1);break;
                    case "mdia/minf":Visit(box.End,"minf",depth+1);break;
                    case "minf/dinf":Visit(box.End,"dinf",depth+1);break;
                    case "dinf/dref":
                        if(box.End-file.Position<8||Big32(input)!=0)throw new InvalidDataException("不支持原录像轨道的数据引用版本。");
                        uint entries=Big32(input);
                        if(entries==0||entries>(ulong)(box.End-file.Position)/12)throw new InvalidDataException("原录像的轨道来源数无效。");
                        for(uint i=0;i<entries;i++)
                        {
                            var item=Read(input,box.End);
                            if(item.Type!="url "||item.End-item.Content!=4||Big32(input)!=1)
                                throw new InvalidDataException("原录像引用了一份外部媒体。");
                        }
                        if(file.Position!=box.End)throw new InvalidDataException("原录像的轨道来源表不完整。");
                        localTracks++;break;
                    case "moov/rmra":case "/moof":case "moov/mvex":
                        throw new InvalidDataException("原录像使用了当前解码器未确认的分段或外部引用。");
                }
                file.Position=box.End;
            }
        }
        Visit(file.Length,"",0);
        if(!ftyp||!data||movies!=1||tracks==0||localTracks!=tracks)throw new InvalidDataException("原录像缺少可核对的自包含视频结构。");
    }
}
