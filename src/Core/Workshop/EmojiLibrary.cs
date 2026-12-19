using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api:IEmojiLibrary
    {
        public Result<Unit> ArrangeFavorites(IReadOnlyList<PublishedResourceRef> before,int index,int destination,
            PublishedResourceRef? replacement=null)=>Run(true,()=>
        {
            if(!access.HasLocalPlayer||before==null||index<0||index>=before.Count||destination<0||destination>=before.Count)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"收藏位置无效。");
            var opened=owner.files.Open(WorkshopFiles.Index,"library",true);
            if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using var library=opened.Value;
            if(library.Data["favorites"] is not JObject rows||!rows.Properties().Select(x=>WorkFormat.Reference(x.Value)).SequenceEqual(before))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"收藏已变化，请重新选择。");
            var list=before.ToList();var selected=list[index];list.RemoveAt(index);
            if(replacement is {} next)
            {
                if(!selected.Id.Equals(next.Id)||list.Contains(next)||owner.Read(next) is not {IsSuccess:true,Value.Release.Kind:WorkKind.PixelEmoji})
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请选择同一作品的有效新版本。");
                selected=next;
            }
            list.Insert(destination,selected);
            library.Data["favorites"]=new JObject(list.Select(row=>new JProperty(row.ToString(),WorkFormat.Reference(row))));
            var write=owner.files.Commit("ArrangeEmoji",library);
            if(write.IsSuccess)owner.presenter?.InvalidateTiles();
            return write;
        });
        public Result<IDisposable> ChooseEmoji(Action<Result<PixelArt>> preview)=>
            Pick("打开像素表情","PNG / frames.json\0*.png;frames.json\0\0",Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                ()=>access.HasLocalPlayer?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先选择档案。"),
                ImportEmoji,preview);
    }
    internal static Result<PixelArt> ImportEmoji(string path)
    {
        try
        {
            var art=new PixelArt();
            bool manifest=Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase);
            if(manifest&&new FileInfo(path).Length>65536)throw new InvalidDataException("帧清单过大。");
            var source=manifest?JObject.Parse(File.ReadAllText(path)):null;
            var frames=source!=null?source["frames"] as JArray:new JArray(new JObject{["file"]=Path.GetFileName(path)});
            if(frames==null||frames.Count is <1 or >24)throw new InvalidDataException("需要 1 至 24 帧。");
            art.PlayOnce=(bool?)source?["playOnce"]??false;
            foreach(var frame in frames)
            {
                string name=(string?)frame["file"]??"";
                int ms=(int?)frame["durationMs"]??150;
                if(!name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||name!=Path.GetFileName(name)||name.Contains(':')||ms is <40 or >5000)
                    throw new InvalidDataException("帧必须是同目录 PNG，时长范围为 40 至 5000 毫秒。");
                var file=AtomicFileStore.Resolve(Path.GetDirectoryName(path)!,name);
                var info=new FileInfo(file);
                if(!info.Exists||info.Length is <24 or >1048576||(info.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("文件缺失或超过 1 MB。");
                byte[] png=File.ReadAllBytes(file);var (w,h)=ReferenceImage.Dimensions(png);
                if(png[0]!=137||w is <1 or >64||h is <1 or >64||art.Width>0&&(art.Width!=w||art.Height!=h)||
                    (int?)source?["width"] is int sw&&sw!=w||(int?)source?["height"] is int sh&&sh!=h||
                    (string?)frame["sha256"] is string expected&&!string.Equals(expected,AtomicFileStore.Digest(png),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("尺寸不一致、文件已变化或超过 64 × 64。");
                var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                try
                {
                    if(!ImageConversion.LoadImage(texture,png)||texture.width!=w||texture.height!=h)throw new InvalidDataException("图片无法解码。");
                    var colors=texture.GetPixels32();var rgba=new byte[w*h*4];
                    for(int i=0;i<colors.Length;i++)
                    {
                        var color=colors[(h-1-i/w)*w+i%w];
                        rgba[i*4]=color.r;rgba[i*4+1]=color.g;rgba[i*4+2]=color.b;rgba[i*4+3]=color.a;
                    }
                    art.Width=w;art.Height=h;art.Frames.Add(new PixelFrame{DurationMs=ms,Rgba=rgba});
                }
                finally{UnityEngine.Object.Destroy(texture);}
            }
            return Result<PixelArt>.Success(art);
        }
        catch(Exception ex){return Result<PixelArt>.Failure(CoreErrorCode.InvalidInput,"导入失败。"+ex.GetBaseException().Message);}
    }
}
