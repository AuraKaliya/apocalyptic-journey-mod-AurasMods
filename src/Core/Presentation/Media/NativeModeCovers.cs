using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private readonly GUI.ModeCards modeCards;
    private readonly HashSet<GUI.ModeCards.Card> modeCovers=new();
    private void RefreshModeCovers(bool changed)
    {
        foreach(var state in modeCovers.ToArray())
            if(changed||state.Button==null||!state.Button.isActiveAndEnabled)
            {ReleaseModeCover(state);modeCovers.Remove(state);}
        if(!owner.HasLocalPlayer)return;
        foreach(var card in modeCards.Items)
        {
            if(card.Button==null||!card.Button.isActiveAndEnabled||modeCovers.Contains(card)||
                !media.DeclaredSubject(PresentationSlot.ModeCover,card.Subject))continue;
            card.Lease="mode-cover/"+Guid.NewGuid().ToString("N");
            modeCovers.Add(card);BindModeCover(card);
        }
    }
    private void BindModeCover(GUI.ModeCards.Card state)
    {
        var scope=media.NativeScope();string lease=state.Lease;
        void Load(PresentationSlot slot,Action<Sprite?> result)
        {
            var assets=media.PersonalAssets(scope,slot,state.Subject);
            void Next(int index)
            {
                if(state.Lease!=lease||state.Button==null||!state.Button.isActiveAndEnabled||!scopes.IsLive(scope))return;
                if(index==assets.Length){result(null);return;}
                var asset=assets[index];player.Probe(asset,lease,ok=>{
                    if(state.Lease!=lease||state.Button==null||!state.Button.isActiveAndEnabled||!scopes.IsLive(scope))return;
                    if(ok&&player.SpriteFor(asset) is Sprite sprite)result(sprite);else Next(index+1);
                });
            }
            Next(0);
        }
        Load(PresentationSlot.ModeCover,normal=>{
            if(normal==null)return;
            state.SetCover(normal,null);
            Load(PresentationSlot.ModeHighlight,highlight=>state.SetCover(normal,highlight));
        });
    }
    private void ReleaseModeCover(GUI.ModeCards.Card state)
    {
        string lease=state.Lease;state.Lease="";state.Clear();player.Stop(lease);
    }
    private void ReleaseModeCovers(){foreach(var state in modeCovers)ReleaseModeCover(state);modeCovers.Clear();}
}
