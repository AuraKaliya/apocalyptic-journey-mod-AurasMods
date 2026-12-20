#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;
using static Aura.Core.Api.GUI.PanelSheet;

namespace Aura.Core.Presentation
{
    // A release belongs to the item under the pointer at drag start, never its replacement.
    internal sealed class PanelDrop:MonoBehaviour,IBeginDragHandler,IDragHandler,IEndDragHandler,IDropHandler
    {
        PanelSurface? owner;
        Action<string,string>? change;
        string group="",key="";
        bool held;
        internal void Cancel(){change=null;held=false;}
        internal void Bind(PanelSurface panel,Part part,Action<string,string> apply)
        {owner=panel;group=part.ReturnPath;key=part.Key;change=apply;held=false;}
        public void OnBeginDrag(PointerEventData data)
        {
            held=data.button==PointerEventData.InputButton.Left&&change!=null&&GetComponent<Button>().IsInteractable();
            if(held)data.eligibleForClick=false;
        }
        public void OnDrag(PointerEventData data){}
        public void OnEndDrag(PointerEventData data)=>held=false;
        void OnDisable()=>held=false;
        public void OnDrop(PointerEventData data)
        {
            var from=data.pointerDrag?.GetComponent<PanelDrop>();
            if(from==null||from==this||!from.held||from.owner!=owner||from.group!=group||!GetComponent<Button>().IsInteractable())return;
            from.held=false;
            change?.Invoke(key,from.key);
        }
    }

    public sealed partial class PanelSurface
    {
        readonly List<(CanvasGroup Card,float Delay)> reveals=new();
        Image? flash;
        Button? acknowledge;
        float startTime,flashTime;
        string sequence="",moviePath="";
        VideoPlayer? player;
        RawImage? screen;
        RenderTexture? target;
        bool finished;
        Func<bool>? complete;

        void BindEffects(IReadOnlyList<Part> parts,Func<string,string?>? resolve,Func<string,bool>? done)
        {
            reveals.Clear();flash=null;acknowledge=null;
            string next="";
            Part? movie=null;
            foreach(var p in parts)
            {
                if(p.Type==Kind.Reveal)
                {
                    next=p.Key;
                    reveals.Add((At(p.Path).GetComponent<CanvasGroup>(),p.X*.001f));
                }
                if(p.Type==Kind.Flash)
                {
                    next=p.Key;
                    flash=At(p.Path).GetComponent<Image>();flashTime=Mathf.Max(.001f,p.X*.001f);
                    acknowledge=At(p.ReturnPath).GetComponent<Button>();
                }
                if(p.Type==Kind.Movie){next=p.Key;movie=p;}
            }
            var file=movie.HasValue?resolve?.Invoke(movie.Value.Value)??"":"";
            if(next!=sequence||file!=moviePath)
            {
                ReleasePlayback();
                sequence=next;moviePath=file;startTime=Time.unscaledTime;
                if(movie is {} clip)StartMovie(At(clip.Path).GetComponent<RawImage>(),file);
            }
            if(movie is {} part&&done!=null)complete=()=>done(part.ReturnPath);
            if(flash!=null)flash.enabled=true;
            if(flash!=null||reveals.Count!=0)TickEffects();
        }
        void StartMovie(RawImage surface,string file)
        {
            screen=surface;surface.enabled=false;
            if(!File.Exists(file)||!file.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)){finished=true;return;}
            try
            {
                target=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGB32);
                if(!target.Create()){finished=true;return;}
                surface.texture=target;
                player=surface.gameObject.AddComponent<VideoPlayer>();
                player.playOnAwake=false;player.source=VideoSource.Url;player.url=new Uri(file).AbsoluteUri;
                player.isLooping=false;player.skipOnDrop=true;player.waitForFirstFrame=true;
                player.renderMode=VideoRenderMode.RenderTexture;player.targetTexture=target;
                player.aspectRatio=VideoAspectRatio.FitInside;
                player.audioOutputMode=Application.isBatchMode?VideoAudioOutputMode.None:VideoAudioOutputMode.Direct;
                player.prepareCompleted+=Prepared;player.errorReceived+=Failed;player.loopPointReached+=Ended;
                player.Prepare();
            }
            catch(Exception error){Debug.LogWarning("Panel video unavailable: "+error.Message);finished=true;}
        }
        void Prepared(VideoPlayer source)
        {
            if(source!=player||finished)return;
            startTime=Time.unscaledTime;screen!.enabled=true;source.Play();
        }
        void Failed(VideoPlayer source,string reason)
        {
            if(source!=player)return;
            Debug.LogWarning("Panel movie: "+reason);finished=true;
        }
        void Ended(VideoPlayer source){if(source==player)finished=true;}
        void TickEffects()
        {
            if(sequence.Length==0)return;
            float elapsed=Time.unscaledTime-startTime;
            if(complete!=null&&(finished||player==null||elapsed>8+(player.isPrepared?player.length:0)))
            {
                // Completion only advances the presentation. Never repeat the initiating transaction.
                var notify=complete;
                if(notify()&&complete==notify)complete=null;
                return;
            }
            if(flash!=null)
            {
                float alpha=1-Mathf.Clamp01(elapsed/flashTime);
                flash.color=new Color(1,1,1,alpha);
                acknowledge!.interactable=alpha<=0;
                if(alpha<=0){flash.enabled=false;flash=null;}
            }
            for(int i=reveals.Count-1;i>=0;i--)
            {
                var (card,delay)=reveals[i];float t=Mathf.Clamp01((elapsed-delay)/.32f);
                float scale=t>.82f?Mathf.Lerp(1.04f,1,(t-.82f)/.18f):Mathf.Lerp(.72f,1.04f,1-Mathf.Pow(1-t,3));
                card.alpha=t;card.transform.localScale=new Vector3(scale,scale,1);
                if(t>=1)reveals.RemoveAt(i);
            }
        }
        void OnDisable(){pendingEdit=null;ReleasePlayback();}
        public void ReleasePlayback()
        {
            sequence=moviePath="";finished=false;complete=null;
            if(player!=null)
            {
                player.prepareCompleted-=Prepared;player.errorReceived-=Failed;player.loopPointReached-=Ended;
                player.Stop();player.targetTexture=null;Destroy(player);player=null;
            }
            if(screen!=null){screen.texture=null;screen=null;}
            if(target!=null){target.Release();Destroy(target);target=null;}
        }
    }
}
