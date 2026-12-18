using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal IEnumerable<string> ModeCoverSubjects()=>definitions.Values
        .Where(d=>d.Spec.Slot==PresentationSlot.ModeCover&&d.Spec.Subject!="*").Select(d=>d.Spec.Subject);
}

internal sealed partial class NativeMediaSignals
{
    private readonly GUI.ModeCards modeCards;
    private readonly Dictionary<string,ModeCover> modeCovers=new(StringComparer.Ordinal);
    private long menuRevision=-1;
    private sealed class ModeCover
    {
        internal readonly string Lease="mode-cover/"+Guid.NewGuid().ToString("N");
        internal readonly string Signature;
        internal Sprite? Normal,Highlight;
        internal ModeCover(string signature){Signature=signature;}
    }

    // Artwork is owned by the menu profile. The selection UI can be recreated without releasing it.
    private void RefreshModeCovers(bool changed)
    {
        if(!owner.HasLocalPlayer||!changed&&menuRevision==modeCards.Revision)return;
        if(scopes.HasKind(ScopeKind.Adventure)||scopes.HasKind(ScopeKind.Battle))
        {
            if(menuRevision!=-1)ReleaseModeCovers();
            menuRevision=modeCards.Revision;
            return;
        }
        var scope=media.NativeScope();
        menuRevision=modeCards.Revision;
        modeCards.AttachCover=AttachModeCover;
        var subjects=new HashSet<string>(media.ModeCoverSubjects(),StringComparer.Ordinal);
        foreach(var card in modeCards.Items)subjects.Add(card.Subject);
        foreach(var stale in modeCovers.Keys.Where(id=>!subjects.Contains(id)).ToArray())ReleaseModeCover(stale);
        foreach(var subject in subjects)
        {
            if(!changed&&modeCovers.ContainsKey(subject))continue;
            var normal=media.PersonalAssets(scope,PresentationSlot.ModeCover,subject);
            var focus=media.PersonalAssets(scope,PresentationSlot.ModeHighlight,subject);
            long revision=media.SceneryResourceRevision;
            string signature=scope.InstanceId+"/"+scope.Generation+"/"+revision+"/"+string.Join("\n",normal.Select(media.ScenerySignature))
                +"\nfocus\n"+string.Join("\n",focus.Select(media.ScenerySignature));
            if(modeCovers.TryGetValue(subject,out var previous))
            {
                if(previous.Signature==signature)continue;
                ReleaseModeCover(subject);
            }
            if(normal.Length==0)continue;
            var state=new ModeCover(signature);
            modeCovers.Add(subject,state);
            bool Live()=>modeCovers.TryGetValue(subject,out var current)&&current==state&&scopes.IsLive(scope)&&
                revision==media.SceneryResourceRevision&&owner.HasLocalPlayer&&owner.LocalPlayer.Id==profile;
            void Load(MediaService.Asset[] assets,int index,bool highlighted)
            {
                if(index>=assets.Length||!Live())return;
                var asset=assets[index];
                player.Probe(asset,state.Lease,ok=>{
                    if(!Live())return;
                    if(!ok||player.SpriteFor(asset) is not Sprite sprite){Load(assets,index+1,highlighted);return;}
                    if(highlighted)state.Highlight=sprite;else state.Normal=sprite;
                    foreach(var card in modeCards.Items)if(card.Subject==subject)AttachModeCover(card);
                    if(!highlighted&&focus.Length!=0)
                        FrameWork.Enqueue(state.Lease+"/focus",()=>{Load(focus,0,true);return true;},Live,FramePriority.Interaction);
                });
            }
            FrameWork.Enqueue(state.Lease,()=>{Load(normal,0,false);return true;},Live,FramePriority.Visible);
        }
    }
    private void AttachModeCover(GUI.ModeCards.Card card)
    {
        if(card.Button!=null&&owner.HasLocalPlayer&&owner.LocalPlayer.Id==profile&&
           modeCovers.TryGetValue(card.Subject,out var cache)&&cache.Normal!=null)card.SetCover(cache.Normal,cache.Highlight);
    }
    private void ReleaseModeCover(string id)
    {
        var state=modeCovers[id];modeCovers.Remove(id);
        FrameWork.Cancel(state.Lease);FrameWork.Cancel(state.Lease+"/focus");
        foreach(var card in modeCards.Items)if(card.Subject==id)card.Clear();
        player.Stop(state.Lease);
    }
    private void ReleaseModeCovers()
    {
        modeCards.AttachCover=null;menuRevision=-1;
        foreach(var id in modeCovers.Keys.ToArray())ReleaseModeCover(id);
    }
}
