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
        internal string Subject="",Lease="";
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal FightUI Page=null!;
        internal GameObject Background=null!;
        internal Camera Camera=null!;
        internal SceneryBackdrop? View;
        internal bool LostField;
        internal int Stacks;
        internal long Revision;
    }
    private FieldArtwork? fieldArt;
    private ICareerWorldApi? fieldReader;
    private long artworkResources=-1;
    private void ReleaseScenery(ScopeRef? scope)
    {
        if(fieldArt!=null&&(!scope.HasValue||scope.Value.Equals(fieldArt.Scope)))DropFieldArtwork();
        foreach(var b in mapArt.Values.Where(v=>!scope.HasValue||scope.Value.Equals(v.Scope)).ToArray())DropMapArtwork(b);
        if(!scope.HasValue||scope.Value.Kind==ScopeKind.Adventure){mapAnchors.Clear();changedMapOwners.Clear();mapCandidates.Clear();awaitingMap.Clear();scannedMap=null;}
    }
    private void DropFieldArtwork()
    {
        var b=fieldArt;fieldArt=null;if(b==null)return;
        string lease=b.Lease;b.Lease="";
        if(b.View!=null){b.View.gameObject.SetActive(false);UnityEngine.Object.Destroy(b.View.gameObject);}
        if(lease.Length!=0)player.Stop(lease);
    }
    private bool FieldStillHere(FieldArtwork b)=>ReferenceEquals(fieldArt,b)&&owner.HasLocalPlayer&&scopes.IsLive(b.Scope)&&
        b.Fight!=null&&!b.Fight.IsFake&&!FightUI.IsReset&&b.Fight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&
        ReferenceEquals(FightManager.Instance,b.Fight)&&ReferenceEquals(b.Fight.TempVarsMap,b.Epoch)&&
        b.Page!=null&&b.Page.isActiveAndEnabled&&ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),b.Page)&&
        b.Background!=null&&b.Background.activeInHierarchy&&ReferenceEquals(GameApp.Instance?.NowBackground,b.Background)&&
        b.Camera!=null&&b.Camera.isActiveAndEnabled&&ReferenceEquals(Camera.main,b.Camera);
    private void RefreshScenery(bool changed)
    {
        if(artworkResources!=media.SceneryResourceRevision){artworkResources=media.SceneryResourceRevision;changed=true;}
        RefreshMapArtwork(changed);
        if(changed||fieldArt!=null&&(fieldArt.LostField||!FieldStillHere(fieldArt)))DropFieldArtwork();
        if(!battle.HasValue||!scopes.IsLive(battle.Value)){DropFieldArtwork();return;}
        fieldReader??=careers.BindWorld(owner);var state=fieldReader.ReadField(battle.Value);
        if(!state.IsSuccess||state.Value.Stacks<=0||state.Value.Field.Length==0){DropFieldArtwork();return;}
        var active=state.Value;
        if(fieldArt!=null&&fieldArt.Subject==active.Field&&fieldArt.Scope.Equals(battle.Value))
        {
            fieldArt.Stacks=active.Stacks;
            if(active.Revision!=fieldArt.Revision){fieldArt.Revision=active.Revision;fieldArt.View?.Pulse();}
            return;
        }
        DropFieldArtwork();
        var config=media.SceneryPreferences(battle.Value);
        var fight=FightManager.Instance;var page=UIManager.Instance?.GetUI<FightUI>("FightUI");var scene=GameApp.Instance?.NowBackground;var camera=Camera.main;
        if(!config.Enabled||fight==null||fight.IsFake||page==null||!page.isActiveAndEnabled||scene==null||!scene.activeInHierarchy||camera==null||
            scene.transform.Find("com/groundPos")==null)return;
        var b=new FieldArtwork{Scope=battle.Value,Subject=active.Field,Fight=fight,Epoch=fight.TempVarsMap,Page=page,Camera=camera,Background=scene,
            Lease="field-art/"+(++serial),Stacks=active.Stacks,Revision=active.Revision};
        fieldArt=b;
        ProbeScenery(b.Scope,PresentationSlot.BattlefieldBackdrop,b.Subject,b.Lease,()=>FieldStillHere(b),(asset,sprite)=>
        {
            var currentField=fieldReader.ReadField(b.Scope);
            if(!currentField.IsSuccess||currentField.Value.Field!=b.Subject||currentField.Value.Stacks<=0)
            {b.LostField=true;return;}
            var shader=Shader.Find("Sprites/Default");if(shader==null)return;
            var go=new GameObject("Aura.BattlefieldArtwork");
            go.transform.SetParent(b.Background.transform,false);
            b.View=go.AddComponent<SceneryBackdrop>();
            bool Live()
            {
                if(!FieldStillHere(b)){b.LostField=true;return false;}
                var v=fieldReader.ReadField(b.Scope);
                if(v.IsSuccess&&v.Value.Field==b.Subject&&v.Value.Stacks>0)return true;
                b.LostField=true;return false;
            }
            b.View.Initialize(shader,sprite,b.Camera,b.Background.transform.Find("com/groundPos"),media.Atmosphere(asset),
                config.Backdrop,config.Reduced,config.Strength,Live,()=>b.Stacks);
            media.Actual(b.Scope,PresentationSlot.BattlefieldBackdrop,b.Subject,asset.Id);
        });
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
    private void LateUpdate()
    {
        if(live==null||!live()){gameObject.SetActive(false);return;}
        if(viewCamera==null||image==null||ground==null||!OnPlane(viewCamera,0,0,out var min)||!OnPlane(viewCamera,1,1,out var max))return;
        float w=max.x-min.x,h=max.y-min.y;if(w<.01f||h<.01f||w>10000f||h>10000f)return;
        var bounds=new Rect(min.x,min.y,w,h);
        if(backdrop!=null)
        {
            float ratio=imageRegion.width/imageRegion.height,screen=w/h;
            var crop=ratio>screen?new Rect((1-screen/ratio)/2,0,screen/ratio,1):new Rect(0,(1-ratio/screen)/2,1,ratio/screen);
            crop=new Rect((imageRegion.x+imageRegion.width*crop.x)/image.width,(imageRegion.y+imageRegion.height*crop.y)/image.height,
                imageRegion.width*crop.width/image.width,imageRegion.height*crop.height/image.height);
            backdrop.Clear();backdrop.Quad(bounds,Color.white,Color.white,crop);backdrop.Commit();
        }
        float now=Time.unscaledTime;if(now<nextFrame||style==null||particles==null||groundLight==null)return;
        clock=reduced?0:now;nextFrame=now+(reduced?1f/12:1f/30);
        float strength=intensity*Mathf.Clamp01(.4f+.12f*(stacks?.Invoke()??1));pulse=reduced?0:Mathf.Max(0,pulse-1f/27);
        DrawAir(bounds,strength);DrawGround(ground.position,w,strength);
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
    private void OnDestroy()
    {
        live=null;stacks=null;backdrop?.Dispose();particles?.Dispose();groundLight?.Dispose();
        if(photo!=null)Destroy(photo);if(light!=null)Destroy(light);
    }
}
