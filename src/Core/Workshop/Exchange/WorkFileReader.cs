using System;
using System.Collections.Generic;
using System.IO;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

// Keep the selected file open for both passes. A large or malformed library slot is skipped before
// allocating a JSON string or token tree. Only the compact envelope and one bounded slot are decoded.
internal sealed class WorkFileReader
{
    private const int MaxStructureMarks=300000;
    private readonly Stream source;
    private readonly byte[] buffer=new byte[64*1024];
    private int cursor,length;
    private long offset,marks;
    private int current;
    private readonly Action<int,JToken?,string?> item;
    private readonly int selectedRow;
    internal WorkFileReader(Stream source,Action<int,JToken?,string?> item, int selectedRow)
    {
        this.source=source;this.item=item;this.selectedRow=selectedRow;
        source.Position=0;current=Byte();
        if(current==0xEF){Take(0xEF);Take(0xBB);Take(0xBF);}
    }
    private int Byte()
    {
        if(cursor==length)
        {
            length=source.Read(buffer,0,buffer.Length);cursor=0;
            if(length==0)return -1;
        }
        return buffer[cursor++];
    }
    private int Next(){int ch=current;current=Byte();offset++;return ch;}
    private static bool White(int value)=>value is ' ' or '\n' or '\r' or '\t';
    private static bool Structural(int value)=>value is '[' or ']' or '{' or '}' or ':' or ',';
    private void Space(){while(White(current))Next();}
    private void Take(int expected)
    {
        if(current!=expected)throw new InvalidDataException("作品文件在字节 "+offset+" 处的结构损坏。");
        Next();
    }
    internal JObject Read()
    {
        Space();long start=offset;var header=Header(true);
        Space();if(current!=-1)throw new InvalidDataException("作品文件末尾包含额外数据。");
        if(header["Items"]!=null||header["data"]!=null)return header;
        if(source.Length>WorkshopExchangeFiles.SingleLimit||marks>MaxStructureMarks)
            throw new InvalidDataException("单个作品超过 12 MiB 或原图容量。");
        return Decode(start,(int)(source.Length-start)) as JObject??throw new InvalidDataException("作品必须为对象。");
    }
    private JObject Header(bool outer)
    {
        var header=new JObject();
        var keys=new HashSet<string>(StringComparer.Ordinal);
        Take('{');Space();
        if(current=='}'){Next();return header;}
        while(true)
        {
            if(current!='"'||keys.Count>=64)throw new InvalidDataException("旧作品外层字段无效或过多。");
            var name=Value(512,out _);
            if(name?.Type!=JTokenType.String||!keys.Add(name.Value<string>()!))throw new InvalidDataException("作品文件的外层字段重复或过长。");
            string key=name.Value<string>()!;
            Space();Take(':');Space();
            if(key=="Items")header[key]=Items();
            else if(outer&&key=="data")header[key]=Header(false);
            else if(key is "schemaVersion" or "revision" or "updatedBy" or "updatedUtc" or "authorityId" or "SchemaVersion")
                header[key]=Value(1024,out _)??throw new InvalidDataException("作品库信封字段过长 "+key);
            else Value(0,out _);
            Space();
            if(current=='}'){Next();return header;}
            Take(',');Space();
        }
    }
    private int Items()
    {
        Take('[');Space();int index=0;
        if(current==']'){Next();return index;}
        while(true)
        {
            if(index>=128)throw new InvalidDataException("旧设计稿库超过 128 项。");
            // Import rechecks the entire file digest before this pass. Decode only the requested row.
            int limit = selectedRow < 0 || selectedRow == index ? WorkshopExchangeFiles.SingleLimit : 0;
            var row = Value(limit, out var error);
            item(index++,row,error);
            Space();if(current==']'){Next();return index;}
            Take(',');Space();
        }
    }
    private JToken? Value(int limit,out string? issue)
    {
        issue=null;long start=offset,initialMarks=marks,compact=0;
        bool quoted=false,escape=false,deep=false,space=false,split=false;int depth=0,previous=-1;
        while(current!=-1)
        {
            if(!quoted&&depth==0&&(White(current)||current is ',' or ':' or ']' or '}'))break;
            int ch=Next();
            if(quoted||!White(ch))compact++;
            if(quoted)
            {
                if(escape)escape=false;
                else if(ch=='\\')escape=true;
                else if(ch=='"')quoted=false;
                continue;
            }
            if(White(ch)){space=true;continue;}
            if(space&&!Structural(previous)&&!Structural(ch))split=true;
            previous=ch;space=false;
            switch(ch)
            {
                case '"':quoted=true;break;
                case '{': case '[':marks++;if(++depth>80)deep=true;break;
                case '}': case ']':depth--;break;
                case ',': case ':':marks++;break;
            }
        }
        if(quoted||depth!=0||start==offset)throw new InvalidDataException("作品条目边界不完整。");
        if(limit==0)return null;
        if(split){issue="条目包含被空白分割的 JSON 值。";return null;}
        if(compact>limit||deep||marks-initialMarks>MaxStructureMarks)
        {issue="单个作品超过原 12 MiB、嵌套层数或节点结构容量。";return null;}
        try{return Decode(start,(int)compact,offset-start);}
        catch(Exception e)when(e is JsonException or FormatException or ArgumentException or InvalidDataException or OverflowException)
        {issue=e.GetBaseException().Message;return null;}
    }
    private JToken Decode(long start,int count,long? length=null)
    {
        var bytes=new byte[count];long position=source.Position;
        try
        {
            source.Position=start;
            if(length!=null&&length>count)ReadIndented(bytes,length.Value);
            else
            {
                int filled=0;
                while(filled<count)
                {
                    int n=source.Read(bytes,filled,count-filled);
                    if(n==0)throw new EndOfStreamException("原文件在读取时提前结束。");
                    filled+=n;
                }
            }
        }
        finally{source.Position=position;}
        using var chars=new StringReader(AtomicFileStore.ReadUtf8(bytes));
        using var json=new JsonTextReader(chars){MaxDepth=80,DateParseHandling=DateParseHandling.None};
        var value=JToken.ReadFrom(json,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        if(json.Read())throw new InvalidDataException("作品条目后含其他数据。");
        return value;
    }
    // The original library was written indented. Its per-document policy counts compact JSON bytes.
    private void ReadIndented(byte[] bytes,long remaining)
    {
        var block=new byte[16*1024];int used=0;bool quoted=false,escape=false;
        while(remaining>0)
        {
            int n=source.Read(block,0,(int)Math.Min(remaining,block.Length));
            if(n==0)throw new EndOfStreamException("缩进作品提前结束。");
            remaining-=n;
            for(int i=0;i<n;i++)
            {
                byte b=block[i];
                if(!quoted&&White(b))continue;
                if(used==bytes.Length)throw new InvalidDataException("原文件的条目已变化。");
                bytes[used++]=b;
                if(escape)escape=false;
                else if(quoted&&b=='\\')escape=true;
                else if(b=='"')quoted=!quoted;
            }
        }
        if(used!=bytes.Length)throw new InvalidDataException("原文件的条目长度已变化。");
    }
}
