using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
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
        internal BattlefieldDecorations? DryFloor;
        internal bool WetFloor;
        private readonly System.Collections.Generic.List<SpriteRenderer> mirrors=new();
        private readonly System.Collections.Generic.Dictionary<SpriteRenderer,(FightObject Actor,SortingGroup? Group)> bodies=new();
        private Predicate<SpriteRenderer>? canReflect;
        private bool Resting(SpriteRenderer source)
        {
            if(!bodies.TryGetValue(source,out var pair)||pair.Actor==null||pair.Actor.ShowRef||pair.Actor.IsZoomActionSource)return false;
            var status=pair.Actor.Status;
            return status!=null&&status.state!=IStatusManager.State.Dead&&status.animatedState==IStatusManager.AnimatedState.Idle&&
                (pair.Group==null||pair.Group.sortingLayerID!=0);
        }
        internal void RefreshMirrors()
        {
            if((DryFloor==null&&!WetFloor)||View==null||!View.isActiveAndEnabled)return;
            mirrors.Clear();bodies.Clear();
            if(Fight.statuses!=null)
                foreach(var body in Fight.statuses.Values)
                    if(body!=null&&body.fatherObject is FightObject actor&&actor!=null&&ReferenceEquals(actor.Status,body)&&
                        (!WetFloor||!actor.ShowRef)&&actor.transform.Find(WetFloor?"body":"Reflection")?.GetComponent<SpriteRenderer>() is SpriteRenderer mirror)
                    {
                        mirrors.Add(mirror);
                        if(WetFloor)bodies[mirror]=(actor,mirror.GetComponent<SortingGroup>());
                    }
            if(WetFloor)View.BindReflections(mirrors,canReflect??=Resting);
            else DryFloor?.UpdateMirrors(mirrors);
        }

        internal void SetEffects(bool reduced,float strength)
        {
            if(Config.Reduced==reduced&&Config.Strength==strength)return;
            if(View!=null)View.SetEffects(reduced,strength);
            Config.Reduced=reduced;Config.Strength=strength;
        }

        internal void Observe(BattleFieldSnapshot state)
        {
            RefreshMirrors();
            Stacks=state.Stacks;
            Revision=state.Revision;
        }
    }
    private readonly BattlefieldTransition<FieldArtwork> field=new();
    private ICareerWorldApi? fieldReader;
    private IDisposable? fieldSubscription;
    private FieldCursor fieldCursor;
    private BattlefieldNotice badgeNotice,sceneryNotice;
    private FieldBadgeSchedule badgeSchedule;
    private long fieldFeedbackVersion;
    private bool fieldDirty;
    private ScopeRef? fieldSettingsScope;
    private (bool Enabled,bool Backdrop,bool Reduced,float Strength) fieldSettings;
    private float fieldRetry;
    private string retrySubject="";
    private GameObject? unsupportedScene;
    private void ReleaseScenery(ScopeRef? scope)
    {
        if(!scope.HasValue||scope.Value.Kind==ScopeKind.Battle&&scope.Equals(battle))
        {
            fieldSubscription?.Dispose();fieldSubscription=null;
            fieldSettingsScope=null;
            fieldDirty=false;fieldRetry=0;unsupportedScene=null;fieldCursor.Reset();badgeSchedule=default;badgeNotice=sceneryNotice=default;DropBadge();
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
    private bool FieldStillHere(FieldArtwork b,bool full=true)=>field.Owns(b)&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&
        battle.Equals(b.Scope)&&scopes.IsLive(b.Scope)&&b.Fight!=null&&!b.Fight.IsFake&&!FightUI.IsReset&&
        CardSceneHistory.Active(b.Fight.fightType)&&
        ReferenceEquals(FightManager.Instance,b.Fight)&&ReferenceEquals(b.Fight.TempVarsMap,b.Epoch)&&
        b.Page!=null&&b.Page.isActiveAndEnabled&&(!full||ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),b.Page))&&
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

    private void PlaySceneryNotice(FieldArtwork art)
    {
        if(art.View==null)return;
        float now=Time.unscaledTime;
        var cue=sceneryNotice.Take(fieldCursor,art.Revision,now);
        if(cue!=FieldCue.None)art.View.Respond(cue,now);
    }
    private void ShowField(FieldArtwork candidate)
    {
        if(candidate.View==null){FieldFallback(candidate);return;}
        bool shown=field.Present(candidate,candidate.View.DrawFirstFrame,ready=>
        {
            Transition("field.ready",ready.Lease,ready.Revision);
            // Release the old suppression and acquire the replacement without yielding a render.
            field.Visible?.View?.RestoreDecorations();
            ready.View!.HideDecorations();
            PlaySceneryNotice(ready);
            ready.View.gameObject.SetActive(true);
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
        if(changed)fieldSettingsScope=null;
        if(!battle.HasValue||!scopes.IsLive(battle.Value)){badgeSchedule=default;DropBadge();field.Clear(ReleaseField);return;}
        using var timing=Diag.Time(log,"field.refresh");
        var scope=battle.Value;
        fieldReader??=careers.BindWorld(owner);
        if(fieldSubscription==null)
        {
            var subscription=fieldReader.ObserveField(scope,_=>fieldDirty=true);
            if(subscription.IsSuccess)fieldSubscription=subscription.Value;
        }
        // A peer can lose its authoritative projection without a replacement snapshot.
        var state=fieldReader.ReadField(scope);
        if(!state.IsSuccess)
        {
            if(fieldCursor.Connected)fieldCursor.Reset();
            badgeSchedule=default;badgeNotice=sceneryNotice=default;
            DropBadge();field.Clear(ReleaseField);fieldRetry=0;return;
        }
        // Opening difficulties and native equipment may both write before the first playable state.
        if(FightManager.Instance is {} opening&&opening.fightType is FightType.Init or FightType.Start)
        {DropBadge();field.Clear(ReleaseField);return;}
        var active=state.Value;
        var before=fieldCursor;
        var cue=careers.ObserveFeedback(scope,active,ref fieldCursor);
        if(before.Session!=fieldCursor.Session||before.Activation!=fieldCursor.Activation)
        {
            badgeSchedule=default;
            field.Visible?.View?.ClearResponse();
            field.Loading?.View?.ClearResponse();
        }
        if(active.Stacks<=0||active.Field.Length==0)
        {DropBadge();field.Clear(ReleaseField);fieldRetry=0;return;}
        float now=Time.unscaledTime;
        badgeNotice.Record(fieldCursor,badgeSchedule.Dispatch(cue,now),now);
        // Scope/setting changes invalidate this snapshot even before a field becomes active.
        // Refresh metrics and the shared badge without repeatedly parsing a disabled profile.
        if(!fieldSettingsScope.Equals(scope))
        {
            fieldSettings=media.SceneryPreferences(scope);
            fieldSettingsScope=scope;
        }
        var config=fieldSettings;
        bool quiet=config.Reduced||!config.Enabled||config.Strength<=0;
        if(quiet)sceneryNotice=default;
        else sceneryNotice.RecordScenery(fieldCursor,cue,now);
        RefreshBadge(scope,active,changed,quiet);
        if(!MediaService.NeedsScenery(config))
        {
            if(field.Visible!=null||field.Loading!=null)field.Clear(ReleaseField);
            fieldRetry=0;return;
        }
        if(field.Visible is {} old&&(!FieldStillHere(old)||!old.View||!old.View!.isActiveAndEnabled))
            field.Clear(ReleaseField);
        if(field.Loading is {} pending&&!FieldStillHere(pending))field.Cancel(ReleaseField);
        // The original artwork may remain visible until another source has loaded.
        // Apply a local motion/brightness change on that frame, without a new lease.
        if(field.Visible is {} shown)
        {
            // If the requested backdrop is still loading over an ambient-only view,
            // blank its effects in place so the replacement request remains alive.
            if(shown.Config.Backdrop&&!config.Backdrop)field.Clear(ReleaseField);
            else shown.SetEffects(config.Reduced,config.Strength);
        }
        var target=field.Loading??field.Visible;
        bool awaitingFrame=field.Loading is {Applied.Length:>0};
        if(!changed&&!awaitingFrame&&target!=null&&target.Subject==active.Field)
        {target.Observe(active);if(field.Visible==target)PlaySceneryNotice(target);return;}
        if(!changed&&retrySubject==active.Field&&Time.unscaledTime<fieldRetry)return;
        if(retrySubject!=active.Field)unsupportedScene=null;
        retrySubject=active.Field;
        var fight=FightManager.Instance;var page=UIManager.Instance?.GetUI<FightUI>("FightUI");var scene=GameApp.Instance?.NowBackground;var camera=Camera.main;
        if(fight==null||fight.IsFake||FightUI.IsReset||!CardSceneHistory.Active(fight.fightType)||
            page==null||!page.isActiveAndEnabled||scene==null||!scene.activeInHierarchy||camera==null||!camera.isActiveAndEnabled||
            BattlefieldDecorations.Ground(scene) is not Transform ground)
        {field.Clear(ReleaseField);return;}
        if(!changed&&unsupportedScene==scene&&retrySubject==active.Field)return;
        unsupportedScene=null;
        var sources=media.PersonalAssets(scope,PresentationSlot.BattlefieldBackdrop,active.Field);
        var choices=sources.Select(media.ScenerySignature).ToArray();
        if(choices.Length==0){field.Clear(ReleaseField);fieldRetry=Time.unscaledTime+1;return;}
        bool Same(FieldArtwork item)=>item.Ground==ground&&
            MediaService.SameScenery(item.Subject,item.Config.Backdrop,item.Candidates,active,config,choices);
        if(field.Visible is {} visible)
        {
            if(Same(visible)){field.Cancel(ReleaseField);visible.Observe(active);PlaySceneryNotice(visible);return;}
            // Never retain a withdrawn or disabled surface while waiting for the next one.
            if(!(visible.Subject==active.Field?choices:FieldChoices(scope,visible.Subject)).Contains(visible.Applied,StringComparer.Ordinal))
                field.Clear(ReleaseField);
        }
        if(field.Loading is {} same&&Same(same))
        {
            same.SetEffects(config.Reduced,config.Strength);
            same.Observe(active);
            if(awaitingFrame)ShowField(same);
            return;
        }
        if(config.Backdrop&&media.Atmosphere(sources[0])?.Layers!=null&&BattlefieldDecorations.Identify(scene)==null)
        {
            field.Clear(ReleaseField);unsupportedScene=scene;
            Diag.For(log,"presentation.scenery-source-unavailable")?.Write(("scene",scene.name),("subject",active.Field),("reason","unrecognized layout"));
            return;
        }
        var ambient=config.Backdrop?null:media.AmbientSource(sources);
        if(!config.Backdrop&&ambient==null)
        {
            field.Clear(ReleaseField);sceneryNotice=default;fieldRetry=Time.unscaledTime+1;return;
        }
        var b=new FieldArtwork{Scope=scope,Subject=active.Field,Fight=fight,Epoch=fight.TempVarsMap,Page=page,Camera=camera,Background=scene,
            Ground=ground,Config=config,Candidates=choices,Lease="field-art/"+(++serial),Stacks=active.Stacks,Revision=active.Revision};
        fieldRetry=0;
        field.Start(b,ReleaseField);
        Diag.Owner(log)?.Measure("field.prepare",1,0);
        Transition("field.prepare",b.Lease,b.Revision);
        bool Live()=>field.Loading==b&&FieldStillHere(b);
        BattleFieldSnapshot? Current()
        {
            if(!Live())return null;
            var stateNow=fieldReader.ReadField(scope);
            if(!stateNow.IsSuccess)return null;
            var latest=media.SceneryPreferences(scope);
            if(latest!=fieldSettings)fieldSettingsScope=null;
            if(!MediaService.SameScenery(b.Subject,b.Config.Backdrop,b.Candidates,stateNow.Value,latest,
                FieldChoices(scope,b.Subject)))return null;
            b.SetEffects(latest.Reduced,latest.Strength);
            if(latest.Reduced||latest.Strength<=0)sceneryNotice=default;
            return stateNow.Value;
        }
        void Miss(bool retry)
        {
            if(field.Loading!=b)return;
            // A failure can also arrive after a change, before the next refresh.
            if(!retry&&Current()!=null){FieldFallback(b);return;}
            field.Cancel(ReleaseField);
            RefreshBindings(MediaRefresh.Field);
        }
        void Place(MediaService.Asset asset,Sprite? sprite,Sprite? atlas)
        {
            if(Current() is not {} currentField){Miss(true);return;}
            b.Observe(currentField);
            var shader=Shader.Find("Sprites/Default");
            var style=media.Atmosphere(asset);
            var decorations=atlas==null?null:BattlefieldDecorations.Identify(scene);
            if(shader==null||b.Config.Backdrop&&(sprite==null||style?.Layers!=null&&(atlas==null||decorations==null)))
            {Miss(false);return;}
            using var mount=Diag.Time(log,"field.mount");
            var go=new GameObject("Aura.BattlefieldArtwork");
            go.SetActive(false);
            try
            {
                go.transform.SetParent(b.Background.transform,false);
                b.View=go.AddComponent<SceneryBackdrop>();
                var view=b.View;
                string metric=style?.Motif switch
                {
                    BattlefieldMotif.Embers=>"field.frame.embers",
                    BattlefieldMotif.Petals=>"field.frame.petals",
                    BattlefieldMotif.Stars=>"field.frame.stars",
                    _=>"field.frame.other"
                };
                view.MeasuredFrame=()=>
                {
                    using var tick=Diag.Time(log,metric);
                    return view.DrawFrame();
                };
                b.View.Initialize(go.transform,shader,sprite,b.Camera,b.Ground,style,b.Config.Backdrop,b.Config.Reduced,b.Config.Strength,
                    ()=>FieldStillHere(b,false),()=>b.Stacks);
                if(atlas!=null)
                {
                    b.View.SetLayers(go.transform,shader,atlas.texture,decorations!);
                    if(style?.Layers?.Details.Count>0)
                    {
                        b.WetFloor=true;b.View.Activated=b.RefreshMirrors;
                    }
                    else if(scene.name=="BalancedHolySee"&&style?.Layers?.ReflectiveFloor==false)
                    {
                        b.DryFloor=decorations;
                        b.View.Activated=b.RefreshMirrors;
                    }
                }
                b.Applied=media.ScenerySignature(asset);
                b.AssetId=asset.Id;
                b.FirstFrameDeadline=Time.unscaledTime+2;
                ShowField(b);
            }
            catch(Exception error)
            {
                if(b.View==null)UnityEngine.Object.Destroy(go);
                Diag.For(log,"presentation.scenery-source-unavailable")?.Write(("subject",b.Subject),("reason",error.GetBaseException()));
                Miss(false);
            }
        }
        if(!config.Backdrop)
        {
            // Ambient-only playback has no use for either large texture.
            Place(ambient!,null,null);return;
        }
        ProbeScenery(scope,PresentationSlot.BattlefieldBackdrop,b.Subject,b.Lease,Live,(asset,sprite)=>
        {
            if(media.Atmosphere(asset)?.Layers is not {} layers){Place(asset,sprite,null);return;}
            var sheet=media.SceneryAtlas(scope,asset,layers);
            if(sheet==null){Miss(false);return;}
            player.Probe(sheet,b.Lease,ok=>
            {
                if(!Live()){Miss(true);return;}
                if(media.SceneryAtlas(scope,asset,layers)?.Identity!=sheet.Identity){Miss(true);return;}
                if(!ok||player.SpriteFor(sheet) is not Sprite atlas){Miss(false);return;}
                Place(asset,sprite,atlas);
            });
        },()=>Miss(false),()=>Miss(true));
    }
}

internal sealed partial class SceneryBackdrop : MonoBehaviour
{
    private Camera? viewCamera;
    private Transform? ground;
    private Texture? image;
    private Rect imageRegion;
    private Material? photo,light;
    private SceneryMesh? backdrop,particles,groundLight;
    private LayeredScenery? layers;
    private BattlefieldReflections? reflections;
    internal void BindReflections(System.Collections.Generic.List<SpriteRenderer> sources,Predicate<SpriteRenderer> visible)
    {
        if(layers?.Programmable!=true||photo==null||style==null||backdrop==null||sources.Count==0&&reflections==null)return;
        reflections??=new BattlefieldReflections(backdrop.Parent,photo.shader,(int)style.Motif,reduced,intensity);
        reflections.Bind(sources,visible);
    }
    internal void SetLayers(Transform container,Shader shader,Texture atlas,BattlefieldDecorations decorations)
    {
        if(!background||style?.Layers==null||viewCamera==null||layers!=null)throw new InvalidOperationException("Missing layered field.");
        layers=new LayeredScenery(container,shader,photo!,atlas,style.Layers,style.Motif,decorations,viewCamera.transform.position.x,reduced,intensity);
    }
    internal void HideDecorations()=>layers?.Decorations.Hide();
    internal void RestoreDecorations()=>layers?.Decorations.Restore();
    internal Action? Activated;
    // The isolated editor and preview do not load the host diagnostics or Harmony.
    internal Func<bool>? MeasuredFrame;
    private void OnEnable()
    {
        if(layers!=null&&live!=null&&live()){HideDecorations();Activated?.Invoke();}
    }
    private void OnDisable()=>RestoreDecorations();
    private BattlefieldAtmosphere? style;
    private Color primary,accent;
    private bool reduced,background;
    private float intensity,pulse,clock,nextFrame;
    private Func<bool>? live;
    private Func<int>? stacks;

    internal void Initialize(Transform container,Shader shader,Sprite? sprite,Camera camera,Transform floor,BattlefieldAtmosphere? atmosphere,bool paint,bool quiet,float strength,
        Func<bool> alive,Func<int> level)
    {
        viewCamera=camera;ground=floor;style=atmosphere;reduced=quiet;background=paint;intensity=strength;live=alive;stacks=level;
        if(sprite!=null){image=sprite.texture;imageRegion=sprite.textureRect;}
        if(background)
        {
            photo=new Material(shader){mainTexture=image};
            backdrop=new SceneryMesh("Backdrop",container,photo,"background",100,true);
        }
        if(style!=null&&style.Motif!=BattlefieldMotif.None)
        {
            ColorUtility.TryParseHtmlString(style.PrimaryColor,out primary);ColorUtility.TryParseHtmlString(style.AccentColor,out accent);
            light=new Material(shader){mainTexture=Texture2D.whiteTexture};
            particles=new SceneryMesh("Atmosphere",container,light,"foreground",100,true,800,1296);
            groundLight=new SceneryMesh("Ground light",container,light,"middleground",85,true,1536,4096);
        }
        pulse=clock=nextFrame=0;motion=default;lastLevel=-1;
    }
    internal void SetEffects(bool quiet,float strength)
    {
        strength=Mathf.Clamp01(strength);
        if(reduced==quiet&&intensity==strength)return;
        if(quiet||strength<=0)ClearResponse();
        if(reduced!=quiet)bounds=default; // Parallax and lens-dependent anchors must also reset.
        reduced=quiet;intensity=strength;lastLevel=-1;
        layers?.SetEffects(quiet,strength);
        reflections?.SetEffects(quiet,strength);
    }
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
        if(live==null||!live()||!(MeasuredFrame?.Invoke()??DrawFrame()))gameObject.SetActive(false);
    }
    internal bool DrawFrame()=>Draw(false);
    private bool Draw(bool force)=>DrawAt(force,Time.unscaledTime);
    private bool DrawAt(bool force,float now)
    {
        if(viewCamera==null||background&&image==null||ground==null)return false;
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
        int level=stacks?.Invoke()??1;
        var landing=ground.position;
        if(layers!=null)
        {
            if(!layers.Draw(backdrop!,bounds,level,landing.y,moving))return false;
        }
        else if(moving&&backdrop!=null)
        {
            float ratio=imageRegion.width/imageRegion.height,screen=bounds.width/bounds.height;
            var crop=ratio>screen?new Rect((1-screen/ratio)/2,0,screen/ratio,1):new Rect(0,(1-ratio/screen)/2,1,ratio/screen);
            crop=new Rect((imageRegion.x+imageRegion.width*crop.x)/image!.width,(imageRegion.y+imageRegion.height*crop.y)/image.height,
                imageRegion.width*crop.width/image.width,imageRegion.height*crop.height/image.height);
            backdrop.Clear();backdrop.Quad(bounds,Color.white,Color.white,crop);backdrop.Commit();
        }
        if(reflections!=null&&layers!=null)reflections.Draw(landing.y,layers.WaterLine,Pixel,reduced?0:now);
        if(style==null||particles==null||groundLight==null)return true;
        bool redraw=lastLevel!=level||moving||lastGround!=landing;
        if(!redraw&&(reduced||intensity==0||now+.0001f<nextFrame))return true;
        lastGround=landing;lastLevel=level;
        clock=reduced?0:now;nextFrame=now+1f/30;
        float strength=intensity*Mathf.Clamp01(.4f+.6f*level/Math.Max(1,style.Motif switch
        {
            BattlefieldMotif.Stars=>1,
            BattlefieldMotif.Petals=>style.Layers?.Details.Count??5,
            _=>style.Layers?.MarkCenters.Count??9
        }));
        float travel=motion.Settle.Progress(clock,1.08f);
        pulse=Envelope(travel);
        layers?.Animate(clock,level,pulse,travel);
        if(intensity<=0)
        {
            // A preview slider may cross zero while the background stays bound.
            particles.Empty();groundLight.Empty();return true;
        }
        DrawAir(bounds,strength);
        DrawGround(lastGround,strength,travel);
        return true;
    }
    private void OnDestroy()=>ReleaseResources();
    // A never-activated GameObject may not receive OnDestroy after a failed first frame.
    internal void ReleaseResources()
    {
        live=null;stacks=null;Activated=null;MeasuredFrame=null;
        reflections?.Dispose();reflections=null;
        layers?.Dispose();layers=null;
        backdrop?.Dispose();particles?.Dispose();groundLight?.Dispose();
        backdrop=particles=groundLight=null;
        if(Application.isPlaying){if(photo!=null)Destroy(photo);if(light!=null)Destroy(light);}
        else {if(photo!=null)DestroyImmediate(photo);if(light!=null)DestroyImmediate(light);}
        photo=light=null;
    }
}
