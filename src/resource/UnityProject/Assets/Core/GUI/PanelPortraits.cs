#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Api.GUI.PanelSheet;

namespace Aura.Core.Presentation
{
    // The room uses the same sprite as the archive. Only the bottom of a hard-cut
    // illustration needs to fade into the platform. Preserve the original UVs.
    [ExecuteAlways]
    public sealed class PlatformFade:BaseMeshEffect
    {
        public float Lower,Upper=.14f;
        public override void ModifyMesh(VertexHelper mesh)
        {
            if(!IsActive()||mesh.currentVertCount!=4)return;
            var bottom=UIVertex.simpleVert;var top=bottom;
            for(int j=0;j<2;j++)
            {
                int index=j==0?0:3;
                mesh.PopulateUIVertex(ref bottom,index);
                mesh.PopulateUIVertex(ref top,j+1);
                var edge=bottom;
                edge.position=Vector3.Lerp(bottom.position,top.position,Upper);
                edge.uv0=Vector4.Lerp(bottom.uv0,top.uv0,Upper);
                mesh.SetUIVertex(edge,index);
                bottom.position=Vector3.Lerp(bottom.position,top.position,Lower);
                bottom.uv0=Vector4.Lerp(bottom.uv0,top.uv0,Lower);
                bottom.color=new Color32(255,255,255,0);
                mesh.AddVert(bottom);
            }
            mesh.AddTriangle(4,0,3);mesh.AddTriangle(3,5,4);
        }
    }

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

        public const string IllustrationPrefix="Illustration/";
        public static PanelPose Illustration(string address,Sprite sprite)=>new(new[]{sprite},IllustrationPrefix+address);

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
            public bool fade,floating;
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
        Rect Extent(string folder,Sprite sprite,bool animated)=>Extent(folder,sprite,animated,out _);
        Rect Extent(string folder,Sprite sprite,bool animated,out FrameBounds? placement)
        {
            if(placementSource!=null)LoadPortraits();
            var source=sprite.rect;
            var size=source.size;
            placement=null;
            if(bounds.TryGetValue(folder,out var data))
            {
                var box=animated?data.visible:data.still;
                if(folder==PanelPose.IllustrationPrefix+data.name)
                {
                    // Preparation art is usually an unrotated sub-rectangle on a larger canvas.
                    // Intersect in texture pixels before changing origin to the actual pivot.
                    if(!sprite.packed&&sprite.texture.width==data.width&&sprite.texture.height==data.height)
                    {
                        var pixels=new Vector2(data.width,data.height);
                        var lower=Vector2.Max(source.min,Vector2.Scale(box.min,pixels));
                        var upper=Vector2.Min(source.max,Vector2.Scale(box.max,pixels));
                        if(lower.x<upper.x&&lower.y<upper.y)
                        {
                            placement=data;
                            return new Rect(lower-source.min-sprite.pivot,upper-lower);
                        }
                    }
                }
                else if(data.width==size.x&&data.height==size.y&&
                    (folder.StartsWith("Mods/",StringComparison.Ordinal)||data.name==sprite.name))
                    return new Rect(Vector2.Scale(box.position,size)-sprite.pivot,Vector2.Scale(box.size,size));
            }
            if(missingBounds.Add(folder))reportPortrait?.Invoke("Missing portrait placement "+folder+" "+sprite.name+" "+size);
            return new Rect(-sprite.pivot,size);
        }

        sealed class PortraitSlot
        {
            public readonly List<Image> Images=new();
            public PanelPose Pose;
            public float Started;
            public int LastSprite;
            public int Frame=-1;
            public Vector2 Rest;
            public bool Floating;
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
            FrameBounds? placement=null;
            Rect extent=framed?Extent(pose.Folder,first,pose.Animated,out placement):new Rect(-first.rect.size*.5f,first.rect.size);
            var engine=pose.Engine;
            if(engine!=null)extent=engine.Extent(extent,pose.Animated,Extent);
            float w=Mathf.Min(area.rect.width,part.Width),h=Mathf.Min(area.rect.height,part.Height);
            bool illustration=framed&&pose.Folder.StartsWith(PanelPose.IllustrationPrefix,StringComparison.Ordinal);
            var platform=illustration&&area.pivot.y==0?placement:null;
            slot.Floating=platform?.floating==true&&h>5;
            if(slot.Floating)h-=5;
            float scale=Mathf.Min(w/extent.width,h/extent.height)*(framed&&!illustration?.94f:1);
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
            if(illustration&&area.pivot.y==0)
                origin.y-=(area.rect.height-extent.height*scale)*.5f-(slot.Floating?2.5f:0);
            slot.Rest=origin;
            for(int i=0;i<1+(engine?.Layers.Length??0);i++)
            {
                var sprite=i==0?first:engine!.Layers[i-1][0];
                var layer=slot.Layer(area,i);
                if(platform?.fade==true)
                {
                    if(!layer.TryGetComponent<PlatformFade>(out var soft))soft=layer.gameObject.AddComponent<PlatformFade>();
                    soft.Lower=(extent.yMin+sprite.pivot.y)/sprite.rect.height;
                    soft.Upper=soft.Lower+extent.height*.14f/sprite.rect.height;
                    soft.enabled=true;
                }
                else if(layer.TryGetComponent<PlatformFade>(out var old))old.enabled=false;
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
                if(slot.Floating)
                    slot.Images[0].rectTransform.anchoredPosition=slot.Rest+Vector2.up*(2.5f*Mathf.Sin(now*1.7f+slot.LastSprite%7));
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
