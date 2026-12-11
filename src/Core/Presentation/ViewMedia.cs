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
    internal sealed class ViewMedia : MonoBehaviour
    {
        private UnityWebRequest? request;
        private UnityEngine.Object? asset;
        internal void Begin(string verifiedFile,ComponentKind kind,Func<bool> stillBound,Action<string> log)
        {StartCoroutine(Load(verifiedFile,kind,stillBound,log));}

        private IEnumerator Load(string path,ComponentKind kind,Func<bool> stillBound,Action<string> log)
        {
            if(GameMedia.TryResolveAddress(path,out var media,out var key))
            {
                if(!stillBound())yield break;
                if(kind==ComponentKind.Image && media==ResourceKind.Image)
                {
                    var sprite=ResourceLoader.Load<Sprite>(key);
                    if(sprite!=null){var display=gameObject.AddComponent<Image>();display.raycastTarget=false;display.preserveAspect=true;display.sprite=sprite;}
                }
                else if(kind==ComponentKind.Audio && media==ResourceKind.Audio)
                {
                    var clip=ResourceLoader.Load<AudioClip>(key);
                    if(clip!=null){var source=gameObject.AddComponent<AudioSource>();source.playOnAwake=false;source.clip=clip;source.Play();}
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
            if(loading.result!=UnityWebRequest.Result.Success)Diag.For(log, "view.media-unavailable")?.Write(("reason", loading.error));
            else if(stillBound())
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
                    var clip=DownloadHandlerAudioClip.GetContent(loading);asset=clip;
                    var player=gameObject.AddComponent<AudioSource>();player.playOnAwake=false;player.clip=clip;player.Play();
                }
            }
            loading.Dispose();request=null;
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
            StopAllCoroutines();
            if(request!=null){request.Abort();request.Dispose();request=null;}
            if(asset!=null){Destroy(asset);asset=null;}
        }
    }
}
