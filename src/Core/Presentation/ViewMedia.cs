using System;
using System.Collections;
using System.IO;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Content;
using UnityEngine;
using UnityEngine.Networking;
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
        private UnityWebRequest? request;
        private UnityEngine.Object? asset;
        private readonly MediaActivation activation=new();
        private Func<bool>? bound;
        private Func<IEnumerator>? load;
        private Action<bool>? completed;
        private bool? pendingEnd;
        internal void Begin(string? verifiedFile,ComponentKind kind,Func<bool> stillBound,Action<string> log,Action<bool>? ended=null)
        {
            completed=ended;
            bound=stillBound;
            if(verifiedFile==null)pendingEnd=false;
            else load=()=>Load(verifiedFile,kind,stillBound,log);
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

        private IEnumerator Load(string path,ComponentKind kind,Func<bool> stillBound,Action<string> log)
        {
            if(GameMedia.TryResolveAddress(path,out var media,out var key))
            {
                if(!stillBound()){activation.Interrupted();yield break;}
                if(kind==ComponentKind.Image && media==ResourceKind.Image)
                {
                    var sprite=ResourceLoader.Load<Sprite>(key);
                    if(sprite!=null){var display=gameObject.AddComponent<Image>();display.raycastTarget=false;display.preserveAspect=true;display.sprite=sprite;}
                }
                else if(kind==ComponentKind.Audio && media==ResourceKind.Audio)
                {
                    var clip=ResourceLoader.Load<AudioClip>(key);
                    yield return Play(clip);
                }
                yield break;
            }
            var uri=new Uri(Path.GetFullPath(path));
            if(!uri.IsFile)yield break;
            var loading=kind==ComponentKind.Image?UnityWebRequestTexture.GetTexture(uri.AbsoluteUri,true):
                UnityWebRequestMultimedia.GetAudioClip(uri.AbsoluteUri,AudioTypeFor(path));
            request=loading;
            yield return loading.SendWebRequest();
            if(request!=loading)yield break;
            AudioClip? audio=null;
            bool live=stillBound();
            if(!live)activation.Interrupted();
            else if(loading.result!=UnityWebRequest.Result.Success)Diag.For(log, "view.media-unavailable")?.Write(("reason", loading.error));
            else
            {
                if(kind==ComponentKind.Image)
                {
                    var texture=DownloadHandlerTexture.GetContent(loading);
                    var image=gameObject.AddComponent<RawImage>();image.raycastTarget=false;image.texture=texture;asset=texture;
                    if(texture!=null && texture.height>0)
                    {
                        var fit=gameObject.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                        fit.aspectRatio=(float)texture.width/texture.height;
                    }
                }
                else
                {
                    audio=DownloadHandlerAudioClip.GetContent(loading);asset=audio;
                }
            }
            loading.Dispose();request=null;
            if(live&&kind==ComponentKind.Audio)yield return Play(audio);
        }

        private static AudioType AudioTypeFor(string path)
        {
            switch(Path.GetExtension(path).ToLowerInvariant())
            {
                case ".wav":return AudioType.WAV;
                case ".ogg":return AudioType.OGGVORBIS;
                case ".mp3":return AudioType.MPEG;
                case ".aiff":case ".aif":return AudioType.AIFF;
                default:return AudioType.UNKNOWN;
            }
        }
        private void OnDisable()
        {
            StopAllCoroutines();delivering=false;
            if(TryGetComponent<AudioSource>(out var player))
            {
                player.Stop();
                if(completed!=null)pendingEnd=true;
            }
            if(request!=null){request.Abort();request.Dispose();request=null;activation.Interrupted();}
        }
        private void OnDestroy()
        {
            // Temporarily hiding the parent can interrupt a download. Completed graphics remain bound until disposal.
            if(asset!=null){Destroy(asset);asset=null;}
            bound=null;load=null;completed=null;pendingEnd=null;
        }
    }
}
