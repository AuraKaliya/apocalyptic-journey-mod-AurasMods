using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed class NotationGraphic:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
{
    private sealed class Flight
    {
        internal float Start;
        internal int Slot;
        internal string Phrase="";
        internal NotationRibbon? Trail;
        internal Image? Icon,Sweep;
        internal NotationArrival? Arrival;
        internal float Size;
        internal RectTransform? SweepClip;
        internal float FallbackWidth;
    }
    internal int Capacity=>spec.Layout.Slots.Count;
    internal double VisibleMilliseconds(int order)=>1000*Math.Max(spec.Layout.HoldSeconds,
        .1+.09*Math.Clamp(order,0,2)+spec.Layout.FlightSeconds+spec.Layout.ArrivalSeconds+spec.Layout.PulseSeconds);
    private HoverTableView? hint;
    private bool hovering;
    private string? displayed;
    public void OnPointerEnter(PointerEventData e){hovering=true;RefreshHint();}
    public void OnPointerExit(PointerEventData e){hovering=false;hint?.Hide();}
    private void OnDisable(){hovering=false;hint?.Hide();}
    private void RefreshHint()
    {
        if(!hovering||string.IsNullOrEmpty(displayed)||!spec.Layout.Hints.TryGetValue(displayed!,out var table)){hint?.Hide();return;}
        (hint??=new HoverTableView(screen)).Show(board,table);
    }
    private readonly Dictionary<string,Sprite> sprites=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Texture2D> textures=new(StringComparer.Ordinal);
    private readonly List<Material> ownedMaterials=new();
    private readonly List<Flight> flights=new();
    private Image[] lit=null!,icons=null!;
    private float[] pulses=null!;
    private CombatNotationDefinition spec=null!;
    private RectTransform screen=null!,board=null!;
    private Canvas canvas=null!;
    private Material? trackMaterial;
    private Action? releaseBundle;
    private Func<bool> original=null!;
    private string latest="",preview="";
    private float holdUntil;
    private long sequence;
    private float? replayTime;
    private float Now=>replayTime??Time.unscaledTime;
    internal void ReplayAt(float time)
    {
        replayTime=time;
        enabled=false;
        LateUpdate();
    }
    internal void Bind(MediaService media,ScopeRef scope,MediaService.NoteRule rule,EffectBundleLibrary library,Func<bool> isOriginal,Action<string> log)
    {
        spec=rule.Spec;original=isOriginal;screen=(RectTransform)transform;
        screen.anchorMin=Vector2.zero;screen.anchorMax=Vector2.one;screen.offsetMin=screen.offsetMax=Vector2.zero;screen.pivot=Vector2.one*.5f;
        canvas=GetComponentInParent<Canvas>()?.rootCanvas??throw new InvalidDataException("缺少原战斗 HUD 的 Canvas。");
        Texture2D Load(PublishedResourceRef reference)
        {
            if(textures.TryGetValue(reference.Sha256,out var ready))return ready;
            var bytes=EffectBundleLibrary.Read(media.OrbitFile(scope,reference,ResourceKind.Image),reference.Sha256);
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){name="Aura.Notation."+reference.Id.LocalId};
            try
            {
                if(!texture.LoadImage(bytes,true))throw new InvalidDataException("原始谱面贴图无法解码。");
                texture.filterMode=FilterMode.Bilinear;texture.wrapMode=TextureWrapMode.Clamp;textures.Add(reference.Sha256,texture);return texture;
            }
            catch{Object.Destroy(texture);throw;}
        }
        Sprite Make(string key,PublishedResourceRef file)
        {
            var tex=Load(file);
            var sprite=Sprite.Create(tex,new Rect(0,0,tex.width,tex.height),Vector2.one*.5f);sprites.Add(key,sprite);return sprite;
        }
        var back=Make("back",spec.Background);var frame=Make("frame",spec.Frame);
        foreach(var item in spec.Glyphs)
        {
            try{Make(item.Token,item.Icon);}catch(Exception e){Diag.For(log, "presentation.notation-icon-unavailable")?.Write(("token", item.Token), ("reason", e.GetBaseException()));}
            try{Make("flight/"+item.Token,item.FlyingIcon);}catch(Exception e){Diag.For(log, "presentation.notation-glyph-unavailable")?.Write(("token", item.Token), ("reason", e.GetBaseException()));}
        }
        AssetBundle? bundle=null;
        try{var opened=library.Open(media.OrbitFile(scope,spec.Bundle,ResourceKind.Other),spec.Bundle.Sha256);bundle=opened.Bundle;releaseBundle=opened.Release;}
        catch(Exception e){Diag.For(log, "presentation.notation-shaders-unavailable")?.Write(("reason", e.GetBaseException()));}
        Material? MaterialFor(CharacterOrbitLayer details,string shader)
        {
            var original=bundle?.LoadAsset<Material>(details.Material);
            if(original==null||original.shader==null||original.shader.name!=shader||!original.shader.isSupported||original.passCount<1||
                !details.Floats.Keys.Concat(details.Colors.Keys).All(original.HasProperty))return null;
            var material=new Material(original);ownedMaterials.Add(material);
            foreach(var value in details.Floats)material.SetFloat(value.Key,value.Value);
            foreach(var value in details.Colors){ColorUtility.TryParseHtmlString(value.Value,out var c);material.SetColor(value.Key,c);}
            return material;
        }
        trackMaterial=MaterialFor(spec.FlightMaterial,spec.FlightShader);
        if(trackMaterial!=null)
        {
            try{trackMaterial.SetTexture("_NoiseTex",Load(spec.Noise));}
            catch(Exception e){trackMaterial=null;Diag.For(log, "presentation.notation-flight-ink-unavailable")?.Write(("reason", e.GetBaseException()));}
        }
        if(trackMaterial==null)Diag.For(log, "presentation.notation-flight-ink-unavailable")?.Write(("source", rule.Id));
        board=Container(screen,"Board");
        board.anchorMin=board.anchorMax=new Vector2(0,.5f);board.pivot=new Vector2(0,.5f);var layout=spec.Layout;
        board.sizeDelta=new Vector2(layout.Width,layout.Height);
        board.anchoredPosition=new Vector2(layout.OffsetX,layout.OffsetY);board.localScale=Vector3.one*layout.Scale;
        var bg=Image(board,"Background",back);Fill(bg.rectTransform);bg.raycastTarget=layout.Hints.Count!=0;
        var dim=Image(board,"Unlit",frame);Fill(dim.rectTransform);dim.color=new Color(.51f,.49f,.56f,.78f);
        lit=new Image[Capacity];icons=new Image[Capacity];pulses=new float[Capacity];
        for(int i=0;i<Capacity;i++)
        {
            var slot=layout.Slots[i];
            var mask=Container(board,"Slot"+i);Top(mask,new Vector2(0,slot.Top),new Vector2(layout.Width,slot.Height));mask.gameObject.AddComponent<RectMask2D>();
            lit[i]=Image(mask,"Lit",frame);Top(lit[i].rectTransform,new Vector2(0,-slot.Top),board.sizeDelta);
            var material=MaterialFor(spec.HudMaterial,spec.HudShader);
            if(material!=null&&spec.AnimatedProperties.All(material.HasProperty))
            {lit[i].material=material;material.SetFloat(spec.AnimatedProperties[4],i);}
            else if(i==0)Diag.For(log, "presentation.notation-hud-ink-unavailable")?.Write(("source", rule.Id));
            icons[i]=Image(board,"Glyph"+i,null);Top(icons[i].rectTransform,new Vector2(slot.X,slot.Y),Vector2.one*slot.Size);icons[i].preserveAspect=true;
        }
    }
    private static RectTransform Container(Transform parent,string name)
    {
        var go=new GameObject(name,typeof(RectTransform));go.transform.SetParent(parent,false);go.layer=parent.gameObject.layer;return (RectTransform)go.transform;
    }
    private static Image Image(Transform parent,string name,Sprite? sprite)
    {
        var rect=Container(parent,name);var image=rect.gameObject.AddComponent<Image>();image.raycastTarget=false;image.sprite=sprite;return image;
    }
    private static void Top(RectTransform rect,Vector2 offset,Vector2 size)
    {rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(offset.x,-offset.y);rect.sizeDelta=size;}
    private static void Fill(RectTransform rect){rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;}
    internal void Show(string notes)
    {
        if(notes!=latest){preview="";holdUntil=0;}
        latest=notes;ShowBoard();
    }
    private void ShowBoard()
    {
        if(board==null)return;
        string shown=Now<holdUntil?preview:latest;bool changed=displayed!=shown;
        if(changed){displayed=shown;board.gameObject.SetActive(shown.Length>0);if(shown.Length==0)hovering=false;RefreshHint();}
        if(shown.Length==0)return;
        for(int i=0;i<Capacity;i++)
        {
            bool present=i<shown.Length;
            if(changed)
            {
                Sprite? icon=null;bool visible=present&&sprites.TryGetValue(shown[i].ToString(),out icon);
                icons[i].enabled=visible;if(visible)icons[i].sprite=icon;lit[i].enabled=present;
            }
            if(!present)continue;
            float pulse=Mathf.Clamp01((pulses[i]-Now)/spec.Layout.PulseSeconds);
            var mat=lit[i].material;
            if(mat!=null&&mat!=lit[i].defaultMaterial)
            {mat.SetFloat(spec.AnimatedProperties[0],1);mat.SetFloat(spec.AnimatedProperties[1],pulse);mat.SetFloat(spec.AnimatedProperties[2],Now);
                mat.SetFloat(spec.AnimatedProperties[3],1+pulse);mat.SetColor(spec.AnimatedProperties[5],Color.white);}
        }
    }
    private Camera? EventCamera=>canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera??Camera.main;
    internal void Cue(string token,int slot,string phrase,Vector2 point,Vector2 size,float rotation,int order,bool onScreen)
    {
        if(original==null||!original())return;
        if(slot<0||slot>=Capacity)return;
        preview=phrase;holdUntil=phrase.Length==Capacity?Now+spec.Layout.HoldSeconds:0;
        pulses[slot]=Now+spec.Layout.PulseSeconds;ShowBoard();
        if(!onScreen||order>=3||!sprites.TryGetValue("flight/"+token,out var sprite)||flights.Count>=24)return;
        if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(screen,point,EventCamera,out var start))return;
        Vector2 end=screen.InverseTransformPoint(icons[slot].rectTransform.TransformPoint(icons[slot].rectTransform.rect.center));
        var delta=end-start;float scale=Mathf.Clamp((replayTime.HasValue?canvas.pixelRect.height:Screen.height)/1080f,.75f,1.5f)/Mathf.Max(.01f,canvas.scaleFactor);
        var normal=new Vector2(-delta.y,delta.x).normalized;float distance=Mathf.Max(1,delta.magnitude);
        float jitter=(((++sequence*1103515245L+12345L)&1023L)/1023f-.5f)*distance*.03f;
        var controls=slot switch {
            0=>(start+delta*.28f+normal*(distance*.18f+jitter),start+delta*.72f+normal*(distance*.08f+jitter*.5f)),
            1=>(start+delta*.30f+normal*(distance*.08f+jitter),start+delta*.70f-normal*(distance*.06f-jitter*.5f)),
            _=>(start+delta*.28f-normal*(distance*.10f-jitter),start+delta*.72f-normal*(distance*.15f-jitter*.5f))};
        var glyph=spec.Glyphs.First(g=>g.Token==token);
        static Color ColorOf(string value){ColorUtility.TryParseHtmlString(value,out var tint);return tint;}
        var path=Container(screen,"Flight");Fill(path);var ribbon=path.gameObject.AddComponent<NotationRibbon>();
        ribbon.Configure(start,controls.Item1,controls.Item2,end,34*scale,18*scale,32,.42f,ColorOf(glyph.OuterTint),ColorOf(glyph.CoreTint));
        ribbon.ConfigureStrands(5,4.1f*scale,1.25f*scale,ColorOf(glyph.LineTint),ColorOf(glyph.CentreTint));
        var icon=Image(screen,"FlyingGlyph",sprite);icon.preserveAspect=true;float glyphSize=glyph.FlightSize*scale;
        var flash=Container(screen,"Arrival");Fill(flash);var arrival=flash.gameObject.AddComponent<NotationArrival>();
        arrival.Configure(end,phrase.Length==Capacity?1.3f:1f);arrival.enabled=false;
        Image? sweep=null;
        RectTransform? sweepClip=null;
        float fallbackWidth=0;
        if(order==0&&size.x>1&&size.y>1)
        {
            sweepClip=Container(screen,"SourceFace");sweepClip.anchoredPosition=start;sweepClip.sizeDelta=size/Mathf.Max(.01f,canvas.scaleFactor);
            sweepClip.localEulerAngles=new Vector3(0,0,rotation);sweepClip.gameObject.AddComponent<RectMask2D>();
            sweep=Image(sweepClip,"SourceSweep",null);
            if(trackMaterial!=null){sweep.material=trackMaterial;Fill(sweep.rectTransform);}
            else
            {fallbackWidth=sweepClip.sizeDelta.x;sweep.rectTransform.sizeDelta=new Vector2(fallbackWidth*.22f,sweepClip.sizeDelta.y*1.35f);
                sweep.rectTransform.localEulerAngles=new Vector3(0,0,-17);sweep.color=Color.clear;}
        }
        flights.Add(new Flight{Start=Now+.1f+order*.09f,Slot=slot,Phrase=phrase,Icon=icon,Trail=ribbon,Sweep=sweep,
            SweepClip=sweepClip,FallbackWidth=fallbackWidth,Arrival=arrival,Size=glyphSize});
        icon.enabled=false;ribbon.enabled=false;
    }
    private void LateUpdate()
    {
        if(board==null||flights.Count==0&&latest.Length==0&&string.IsNullOrEmpty(displayed))return;
        ShowBoard();float now=Now;
        for(int i=flights.Count-1;i>=0;i--)
        {
            var f=flights[i];float age=now-f.Start;
            if(f.Sweep!=null&&f.SweepClip!=null)
            {
                float progress=Mathf.Clamp01((age+.1f)/.16f);float alpha=Mathf.Sin(progress*Mathf.PI);
                if(progress>=1){Object.Destroy(f.SweepClip.gameObject);f.Sweep=null;f.SweepClip=null;}
                else if(f.FallbackWidth>0)
                {f.Sweep.rectTransform.anchoredPosition=new Vector2(Mathf.Lerp(-.7f,.7f,progress)*f.FallbackWidth,0);f.Sweep.color=new Color(.86f,.94f,1,alpha*.24f);}
                else f.Sweep.color=new Color(1,1,1,alpha);
            }
            if(age<0)continue;
            if(age>=spec.Layout.FlightSeconds+spec.Layout.ArrivalSeconds){End(f);flights.RemoveAt(i);continue;}
            float raw=Mathf.Clamp01(age/spec.Layout.FlightSeconds);float t=raw*raw*raw*(raw*(raw*6f-15f)+10f);
            if(f.Trail!=null){f.Trail.enabled=t<1;f.Trail.SetProgress(t);}
            if(f.Icon!=null&&f.Trail!=null)
            {
                f.Icon.enabled=raw<1;var rect=f.Icon.rectTransform;rect.anchoredPosition=f.Trail.Evaluate(t);
                var tangent=f.Trail.EvaluateTangent(t);float angle=Mathf.Atan2(tangent.y,tangent.x)*Mathf.Rad2Deg;
                rect.localRotation=Quaternion.Euler(0,0,Mathf.Clamp(angle*.12f,-10,10));
                float settle=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.82f,1,t));
                rect.sizeDelta=Vector2.one*(f.Size*Mathf.Lerp(1,.58f,settle));f.Icon.color=new Color(1,1,1,Mathf.Lerp(1,.72f,settle));
                if(raw>=1&&f.Arrival!=null){if(!f.Arrival.enabled)pulses[f.Slot]=now+spec.Layout.PulseSeconds;f.Arrival.enabled=true;f.Arrival.SetProgress((age-spec.Layout.FlightSeconds)/spec.Layout.ArrivalSeconds);}
            }
        }
    }
    private static void End(Flight f)
    {
        if(f.Trail!=null)Object.Destroy(f.Trail.gameObject);if(f.Icon!=null)Object.Destroy(f.Icon.gameObject);
        if(f.SweepClip!=null)Object.Destroy(f.SweepClip.gameObject);if(f.Arrival!=null)Object.Destroy(f.Arrival.gameObject);
    }
    internal void Release()
    {
        foreach(var f in flights)End(f);flights.Clear();
        hint?.Release();hint=null;hovering=false;
        foreach(var m in ownedMaterials)if(m!=null)Object.Destroy(m);ownedMaterials.Clear();
        foreach(var s in sprites.Values)if(s!=null)Object.Destroy(s);sprites.Clear();
        foreach(var t in textures.Values)if(t!=null)Object.Destroy(t);textures.Clear();releaseBundle?.Invoke();releaseBundle=null;
    }
    private void OnDestroy()=>Release();
}
