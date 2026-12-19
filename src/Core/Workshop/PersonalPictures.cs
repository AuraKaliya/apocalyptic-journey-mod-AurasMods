using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Workshop;

// The library is private to the local profile. Its index is the commit point. No personal
// path is a game address, published content or transferable network identity.
internal sealed class PersonalPictureStore
{
    internal const string Prefix="personal:";
    private readonly string root;
    private readonly Action<string> log;
    internal long Revision {get;private set;}
    internal event Action? Changed;
    internal PersonalPictureStore(string root,Action<string> log){this.root=root;this.log=log;}
    internal sealed class Entry
    {
        public string Id="",Title="",Subject="",Digest="",Revision="";
        public PictureUse Use;
        public Dictionary<string,string[]> Actions=new();
        public double Seconds=.2;
        internal PersonalPicture Snapshot(bool available)=>new(Id,Title,Subject,Use,Revision,available,Actions.Count);
        internal bool Fits(PresentationSlot slot,string subject)=>slot switch
        {
            PresentationSlot.CardArtwork=>Use==PictureUse.Illustration,
            PresentationSlot.CardFrame=>VisualScope.IsPaper(subject)?Use==PictureUse.Paper:Use==PictureUse.Frame,
            PresentationSlot.RoleSkin=>Use==PictureUse.Portrait&&Subject==subject,
            _=>false
        };
        internal RoleAnimationTrack[] Tracks()=>Actions.Select(pair=>new RoleAnimationTrack(pair.Key,Seconds,pair.Key=="Idle",true,
            pair.Value.Select(hash=>new PublishedResourceRef(new ResourceId(new ProviderId("Personal"),"Frame"+hash.Substring(0,24)),new Version(1,0,0),hash)))).ToArray();
    }
    private string Folder(string player)
    {
        // Retain the full profile digest while leaving room for file names under Unity Mono on Windows.
        var key=AtomicFileStore.Key(player);
        var bytes=Enumerable.Range(0,key.Length/2).Select(i=>Convert.ToByte(key.Substring(2*i,2),16)).ToArray();
        return AtomicFileStore.Resolve(root,Convert.ToBase64String(bytes).TrimEnd('=').Replace('/','_').Replace('+','-'));
    }
    internal string FileFor(string player,string hash)
    {
        if(hash.Length!=64||!hash.All(Uri.IsHexDigit))throw new InvalidDataException("图片摘要损坏。");
        return AtomicFileStore.Resolve(Folder(player),hash+".png");
    }
    private string Index(string player)=>AtomicFileStore.Resolve(Folder(player),"Library.json");
    private string loaded="";
    private Entry[] items=Array.Empty<Entry>();
    internal IEnumerable<Entry> List(string player)
    {
        if(loaded!=player)
        {
            string file=Index(player);
            if(!File.Exists(file)){items=Array.Empty<Entry>();loaded=player;}
            else try
            {
                var next=JsonConvert.DeserializeObject<Entry[]>(File.ReadAllText(file));
                if(next==null||next.Any(x=>x==null||x.Id==null||!x.Id.StartsWith(Prefix,StringComparison.Ordinal)||x.Title==null||
                    x.Actions==null||!Valid(x.Digest)||x.Actions.Values.Any(a=>a==null||a.Length<1||a.Length>128||!a.All(Valid)))||
                    next.GroupBy(x=>x.Id).Any(g=>g.Count()>1))throw new InvalidDataException();
                items=next;loaded=player;
            }
            catch(Exception e)
            {
                Diag.For(log,"picture.index")?.Write(("reason",e.GetBaseException().Message));
                return Array.Empty<Entry>();
            }
        }
        return items;
        static bool Valid(string hash)=>hash!=null&&hash.Length==64&&hash.All(Uri.IsHexDigit);
    }
    private readonly Dictionary<string,(long Size,long Time)> verified=new();
    internal bool Available(string player,Entry entry)
    {
        foreach(string hash in entry.Actions.Values.SelectMany(x=>x).Prepend(entry.Digest).Distinct())
        {
            try
            {
                var info=new FileInfo(FileFor(player,hash));
                if(!info.Exists||(info.Attributes&FileAttributes.ReparsePoint)!=0)return false;
                var stamp=(info.Length,info.LastWriteTimeUtc.Ticks);
                if(verified.TryGetValue(info.FullName,out var past)&&past==stamp)continue;
                if(AtomicFileStore.Fingerprint(info.FullName)!=hash)return false;
                verified[info.FullName]=stamp;
            }
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
        }
        return true;
    }
    internal Result<Unit> Replace(string player,PersonalPicture? original,Entry? next,Dictionary<string,byte[]> files)
    {
        Directory.CreateDirectory(Folder(player));
        using var writer=File.Open(AtomicFileStore.Resolve(Folder(player),"Library.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        loaded="";var list=List(player).ToList();
        if(loaded!=player)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"个人素材目录损坏，原文件已保留。");
        if(original!=null&&list.RemoveAll(x=>x.Id==original.Id&&x.Revision==original.Revision)!=1)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该素材已更新，请刷新后重试。");
        if(next!=null)list.Add(next);
        foreach(var pair in files)
        {
            string path=FileFor(player,pair.Key);
            if(!File.Exists(path)||AtomicFileStore.Fingerprint(path)!=pair.Key)AtomicFileStore.Write(path,pair.Value);
        }
        AtomicFileStore.Write(Index(player),AtomicFileStore.Utf8(JsonConvert.SerializeObject(list)));
        items=list.ToArray();Revision++;Changed?.Invoke();
        return Result<Unit>.Success(Unit.Value);
    }
}

internal sealed partial class WorkshopService
{
    private sealed partial class Api:IPersonalPictures
    {
        public Result<IReadOnlyList<PersonalPicture>> Pictures()=>Run(false,()=>{
            var store=owner.catalog.Pictures!;var player=access.LocalPlayer.Id;
            return Result<IReadOnlyList<PersonalPicture>>.Success(store.List(player).Select(x=>x.Snapshot(store.Available(player,x))).ToArray());
        });
        public Result<Unit> RemovePicture(PersonalPicture shown)=>Run(true,()=>owner.catalog.Pictures!.Replace(access.LocalPlayer.Id,shown,null,new()));
        public Result<IDisposable> ChoosePicture(PictureUse use,string subject,Action<Result<IPictureImport>> done)=>
            Pick("选择图片或角色动作包",use==PictureUse.Portrait?"PNG / skin.json\0*.png;skin.json\0\0":"PNG\0*.png\0\0",
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),()=>!Enum.IsDefined(typeof(PictureUse),use)||use==PictureUse.Portrait&&
                (string.IsNullOrWhiteSpace(subject)||subject=="*")?Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请选择具体角色形态。"):Result<Unit>.Success(Unit.Value),
                path=>PictureImport.Read(this,path,use,subject),done);

        private sealed class PictureImport:IPictureImport
        {
            private readonly Api api;
            private readonly OwnerRef player;
            private readonly PersonalPictureStore.Entry entry;
            private Texture2D? source,cut;
            private readonly Dictionary<string,byte[]> bytes=new();
            public ViewBitmap Preview {get;private set;}=null!;
            public int Actions=>entry.Actions.Count;
            private PictureImport(Api api,PictureUse use,string subject)
            {
                this.api=api;player=api.access.LocalPlayer;
                entry=new PersonalPictureStore.Entry{Use=use,Subject=subject};
            }
            internal static Result<IPictureImport> Read(Api api,string path,PictureUse use,string subject)
            {
                var draft=new PictureImport(api,use,subject);
                try
                {
                    string root=Path.GetDirectoryName(path)!;long total=0,decoded=0;int count=0;
                    var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    Texture2D Decode(string file,bool frame)
                    {
                        var info=new FileInfo(file);
                        if(++count>513||info.Length>16*1024*1024||(total+=info.Length)>64*1024*1024||
                            (info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("文件过大或来源不可用。");
                        byte[] data=File.ReadAllBytes(file);
                        var (w,h)=ReferenceImage.Dimensions(data);
                        if((decoded+=(long)w*h)>16*1024*1024)throw new InvalidDataException("立绘与动作包合计不得超过 1600 万像素。");
                        if(data.Length<24||data[0]!=137||w<1||h<1||w>4096||h>4096||frame&&(w>1024||h>1024))
                            throw new InvalidDataException("请使用符合尺寸限制的 PNG。");
                        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                        if(!ImageConversion.LoadImage(texture,data)||texture.width!=w||texture.height!=h){Object.Destroy(texture);throw new InvalidDataException("无法读取图片。");}
                        return texture;
                    }
                    string FileName(string? name)
                    {
                        if(string.IsNullOrEmpty(name)||Path.GetFileName(name)!=name||name!.Contains(':')||!name.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("动作包仅接受同目录 PNG。");
                        return AtomicFileStore.Resolve(root,name);
                    }
                    if(use==PictureUse.Portrait&&Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))
                    {
                        if(new FileInfo(path).Length>128*1024)throw new InvalidDataException("动作清单过大。");
                        var spec=JObject.Parse(File.ReadAllText(path));
                        draft.entry.Seconds=(double?)spec["frameMs"]/1000??.2;
                        if(!(draft.entry.Seconds>=.025&&draft.entry.Seconds<=10))throw new InvalidDataException("请检查帧时长。");
                        draft.source=Decode(FileName((string?)spec["portrait"]),false);
                        foreach(var state in new[]{"Idle","Attack","Hit","Skill","Special","Special1","Special2","Defend"})
                        {
                            if(spec["actions"]?[state] is not JArray frames||frames.Count is <1 or >128)
                                throw new InvalidDataException("缺少有效动作帧："+state);
                            draft.entry.Actions[state]=frames.Select(name=>{
                                string file=FileName((string?)name);
                                if(paths.TryGetValue(file,out var prior))return prior;
                                var frame=Decode(file,true);
                                try{var png=frame.EncodeToPNG();var hash=AtomicFileStore.Digest(png);draft.bytes[hash]=png;paths[file]=hash;return hash;}
                                finally{Object.Destroy(frame);}
                            }).ToArray();
                        }
                    }
                    else draft.source=Decode(path,false);
                    draft.Crop(1,0,0);
                    return Result<IPictureImport>.Success(draft);
                }
                catch(Exception e){draft.Dispose();return Result<IPictureImport>.Failure(CoreErrorCode.InvalidInput,"素材读取失败。"+e.GetBaseException().Message);}
            }
            public Result<ViewBitmap> Crop(float zoom,float x,float y)
            {
                if(!source||!api.access.IsActive||!api.access.HasLocalPlayer||!player.Equals(api.access.LocalPlayer))
                    return Result<ViewBitmap>.Failure(CoreErrorCode.StaleRevision,"预览已关闭。");
                zoom=Mathf.Clamp(zoom,1,5);
                int w=Math.Max(1,(int)(source!.width/zoom)),h=Math.Max(1,(int)(source.height/zoom));
                int left=Mathf.RoundToInt((source.width-w)*Mathf.Clamp01(x*.5f+.5f)),bottom=Mathf.RoundToInt((source.height-h)*Mathf.Clamp01(y*.5f+.5f));
                if(cut)Object.Destroy(cut);
                cut=new Texture2D(w,h,TextureFormat.RGBA32,false);
                var all=source.GetPixels32();
                var pixels=new Color32[w*h];
                for(int line=0;line<h;line++)Array.Copy(all,(bottom+line)*source.width+left,pixels,line*w,w);
                cut.SetPixels32(pixels);cut.Apply();
                var scale=Math.Max(1,Mathf.CeilToInt(Math.Max(w,h)/640f));
                int a=Math.Max(1,w/scale),b=Math.Max(1,h/scale);
                var rgba=new byte[a*b*4];

                for(int i=0;i<a*b;i++)
                {
                    var c=pixels[i%a*scale+i/a*scale*w];int j=4*i;
                    rgba[j]=c.r;rgba[j+1]=c.g;rgba[j+2]=c.b;rgba[j+3]=c.a;
                }
                Preview=new ViewBitmap(a,b,rgba);
                return Result<ViewBitmap>.Success(Preview);
            }
            public Result<PersonalPicture> Save(string title,PersonalPicture? replace=null)=>api.Run(true,()=>{
                if(!cut||!player.Equals(api.access.LocalPlayer)||string.IsNullOrWhiteSpace(title)||title.Length>48||
                    replace!=null&&(replace.Use!=entry.Use||replace.Subject!=entry.Subject))
                    return Result<PersonalPicture>.Failure(CoreErrorCode.InvalidInput,"请检查角色、用途与素材名称。");
                var png=cut!.EncodeToPNG();entry.Digest=AtomicFileStore.Digest(png);bytes[entry.Digest]=png;
                entry.Id=replace?.Id??PersonalPictureStore.Prefix+Guid.NewGuid().ToString("N");
                entry.Revision=Guid.NewGuid().ToString("N");entry.Title=title.Trim();
                var saved=api.owner.catalog.Pictures!.Replace(player.Id,replace,entry,bytes);
                if(!saved.IsSuccess)return Result<PersonalPicture>.Failure(saved.Error);
                var result=entry.Snapshot(true);Dispose();return Result<PersonalPicture>.Success(result);
            });
            public void Dispose(){if(source)Object.Destroy(source);if(cut)Object.Destroy(cut);source=cut=null;bytes.Clear();}
        }
    }
}
