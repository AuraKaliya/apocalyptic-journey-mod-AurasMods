using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal PublishedSpriteSource? OriginalIcon(string path)=>content.OriginalSprite(path,16*1024*1024);
}

// One original file per batch of matching controls. The UI thread alone may check sites or acquire a
// texture. A retired read can finish on its worker, but has no continuation that could touch a renderer.
internal sealed class OriginalIconReview : IDisposable
{
    private readonly CancellationTokenSource lifetime=new();
    private readonly Func<bool> current;
    private readonly Func<CancellationToken,Task<byte[]>>? read;
    private readonly Action<byte[]?> compare;
    private Task<byte[]>? pending;
    private bool done;
    internal OriginalIconReview(Func<bool> current,Func<CancellationToken,Task<byte[]>>? read,Action<byte[]?> compare)
    {this.current=current;this.read=read;this.compare=compare;}
    internal bool Step()
    {
        if(done)return true;
        if(!current()){Dispose();return true;}
        if(read!=null&&pending==null)
        {
            pending=read(lifetime.Token);
            return false;
        }
        if(pending!=null&&!pending.IsCompleted)return false;
        try
        {
            var result=pending?.GetAwaiter().GetResult();
            if(current())compare(result);
        }
        finally{Dispose();}
        return true;
    }
    public void Dispose()
    {
        if(done)return;
        done=true;lifetime.Cancel();lifetime.Dispose();
        // A failed file check may race cancellation and is no longer observed by the UI.
        if(pending!=null&&!pending.IsCompletedSuccessfully)
            _=pending.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        pending=null;
    }
}

internal sealed partial class NativeMediaSignals
{
    private const string BuffReviewJob="presentation.buff-original";
    private OriginalIconReview? buffReview;
    private void CancelBuffReview()
    {
        FrameWork.Cancel(BuffReviewJob);
        buffReview?.Dispose();buffReview=null;
    }

    // Called only for a pre-existing UI or a preference change. New Init calls own their callback.
    private void DiscoverOpenBuffIcons()
    {
        CancelBuffReview();
        var person=profile;var scope=media.NativeScope();long revision=iconRevision,resources=iconResourceRevision;
        var fight=FightManager.Instance;
        if(fight==null||fight.IsFake||FightUI.IsReset)return;
        var epoch=fight.TempVarsMap;
        bool Current()=>ReferenceEquals(current,this)&&owner.HasLocalPlayer&&profile==person&&owner.LocalPlayer.Id==person&&
            scopes.IsLive(scope)&&media.NativeScope().Equals(scope)&&iconRevision==revision&&media.SceneryResourceRevision==resources&&
            fight!=null&&ReferenceEquals(fight,FightManager.Instance)&&ReferenceEquals(fight.TempVarsMap,epoch)&&!fight.IsFake&&!FightUI.IsReset;
        Queue<List<BuffSite>>? groups=null;
        bool Review()
        {
            if(!Current()){buffReview?.Dispose();buffReview=null;return true;}
            if(groups==null){groups=FindBuffSites();return groups.Count==0;}
            try
            {
                if(buffReview==null)buffReview=CheckBuffGroup(groups.Dequeue());
                if(buffReview!=null&&!buffReview.Step())return false;
            }
            catch(Exception error)
            {
                Diag.For(log,"presentation.icon-original-unavailable")?.Write(("reason",error.GetBaseException()));
            }
            buffReview?.Dispose();buffReview=null;
            return groups.Count==0;
        }
        FrameWork.Enqueue(BuffReviewJob,Review);
    }

    private sealed class BuffSite
    {
        internal string Address="";
        internal Func<bool> Current=null!;
        internal Sprite Visible=null!;
        internal Action Bind=null!;
    }
    private Queue<List<BuffSite>> FindBuffSites()
    {
        var groups=new Dictionary<string,List<BuffSite>>(StringComparer.Ordinal);
        foreach(var item in UnityEngine.Object.FindObjectsByType<BuffItem>(FindObjectsSortMode.None))
        {
            if(item==null||item.buffConfig is not BuffItemConfig config||item.status is not StatusManager status||item.buffBarUI==null||
                !media.HasPresentation(PresentationSlot.BuffIcon,config.BuffId)||
                item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>() is not SpriteRenderer renderer||renderer.sprite==null||
                icons.ContainsKey(renderer.GetInstanceID())||string.IsNullOrWhiteSpace(config.Icon))continue;
            var bar=item.buffBarUI;var visible=renderer.sprite;var address=config.Icon;var id=config.BuffId;
            var epoch=buffSources.GetValue(item,_=>new BuffGeneration());long number=epoch.Number;
            bool Current()=>item!=null&&renderer!=null&&bar!=null&&status!=null&&visible!=null&&item.gameObject.activeInHierarchy&&
                renderer.gameObject.activeInHierarchy&&epoch.Number==number&&renderer.sprite==visible&&!icons.ContainsKey(renderer.GetInstanceID())&&
                ReferenceEquals(renderer,item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>())&&
                ReferenceEquals(item.buffConfig,config)&&ReferenceEquals(item.status,status)&&ReferenceEquals(item.buffBarUI,bar)&&
                config.Icon==address&&config.BuffId==id&&bar.BuffDic.TryGetValue(id,out var enrolled)&&ReferenceEquals(item,enrolled);
            if(!groups.TryGetValue(address,out var group))groups.Add(address,group=new List<BuffSite>());
            group.Add(new BuffSite{Address=address,Visible=visible,Current=Current,Bind=()=>BindBuffSprite(item,config,status,bar,visible)});
        }
        return new Queue<List<BuffSite>>(groups.Values);
    }
    private OriginalIconReview? CheckBuffGroup(List<BuffSite> group)
    {
        string address=group[0].Address;
        bool Current()=>group.Any(site=>site.Current());
        if(!address.StartsWith("Mods/",StringComparison.Ordinal))
            return new OriginalIconReview(Current,null,_=>{
                // Match the host's Addressables/Resources dispatch and require the exact object.
                var native=NativeMediaSource.Sprite(address);
                if(native!=null)foreach(var site in group)
                    if(site.Current()&&site.Visible==native)site.Bind();
            });
        var source=media.OriginalIcon(address);
        if(source==null)return null;
        return new OriginalIconReview(Current,token=>FrameWork.Read(cancel=>{
            cancel.ThrowIfCancellationRequested();
            return source.Read();
        },token),bytes=>{
            using var lease=media.Resources.Texture(source,bytes!,TextureWrapMode.Clamp,readable:true);
            var sample=lease.Value;
            Color32[]? original=null;
            foreach(var site in group)
            {
                if(!site.Current())continue;
                var visible=site.Visible;var texture=visible.texture;
                if(texture==null||!texture.isReadable||visible.rect!=new Rect(0,0,sample.width,sample.height)||
                    texture.width!=sample.width||texture.height!=sample.height)continue;
                original??=sample.GetPixels32();
                if(texture.GetPixels32().SequenceEqual(original)&&site.Current())site.Bind();
            }
        });
    }
}
