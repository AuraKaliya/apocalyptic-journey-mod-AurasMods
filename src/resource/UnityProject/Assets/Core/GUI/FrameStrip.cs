#nullable disable
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // A timeline cursor belongs to its visible slot, never to the edited document.
    [ExecuteAlways]
    public sealed class FrameStrip:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
    {
        private int[] durations;
        private byte[][] pixels;
        private int shown=-1,total,limit;
        private bool hover,inside,loop;
        private RawImage picture;
        private Texture2D texture;
        private float started;
        private readonly System.Collections.Generic.Dictionary<int,Image> markers=new();
        public Action Finished;
        public bool IsPlaying=>pixels!=null&&pixels.Length>1;
        public int Index=>shown;
        public void Watch(int frame,Image marker)
        {
            markers[frame]=marker;marker.enabled=frame==shown;
        }
        public void Bind(int width,int height,byte[][] data,int[] ms,bool repeat,bool onHover,int limitMs)
        {
            durations=ms;pixels=data;loop=repeat;hover=onHover;limit=limitMs;total=durations.Sum();
            picture=gameObject.GetComponent<RawImage>()??gameObject.AddComponent<RawImage>();
            picture.raycastTarget=hover;
            texture=new Texture2D(width,height,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            picture.texture=texture;started=Time.realtimeSinceStartup;Show(0);
            enabled=pixels.Length>1||limit>0;
        }
        public void OnPointerEnter(PointerEventData eventData){inside=true;started=Time.realtimeSinceStartup;}
        public void OnPointerExit(PointerEventData eventData){inside=false;if(hover)Show(0);}
        void Update()
        {
            if(!picture||total<=0||hover&&!inside)return;
            int elapsed=Math.Max(0,(int)((Time.realtimeSinceStartup-started)*1000));
            if(limit>0&&elapsed>=limit){picture.enabled=false;enabled=false;Finished?.Invoke();return;}
            int at=loop?elapsed%total:Math.Min(total-1,elapsed),i=0;
            while(i<durations.Length-1&&at>=durations[i])at-=durations[i++];
            Show(i);
        }
        void Show(int frame)
        {
            if(shown==frame||!texture)return;
            if(markers.TryGetValue(shown,out var last)&&last)last.enabled=false;
            if(markers.TryGetValue(frame,out var next)&&next)next.enabled=true;
            shown=frame;texture.LoadRawTextureData(pixels[frame]);texture.Apply(false,false);
        }
        void OnDestroy()
        {
            if(!texture)return;
            if(Application.isPlaying)Destroy(texture);else DestroyImmediate(texture);
        }
    }
}
