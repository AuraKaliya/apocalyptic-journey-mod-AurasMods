#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Api.GUI.PanelSheet;

namespace Aura.Core.Presentation
{
    // The owning view borrows native frames or holds the package leases. Slots own only their Images.
    public readonly struct PanelPose
    {
        public readonly Sprite[] Frames;
        public readonly string Folder;
        public readonly bool Animated;
        internal readonly HolyJudgement? Engine;

        public PanelPose(Sprite[] frames,string folder="",bool animated=false)
        {
            Frames=frames;Folder=folder;Animated=animated;Engine=null;
        }
        internal PanelPose(Sprite[] frames,string folder,bool animated,HolyJudgement engine)
            :this(frames,folder,animated){Engine=engine;}

        public static PanelPose Spirit(string folder,bool animated,Func<string,Sprite[]> read)
        {
            var frames=read(folder);
            if(frames.Length==0)return default;
            return folder==HolyJudgement.Body?HolyJudgement.Resolve(frames,animated,read):
                new PanelPose(frames,folder,animated);
        }
    }

    public sealed partial class PanelSurface
    {
        [Serializable] public sealed class BoundsTable { public FrameBounds[] entries=Array.Empty<FrameBounds>(); }
        [Serializable] public sealed class FrameBounds
        {
            public string folder="",name="";
            public int width,height;
            public Rect still,visible;
        }

        readonly Dictionary<string,FrameBounds> bounds=new(StringComparer.Ordinal);
        readonly HashSet<string> missingBounds=new(StringComparer.Ordinal);
        Action<string>? reportPortrait;
        TextAsset? placementSource;

        // JsonUtility sees editor script types, but silently skips entries on dynamically loaded Core types.
        public static BoundsTable ReadBounds(string json)
        {
#if UNITY_5_3_OR_NEWER
            return JsonUtility.FromJson<BoundsTable>(json);
#else
            return Newtonsoft.Json.JsonConvert.DeserializeObject<BoundsTable>(json)??new BoundsTable();
#endif
        }

        static bool Valid(Rect r)=>r.xMin>=0 && r.yMin>=0 && r.width>0 && r.height>0 &&
            r.xMax<=1.00001f && r.yMax<=1.00001f;
        void LoadPortraits()
        {
            var placements=placementSource;
            placementSource=null;
            if(placements==null)return;
            var report=reportPortrait;
            try
            {
                var table=ReadBounds(placements.text);
                foreach(var item in table.entries??Array.Empty<FrameBounds>())
                {
                    if(item==null || string.IsNullOrEmpty(item.folder) || string.IsNullOrEmpty(item.name) ||
                       item.width<=0 || item.height<=0 || !Valid(item.still) || !Valid(item.visible) ||
                       bounds.ContainsKey(item.folder))
                    {
                        report?.Invoke("Invalid portrait placement "+item?.folder);
                        continue;
                    }
                    bounds.Add(item.folder,item);
                }
                if(bounds.Count==0)report?.Invoke("Empty portrait table "+placements.name);
            }
            catch(Exception error)
            {
                report?.Invoke("Cannot read "+placements.name+" "+error.GetBaseException().Message);
            }
        }

        // Bounds are stored in normalized texture coordinates. Work around the actual sprite pivot,
        // so nested native layers (even with different canvas sizes) share one origin and scale.
        Rect Extent(string folder,Sprite sprite,bool animated)
        {
            if(placementSource!=null)LoadPortraits();
            var size=sprite.rect.size;
            var box=new Rect(0,0,1,1);
            if(bounds.TryGetValue(folder,out var data) && data.width==size.x && data.height==size.y &&
               (folder.StartsWith("Mods/",StringComparison.Ordinal)||data.name==sprite.name))
                box=animated?data.visible:data.still;
            else if(missingBounds.Add(folder))
                reportPortrait?.Invoke("Missing portrait placement "+folder+" "+sprite.name+" "+size);
            return new Rect(Vector2.Scale(box.position,size)-sprite.pivot,Vector2.Scale(box.size,size));
        }

        sealed class PortraitSlot
        {
            public readonly List<Image> Images=new();
            public PanelPose Pose;
            public float Started;
            public int LastSprite;
            public int Frame=-1;
            public Image Layer(RectTransform area,int index)
            {
                if(index<Images.Count)return Images[index];
                string name=index==0?"BoundPortrait":"PortraitLayer"+index;
                var child=area.Find(name) as RectTransform;
                if(!child)child=SceneSurface.Child(area,name);
                child.anchorMin=child.anchorMax=Vector2.one*.5f;
                if(!child.TryGetComponent<Image>(out var layer))layer=child.gameObject.AddComponent<Image>();
                layer.raycastTarget=false;
                layer.preserveAspect=true;
                Images.Add(layer);
                return layer;
            }
        }
        readonly Dictionary<RectTransform,PortraitSlot> portraitSlots=new();
        readonly List<PortraitSlot> actors=new();
        void ClearPortraits()
        {
            foreach(var slot in actors)
            {
                foreach(var image in slot.Images)Show(image,null);
                slot.Pose=default;
            }
            actors.Clear();
        }

        void Portrait(RectTransform area,PanelPose pose,Part part)
        {
            area.GetComponent<Image>().enabled=false;
            if(pose.Frames==null||pose.Frames.Length==0||pose.Frames[0]==null)return;
            if(!portraitSlots.TryGetValue(area,out var slot))
            {
                if(!area.TryGetComponent<RectMask2D>(out _))area.gameObject.AddComponent<RectMask2D>();
                portraitSlots.Add(area,slot=new PortraitSlot());
            }
            var first=pose.Frames[0];
            bool framed=!string.IsNullOrEmpty(pose.Folder);
            Rect extent=framed?Extent(pose.Folder,first,pose.Animated):new Rect(-first.rect.size*.5f,first.rect.size);
            var engine=pose.Engine;
            if(engine!=null)extent=engine.Extent(extent,pose.Animated,Extent);
            float w=Mathf.Min(area.rect.width,part.Width),h=Mathf.Min(area.rect.height,part.Height);
            float scale=Mathf.Min(w/extent.width,h/extent.height)*(framed?.94f:1);
            float shift=0;
            if(framed && part.X>0 && part.Y>0)
            {
                // A narrow silhouette may use the full height between badges. Wide ones fit just below.
                float across=(area.rect.width-2*part.X)/extent.width;
                float below=(area.rect.height-part.Y-h*.03f)/extent.height;
                if(across>0 && below>0 && scale>across)
                {
                    scale=Mathf.Min(scale,Mathf.Max(across,below));
                    if(scale>across)shift=Mathf.Min(0,(area.rect.height-extent.height*scale)*.5f-part.Y);
                }
            }
            var origin=framed?-extent.center*scale:new Vector2(0,(first.rect.height*scale-area.rect.height)*.5f);
            origin.y+=shift;
            for(int i=0;i<1+(engine?.Layers.Length??0);i++)
            {
                var sprite=i==0?first:engine!.Layers[i-1][0];
                var layer=slot.Layer(area,i);
                var rect=layer.rectTransform;
                var size=sprite.rect.size;
                rect.pivot=framed?new Vector2(sprite.pivot.x/size.x,sprite.pivot.y/size.y):Vector2.one*.5f;
                rect.anchoredPosition=origin;
                rect.sizeDelta=size*(scale*first.pixelsPerUnit/sprite.pixelsPerUnit);
                rect.localRotation=Quaternion.identity;
                Show(layer,sprite);
            }
            slot.Pose=pose;
            var identity=first.GetInstanceID();
            if(slot.LastSprite!=identity)slot.Started=Time.unscaledTime;
            slot.LastSprite=identity;
            slot.Frame=-1;
            actors.Add(slot);
        }

        void TickPortraits(float now)
        {
            foreach(var slot in actors)
            {
                var pose=slot.Pose;
                if(!pose.Animated)continue;
                float elapsed=now-slot.Started;
                int frame=(int)(elapsed*(pose.Engine!=null?10:9));
                if(slot.Frame!=frame)
                {
                    slot.Frame=frame;
                    slot.Images[0].sprite=pose.Frames[frame%pose.Frames.Length];
                }
                pose.Engine?.Sample(slot.Images,elapsed);
            }
        }
    }
}
