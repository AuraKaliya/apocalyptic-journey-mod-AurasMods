using System;
using System.Collections;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation.Media;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // All children are bound before the outer prefab is enabled. Delay the first request until then.
    internal sealed class MediaActivation
    {
        private bool started;
        internal bool Start(bool active,Func<bool>? live)
        {
            if(started||!active||live==null||!live())return false;
            return started=true;
        }
        internal void Interrupted()=>started=false;
    }

    internal sealed class ViewMedia : MonoBehaviour
    {
        private ResourceLease<MediaFile>? lease;
        private bool loading;
        private readonly MediaActivation activation=new();
        private Func<bool>? bound;
        private Func<IEnumerator>? load;
        private Action<bool>? completed;
        private bool? pendingEnd;
        internal void Begin(MediaResourcePool resources,string? verifiedFile,ComponentKind kind,Func<bool> stillBound,Action<string> log,Action<bool>? ended=null,Action? unavailable=null)
        {
            completed=ended;
            bound=stillBound;
            if(verifiedFile==null)pendingEnd=false;
            else load=()=>Load(resources,verifiedFile,kind,stillBound,log,unavailable);
            TryBegin();
        }
        private void OnEnable()=>TryBegin();
        internal void TryBegin()
        {
            if(pendingEnd.HasValue&&isActiveAndEnabled&&bound?.Invoke()==true)
            {
                // A view refresh may have arrived before the retained controls were rebound.
                if(!delivering)StartCoroutine(Complete(pendingEnd.Value));
            }
            if(load!=null&&activation.Start(isActiveAndEnabled,bound))StartCoroutine(load());
        }
        private bool delivering;
        private IEnumerator Complete(bool success)
        {
            if(completed==null)yield break;
            delivering=true;pendingEnd=success;
            yield return null;
            delivering=false;
            if(completed==null||bound?.Invoke()!=true)yield break;
            var notify=completed;completed=null;pendingEnd=null;
            notify(success);
        }
        private IEnumerator Play(AudioClip? clip)
        {
            if(clip==null){yield return Complete(false);yield break;}
            var player=gameObject.AddComponent<AudioSource>();player.playOnAwake=false;player.clip=clip;
            if(completed!=null)Media.NativeMediaPlayer.RoutePreview(player);
            player.Play();
            if(completed==null)yield break;
            while(player!=null&&(player.isPlaying||AudioListener.pause))yield return null;
            yield return Complete(true);
        }

        private IEnumerator Load(MediaResourcePool resources,string path,ComponentKind kind,Func<bool> stillBound,Action<string> log,Action? unavailable)
        {
            bool audio=kind==ComponentKind.Audio;
            loading=true;
            AudioClip? clip=null;
            while(stillBound())
            {
                try
                {
                    lease??=resources.Request(path,audio);
                    var file=lease.Value;
                    if(file.Poll())
                    {
                        if(audio)clip=file.Clip;
                        else
                        {
                            var sprite=file.Picture();
                            var display=gameObject.AddComponent<Image>();
                            display.raycastTarget=false;display.preserveAspect=true;display.sprite=sprite;
                            transform.parent?.GetComponent<DetailPicture>()?.Fit(display);
                            if(transform.parent!=null&&transform.parent.name.StartsWith("Emblem/",StringComparison.Ordinal)&&
                               GetComponentInParent<ToolCardSurface>()!=null)display.color=Color.white;
                        }
                        loading=false;
                        break;
                    }
                }
                catch(Exception ex)
                {
                    Diag.For(log,"view.media-unavailable")?.Write(("reason",ex.GetBaseException()));
                    Release();loading=false;
                    if(!audio&&stillBound())unavailable?.Invoke();
                    break;
                }
                yield return null;
            }
            if(loading){Release();activation.Interrupted();yield break;}
            if(audio)yield return Play(clip);
        }

        private void Release()
        {
            loading=false;
            lease?.Dispose();lease=null;
        }
        private void OnDisable()
        {
            StopAllCoroutines();delivering=false;
            if(TryGetComponent<AudioSource>(out var player))
            {
                player.Stop();
                if(completed!=null)pendingEnd=true;
            }
            if(loading){Release();activation.Interrupted();}
        }
        // Retiring a widget is final. Hiding a live one keeps an already displayed image.
        internal void Retire()
        {
            if(bound==null)return;
            bound=null;load=null;completed=null;pendingEnd=null;
            StopAllCoroutines();
            if(TryGetComponent<AudioSource>(out var player)){player.Stop();player.clip=null;}
            Release();
        }
        private void OnDestroy()=>Retire();
    }
}
