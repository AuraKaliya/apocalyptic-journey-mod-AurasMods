using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Aura.Core.Presentation.Media;

// The entire texture stays in view. Only the narrow outer bands feed the extension.
// Canvas coordinates are independent of the resolution of the decoder.
internal sealed class SkillFilmSurface : RawImage
{
    private SkillFilmEdges? edges;
    private VideoPlayer? movie;
    private Func<bool>? visible;
    private Action? first;
    private Action<bool>? finish;
    private bool started,ended;
    private int lastWidth,lastHeight;

    internal static SkillFilmSurface Create(Transform parent)
    {
        T Layer<T>(string name) where T:RawImage
        {
            var layer=new GameObject(name,typeof(RectTransform));
            layer.transform.SetParent(parent,false);
            var rect=(RectTransform)layer.transform;
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            var image=layer.AddComponent<T>();
            image.raycastTarget=false;
            image.enabled=false;
            return image;
        }
        var back=Layer<SkillFilmEdges>("Peripheral light");
        var front=Layer<SkillFilmSurface>("Artwork");
        front.edges=back;
        return front;
    }

    internal void Open(VideoPlayer video,string uri,Func<bool> isVisible,Action began,Action<bool> done)
    {
        movie=video;visible=isVisible;first=began;finish=done;
        video.playOnAwake=false;video.isLooping=false;
        video.renderMode=VideoRenderMode.APIOnly;
        video.audioOutputMode=VideoAudioOutputMode.None;
        video.source=VideoSource.Url;video.url=uri;
        video.timeUpdateMode=VideoTimeUpdateMode.UnscaledGameTime;
        video.waitForFirstFrame=true;
        video.sendFrameReadyEvents=true;
        video.prepareCompleted+=Prepared;
        video.frameReady+=Frame;
        video.errorReceived+=Failed;
        video.loopPointReached+=Finished;
        video.Prepare();
    }

    private void Prepared(VideoPlayer source)
    {
        if(!ended&&source==movie&&visible?.Invoke()==true)source.Play();
    }
    private void Frame(VideoPlayer source,long frame)
    {
        if(ended||source!=movie||frame<0||visible?.Invoke()!=true||source.texture==null)return;
        if(!Show(source.texture)||started)return;
        started=true;
        first!();
    }
    private void Failed(VideoPlayer source,string reason)=>End(source,false);
    private void Finished(VideoPlayer source)=>End(source,started);
    private void End(VideoPlayer source,bool success)
    {
        if(ended||source!=movie)return;
        ended=true;
        finish?.Invoke(success);
    }
    internal bool Show(Texture image)
    {
        if(ended||image.width<1||image.height<1)return false;
        var area=rectTransform.rect;
        if(area.width<1||area.height<1)return false;
        if(texture!=image)texture=image;
        if(!enabled)enabled=true;
        if(image.width!=lastWidth||image.height!=lastHeight)
        {
            lastWidth=image.width;lastHeight=image.height;
            SetVerticesDirty();
        }
        edges!.Draw(image,area);
        return true;
    }
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        if(!ended&&enabled&&edges!=null&&texture!=null)Show(texture);
    }
    internal void Close()
    {
        ended=true;
        if(movie!=null)
        {
            movie.prepareCompleted-=Prepared;
            movie.frameReady-=Frame;
            movie.errorReceived-=Failed;
            movie.loopPointReached-=Finished;
            movie.Stop();
        }
        movie=null;first=null;finish=null;visible=null;
        enabled=false;texture=null;
        if(edges!=null)edges.Clear();
    }
    protected override void OnDestroy(){Close();base.OnDestroy();}

    internal static Rect Fit(Rect area,Texture image)
    {
        float k=Mathf.Min(area.width/image.width,area.height/image.height);
        var size=new Vector2(k*image.width,k*image.height);
        return new Rect(area.center-size*.5f,size);
    }
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if(texture==null)return;
        var area=rectTransform.rect;
        var rect=Fit(area,texture);
        bool wide=area.width-rect.width>1;
        bool extend=wide||area.height-rect.height>1;
        float feather=wide?.035f:.046f;
        if(!extend){Strip(vh,rect,true,0,1,0,1,Color.white,Color.white);return;}
        var clear=new Color(1,1,1,0);
        Strip(vh,rect,wide,0,feather,0,feather,clear,Color.white);
        Strip(vh,rect,wide,feather,1-feather,feather,1-feather,Color.white,Color.white);
        Strip(vh,rect,wide,1-feather,1,1-feather,1,Color.white,clear);
    }
    internal static void Strip(VertexHelper vh,Rect r,bool horizontal,float from,float to,float u,float v,Color a,Color b)
    {
        int i=vh.currentVertCount;
        void Point(float x,float y,float uv,Color color)
        {
            var point=horizontal?new Vector2(x,y):new Vector2(y,x);
            vh.AddVert(Rect.NormalizedToPoint(r,point),color,horizontal?new Vector2(uv,y):new Vector2(y,uv));
        }
        Point(from,0,u,a);Point(from,1,u,a);Point(to,1,v,b);Point(to,0,v,b);
        vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
    }
}

internal sealed class SkillFilmEdges : RawImage
{
    private RenderTexture? small;
    private bool wide;
    private float extent;

    internal void Draw(Texture image,Rect area)
    {
        var fit=SkillFilmSurface.Fit(area,image);
        bool horizontal=area.width-fit.width>1;
        if(!horizontal&&area.height-fit.height<=1){if(enabled)Clear();return;}
        float border=horizontal?(area.width-fit.width)/(2*area.width):(area.height-fit.height)/(2*area.height);
        if(wide!=horizontal||!Mathf.Approximately(extent,border))
        {
            wide=horizontal;extent=border;SetVerticesDirty();
        }
        if(small==null)
        {
            // Average along the border too. A shard at the edge must not stretch into a bright stripe.
            small=RenderTexture.GetTemporary(8,4,0,RenderTextureFormat.ARGB32);
            small.filterMode=FilterMode.Bilinear;small.wrapMode=TextureWrapMode.Clamp;
            texture=small;
        }
        var previous=RenderTexture.active;
        var intermediate=RenderTexture.GetTemporary(new RenderTextureDescriptor(128,64,RenderTextureFormat.ARGB32,0)
            {useMipMap=true,autoGenerateMips=true});
        try
        {
            intermediate.filterMode=FilterMode.Trilinear;
            Graphics.Blit(image,intermediate);
            Graphics.Blit(intermediate,small);
        }
        finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(intermediate);}
        enabled=true;
    }
    internal void Clear()
    {
        enabled=false;texture=null;
        if(small!=null){RenderTexture.ReleaseTemporary(small);small=null;}
    }
    protected override void OnDestroy(){Clear();base.OnDestroy();}
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var r=rectTransform.rect;
        var dark=new Color(.035f,.03f,.045f,1);
        var shade=new Color(.12f,.11f,.15f,1);
        var lit=new Color(.53f,.52f,.57f,1);
        float width=Mathf.Min(.49f,extent+.055f);
        float fade=extent*.7f;
        SkillFilmSurface.Strip(vh,r,wide,0,fade,0,.04f,dark,shade);
        SkillFilmSurface.Strip(vh,r,wide,fade,width,.04f,.08f,shade,lit);
        SkillFilmSurface.Strip(vh,r,wide,1-width,1-fade,.92f,.96f,lit,shade);
        SkillFilmSurface.Strip(vh,r,wide,1-fade,1,.96f,1,shade,dark);
    }
}
