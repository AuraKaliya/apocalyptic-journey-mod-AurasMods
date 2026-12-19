using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class FieldArtwork
    {
        internal ScopeRef Scope;
        internal string Subject="",Lease="",Applied="";
        internal string AssetId="";
        internal float FirstFrameDeadline;
        internal string[] Candidates=Array.Empty<string>();
        internal (bool Enabled,bool Backdrop,bool Reduced,float Strength) Config;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal FightUI Page=null!;
        internal GameObject Background=null!;
        internal Transform Ground=null!;
        internal Camera Camera=null!;
        internal SceneryBackdrop? View;
        internal int Stacks;
        internal long Revision;

        internal void Observe(BattleFieldSnapshot state)
        {
            Stacks=state.Stacks;
            if(Revision==state.Revision)return;
            Revision=state.Revision;
            View?.Pulse();
        }
    }
    private readonly BattlefieldTransition<FieldArtwork> field=new();
    private ICareerWorldApi? fieldReader;
    private IDisposable? fieldSubscription;
    private bool fieldDirty;
    private float fieldRetry;
    private string retrySubject="";
    private void ReleaseScenery(ScopeRef? scope)
    {
        if(!scope.HasValue||scope.Value.Kind==ScopeKind.Battle&&scope.Equals(battle))
        {
            fieldSubscription?.Dispose();fieldSubscription=null;
            fieldDirty=false;fieldRetry=0;
            field.Clear(ReleaseField);
        }
        foreach(var b in mapArt.Values.Where(v=>!scope.HasValue||scope.Value.Equals(v.Scope)).ToArray())DropMapArtwork(b);
        if(!scope.HasValue||scope.Value.Kind==ScopeKind.Adventure){mapAnchors.Clear();changedMapOwners.Clear();mapCandidates.Clear();awaitingMap.Clear();scannedMap=null;}
    }
    private void ReleaseField(FieldArtwork b)
    {
        Transition(b.View!=null?"field.hide":"field.cancel",b.Lease,b.Revision);
        if(b.View!=null){b.View.gameObject.SetActive(false);b.View.ReleaseResources();UnityEngine.Object.Destroy(b.View.gameObject);}
        if(b.Lease.Length!=0)player.Stop(b.Lease);
        b.Lease="";
    }
    private bool FieldStillHere(FieldArtwork b)=>field.Owns(b)&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&
        battle.Equals(b.Scope)&&scopes.IsLive(b.Scope)&&b.Fight!=null&&!b.Fight.IsFake&&!FightUI.IsReset&&
        b.Fight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&
        ReferenceEquals(FightManager.Instance,b.Fight)&&ReferenceEquals(b.Fight.TempVarsMap,b.Epoch)&&
        b.Page!=null&&b.Page.isActiveAndEnabled&&ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),b.Page)&&
        b.Background!=null&&b.Background.activeInHierarchy&&ReferenceEquals(GameApp.Instance?.NowBackground,b.Background)&&
        b.Camera!=null&&b.Camera.isActiveAndEnabled&&ReferenceEquals(Camera.main,b.Camera)&&b.Ground!=null;

    private string[] FieldChoices(ScopeRef scope,string subject)=>
        media.PersonalAssets(scope,PresentationSlot.BattlefieldBackdrop,subject).Select(media.ScenerySignature).ToArray();

    private void FieldFallback(FieldArtwork candidate)
    {
        if(field.Loading!=candidate)return;
        field.Clear(ReleaseField);
        fieldRetry=Time.unscaledTime+2;
        Diag.Owner(log)?.Measure("field.fallback",1,0);
    }

    private void ShowField(FieldArtwork candidate)
    {
        if(candidate.View==null){FieldFallback(candidate);return;}
        bool shown=field.Present(candidate,candidate.View.DrawFirstFrame,ready=>
        {
            Transition("field.ready",ready.Lease,ready.Revision);
            ready.View!.gameObject.SetActive(true);
        },ReleaseField);
        if(!shown)
        {
            // The camera may be moving through an unusable plane. Keep both
            // leases and reuse this geometry until the next validated check.
            if(Time.unscaledTime>=candidate.FirstFrameDeadline)FieldFallback(candidate);
            return;
        }
        Diag.Owner(log)?.Measure("field.publish",1,0);
        Transition("field.publish",candidate.Lease,candidate.Revision);
        media.Actual(candidate.Scope,PresentationSlot.BattlefieldBackdrop,candidate.Subject,candidate.AssetId);
    }

    private void RefreshScenery(bool changed)
    {
        fieldDirty=false;
        if(!battle.HasValue||!scopes.IsLive(battle.Value)){field.Clear(ReleaseField);return;}
        var scope=battle.Value;
        fieldReader??=careers.BindWorld(owner);
        if(fieldSubscription==null)
        {
            var subscription=fieldReader.ObserveField(scope,_=>fieldDirty=true);
            if(subscription.IsSuccess)fieldSubscription=subscription.Value;
        }
        // A peer can lose its authoritative projection without a replacement snapshot.
        var state=fieldReader.ReadField(scope);
        if(!state.IsSuccess||state.Value.Stacks<=0||state.Value.Field.Length==0)
        {field.Clear(ReleaseField);fieldRetry=0;return;}
        var active=state.Value;
        if(field.Visible is {} old&&(!FieldStillHere(old)||!old.View||!old.View!.isActiveAndEnabled))
            field.Clear(ReleaseField);
        if(field.Loading is {} pending&&!FieldStillHere(pending))field.Cancel(ReleaseField);
        var target=field.Loading??field.Visible;
        bool awaitingFrame=field.Loading is {Applied.Length:>0};
        if(!changed&&!awaitingFrame&&target!=null&&target.Subject==active.Field)
        {target.Observe(active);return;}
        if(!changed&&retrySubject==active.Field&&Time.unscaledTime<fieldRetry)return;
        retrySubject=active.Field;
        var config=media.SceneryPreferences(scope);
        if(!config.Enabled){field.Clear(ReleaseField);return;}
        var fight=FightManager.Instance;var page=UIManager.Instance?.GetUI<FightUI>("FightUI");var scene=GameApp.Instance?.NowBackground;var camera=Camera.main;
        if(fight==null||fight.IsFake||FightUI.IsReset||fight.fightType is FightType.Win or FightType.Loss or FightType.Escape||
            page==null||!page.isActiveAndEnabled||scene==null||!scene.activeInHierarchy||camera==null||!camera.isActiveAndEnabled||
            scene.transform.Find("com/groundPos") is not Transform ground)
        {field.Clear(ReleaseField);return;}
        var choices=FieldChoices(scope,active.Field);
        if(choices.Length==0){field.Clear(ReleaseField);fieldRetry=Time.unscaledTime+1;return;}
        bool Same(FieldArtwork item)=>item.Subject==active.Field&&item.Config==config&&item.Ground==ground&&
            item.Candidates.SequenceEqual(choices,StringComparer.Ordinal);
        if(field.Visible is {} visible)
        {
            if(Same(visible)){field.Cancel(ReleaseField);visible.Observe(active);return;}
            // Never retain a withdrawn or disabled surface while waiting for the next one.
            if(!config.Backdrop&&visible.Config.Backdrop||
                !(visible.Subject==active.Field?choices:FieldChoices(scope,visible.Subject)).Contains(visible.Applied,StringComparer.Ordinal))
                field.Clear(ReleaseField);
        }
        if(field.Loading is {} same&&Same(same))
        {
            same.Observe(active);
            if(awaitingFrame)ShowField(same);
            return;
        }
        var b=new FieldArtwork{Scope=scope,Subject=active.Field,Fight=fight,Epoch=fight.TempVarsMap,Page=page,Camera=camera,Background=scene,
            Ground=ground,Config=config,Candidates=choices,Lease="field-art/"+(++serial),Stacks=active.Stacks,Revision=active.Revision};
        fieldRetry=0;
        field.Start(b,ReleaseField);
        Diag.Owner(log)?.Measure("field.prepare",1,0);
        Transition("field.prepare",b.Lease,b.Revision);
        void Miss(bool retry)
        {
            if(field.Loading!=b)return;
            if(!retry){FieldFallback(b);return;}
            field.Cancel(ReleaseField);
            RefreshBindings(MediaRefresh.Field);
        }
        ProbeScenery(scope,PresentationSlot.BattlefieldBackdrop,b.Subject,b.Lease,()=>field.Loading==b&&FieldStillHere(b),(asset,sprite)=>
        {
            var currentField=fieldReader.ReadField(scope);
            if(!currentField.IsSuccess||currentField.Value.Field!=b.Subject||currentField.Value.Stacks<=0||
                config!=media.SceneryPreferences(scope)){Miss(true);return;}
            b.Observe(currentField.Value);
            var shader=Shader.Find("Sprites/Default");if(shader==null){Miss(false);return;}
            var go=new GameObject("Aura.BattlefieldArtwork");
            go.SetActive(false);
            try
            {
                go.transform.SetParent(b.Background.transform,false);
                b.View=go.AddComponent<SceneryBackdrop>();
                b.View.Initialize(shader,sprite,b.Camera,b.Ground,media.Atmosphere(asset),config.Backdrop,config.Reduced,config.Strength,
                    ()=>FieldStillHere(b),()=>b.Stacks);
                b.Applied=media.ScenerySignature(asset);
                b.AssetId=asset.Id;
                b.FirstFrameDeadline=Time.unscaledTime+2;
                ShowField(b);
            }
            catch
            {
                if(field.Loading==b){b.View?.ReleaseResources();b.View=null;b.Applied="";go.SetActive(false);UnityEngine.Object.Destroy(go);}
                throw;
            }
        },()=>Miss(false),()=>Miss(true));
    }
}

internal sealed class SceneryBackdrop : MonoBehaviour
{
    private Camera? viewCamera;
    private Transform? ground;
    private Texture? image;
    private Rect imageRegion;
    private Material? photo,light;
    private SceneryMesh? backdrop,particles,groundLight;
    private BattlefieldAtmosphere? style;
    private Color primary,accent;
    private bool reduced,background;
    private float intensity,pulse,clock,nextFrame;
    private Func<bool>? live;
    private Func<int>? stacks;

    internal void Initialize(Shader shader,Sprite sprite,Camera camera,Transform floor,BattlefieldAtmosphere? atmosphere,bool paint,bool quiet,float strength,
        Func<bool> alive,Func<int> level)
    {
        viewCamera=camera;ground=floor;image=sprite.texture;imageRegion=sprite.textureRect;style=atmosphere;reduced=quiet;background=paint;intensity=strength;live=alive;stacks=level;
        if(background)
        {
            photo=new Material(shader){mainTexture=image};
            backdrop=new SceneryMesh("Backdrop",transform,photo,"background",100,true);
        }
        if(style!=null&&style.Motif!=BattlefieldMotif.None)
        {
            ColorUtility.TryParseHtmlString(style.PrimaryColor,out primary);ColorUtility.TryParseHtmlString(style.AccentColor,out accent);
            light=new Material(shader){mainTexture=Texture2D.whiteTexture};
            particles=new SceneryMesh("Atmosphere",transform,light,"foreground",100,true);
            groundLight=new SceneryMesh("Ground light",transform,light,"background",105,true);
        }
        Pulse();
    }
    internal void Pulse(){if(!reduced)pulse=1f;}
    private static bool OnPlane(Camera c,float x,float y,out Vector3 p)
    {
        var ray=c.ViewportPointToRay(new Vector3(x,y,0));p=Vector3.zero;
        if(Math.Abs(ray.direction.z)<.0001f)return false;
        float d=-ray.origin.z/ray.direction.z;if(d<0)return false;
        p=ray.GetPoint(d);return !float.IsNaN(p.x)&&!float.IsInfinity(p.x)&&!float.IsNaN(p.y)&&!float.IsInfinity(p.y);
    }
    private Matrix4x4 lastProjection,lastView,lastRoot;
    private Rect bounds;
    private int lastLevel=-1;
    private Vector3 lastGround;
    internal bool DrawFirstFrame()=>Draw(true);
    private void LateUpdate()
    {
        if(live==null||!live()){gameObject.SetActive(false);return;}
        Draw(false);
    }
    private bool Draw(bool force)
    {
        if(viewCamera==null||image==null||ground==null)return false;
        var projection=viewCamera.projectionMatrix;
        var view=viewCamera.worldToCameraMatrix;
        var root=(backdrop??particles)?.ParentMatrix??Matrix4x4.identity;
        bool moving=force||bounds.width==0||projection!=lastProjection||view!=lastView||root!=lastRoot;
        if(moving)
        {
            if(!OnPlane(viewCamera,0,0,out var min)||!OnPlane(viewCamera,1,1,out var max))return false;
            float width=max.x-min.x,height=max.y-min.y;
            if(width<.01f||height<.01f||width>10000f||height>10000f)return false;
            bounds=new Rect(min.x,min.y,width,height);
            lastProjection=projection;lastView=view;lastRoot=root;
        }
        if(moving&&backdrop!=null)
        {
            float ratio=imageRegion.width/imageRegion.height,screen=bounds.width/bounds.height;
            var crop=ratio>screen?new Rect((1-screen/ratio)/2,0,screen/ratio,1):new Rect(0,(1-ratio/screen)/2,1,ratio/screen);
            crop=new Rect((imageRegion.x+imageRegion.width*crop.x)/image.width,(imageRegion.y+imageRegion.height*crop.y)/image.height,
                imageRegion.width*crop.width/image.width,imageRegion.height*crop.height/image.height);
            backdrop.Clear();backdrop.Quad(bounds,Color.white,Color.white,crop);backdrop.Commit();
        }
        float now=Time.unscaledTime;
        if(style==null||particles==null||groundLight==null||!force&&now<nextFrame)return true;
        int level=stacks?.Invoke()??1;
        bool redraw=lastLevel!=level||moving||lastGround!=ground.position;
        if(reduced&&!redraw)return true;
        lastGround=ground.position;lastLevel=level;
        clock=reduced?0:now;nextFrame=now+(reduced?0:1f/30);
        float strength=intensity*Mathf.Clamp01(.4f+.12f*level);pulse=reduced?0:Mathf.Max(0,pulse-1f/27);
        DrawAir(bounds,strength);DrawGround(lastGround,bounds.width,strength);
        return true;
    }
    private static Color Alpha(Color c,float a){c.a=Mathf.Clamp01(a);return c;}
    private void DrawAir(Rect r,float power)
    {
        var mesh=particles!;var s=style!;mesh.Clear();
        for(int i=0;i<Math.Min(s.ParticleCount,reduced?6:36);i++)
        {
            float seed=Mathf.Repeat(i*.618033989f+(int)s.Motif*.127f,1),speed=s.Motif==BattlefieldMotif.Embers?.07f:.026f;
            float phase=Mathf.Repeat(i*.381966f+clock*speed,1f),x=i%3==0?seed:i%2==0?seed*.19f:.81f+seed*.19f;
            float y=s.Motif==BattlefieldMotif.Petals?1-phase:phase;
            var p=new Vector2(Mathf.Lerp(r.xMin,r.xMax,x)+Mathf.Sin(phase*6.28f+i)*r.width*.012f,Mathf.Lerp(r.yMin,r.yMax,y));
            var color=Alpha(i%2==0?primary:accent,power*(.18f+.16f*Mathf.Sin(phase*Mathf.PI)));
            if(s.Motif==BattlefieldMotif.Petals)mesh.Petal(p,.047f+seed*.045f,phase*5+i,color);
            else mesh.Glow(p,.025f+seed*.04f,s.Motif==BattlefieldMotif.Embers?.075f:.035f,color,8);
        }
        mesh.Commit();
    }
    private void DrawGround(Vector2 center,float width,float power)
    {
        var mesh=groundLight!;mesh.Clear();
        if(style!.Motif==BattlefieldMotif.Embers)
        {
            for(int i=0;i<9;i++)mesh.Glow(new Vector2(center.x+width*(i*.1f-.4f),center.y),.7f,.1f,
                Alpha(accent,power*(.17f+pulse*.22f)*(.8f+.2f*Mathf.Sin(clock*1.1f+i))),12);
        }
        else
        {
            for(int i=0;i<3;i++)
            {
                float phase=reduced?i/3f:Mathf.Repeat(clock*.07f+i/3f,1);
                mesh.Ring(center,width*(.13f+.24f*phase+pulse*.02f),.1f+phase*.2f,.018f,Alpha(primary,power*(1-phase)*(.2f+pulse*.22f)),reduced?24:48);
            }
            if(style.Motif==BattlefieldMotif.Petals)
                for(int i=0;i<12;i++)mesh.Petal(new Vector2(center.x+width*(.8f*i/11-.4f),center.y-.03f),.11f+pulse*.03f,i*2.4f,Alpha(accent,power*(.3f+pulse*.15f)));
        }
        mesh.Commit();
    }
    private void OnDestroy()=>ReleaseResources();
    // A never-activated GameObject may not receive OnDestroy after a failed first frame.
    internal void ReleaseResources()
    {
        live=null;stacks=null;backdrop?.Dispose();particles?.Dispose();groundLight?.Dispose();
        backdrop=particles=groundLight=null;
        if(photo!=null)Destroy(photo);if(light!=null)Destroy(light);
        photo=light=null;
    }
}
