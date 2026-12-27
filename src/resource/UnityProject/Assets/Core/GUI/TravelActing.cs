#nullable enable
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public sealed partial class Walker
        {
            int gesture=-1,released=-1;
            WorldArt spell;
            bool castLeft,aimed;
            float lit,preparation;
            public int GestureFrame=>gesture;
            public WorldArt Casting=>spell;
            public bool CastLeft=>castLeft;
            internal void SpellLight(Vector2 source,int hue,float strength)
            {
                // The torso and moving skirt can be facing different ways. Use one local
                // light in actor space for both surfaces, including across the waist seam.
                Figure.SpellLight(source,hue,strength);
                upper?.SpellLight(source,hue,strength);
            }
            public void BeginRecovery(int frame,WorldArt art=WorldArt.Strike,bool left=false)
            {
                released=frame>=1&&frame<=6?frame:-1;spell=art;castLeft=left;aimed=true;
            }
            internal void FaceMirror(float target)
            {
                if(released>=0||response>=0)return;
                float delta=target-Body.anchoredPosition.x;
                if(aimed&&Mathf.Abs(delta)<=18)return;
                aimed=true;
                if(castLeft==(delta<0))return;
                castLeft=delta<0;
                if(!wasMoving&&gesture<0)DrawPose();
            }
            internal void Recover(float age)
            {
                if(ReactAt(age))return;
                if(released<0)return;
                int pose=age<.067f?released:age<.147f&&released>=3?3:age<.265f?7:age<.345f?0:-1;
                if(spell==WorldArt.Nova&&age>=.067f&&pose==3)pose=7;
                if(wasMoving||pose<0)released=-1;
                Gesture(released<0?-1:pose,released<0?0:Mathf.InverseLerp(.31f,0,age),spell);
            }
            internal void Gesture(int frame,float energy=0,WorldArt art=WorldArt.Strike,float prepare=0)
            {
                if(frame<0&&gesture<0&&prepare<=0&&preparation<=0)return;
                preparation=prepare;
                spell=art;gesture=frame;lit=frame<0?0:energy;
                DrawPose();
            }
            // Use the actor's own palm rather than an offset from the moving floor.
            (WorldGesture sheet,int frame) CastPose()
            {
                var clips=sheets.Gait.Clips;
                if(gesture==7)return (sheets.Gait.Cast,7);
                if(gesture==0)return (clips[WorldClip.Spells],0);
                if(spell==WorldArt.Nova)
                {
                    // Hold both hands overhead through the windup. The drive down is the
                    // release, not another single-handed cast spliced into the lift.
                    return (clips[WorldClip.Solstice],gesture<2?0:gesture<3?1:gesture<5?2:3);
                }
                if(gesture==1)return (sheets.Gait.Cast,1);
                return spell switch
                {
                    WorldArt.Frost=>(clips[WorldClip.Spells],gesture<5?1:2),
                    WorldArt.Mend=>(clips[WorldClip.Spells],gesture<4?6:7),
                    WorldArt.Ward=>(clips[WorldClip.Spells],gesture<4?3:4),
                    WorldArt.Repeat=>(clips[WorldClip.Spells],5),
                    _=>(sheets.Gait.Cast,gesture)
                };
            }
            Vector2 Frame(TravelLitSprite part,Texture texture,int x,int y,int w,int h,int cx,int sole,int palmX,int palmY,
                bool flip,float lift,int layer,TravelBalance balance=default)
            {
                // Split on the belt for stride casts. Both layers keep the same local waist and follow the foot.
                float unit=276f/h;
                float bottom=layer>0?105:-(h-sole)*unit;
                float top=layer<0?133:sole*unit;
                var rect=part.rectTransform;
                part.texture=texture;
                part.uvRect=new Rect((x+.5f)/texture.width,1-(y+sole-bottom/unit-.5f)/texture.height,
                    (w-1f)/texture.width,((top-bottom)/unit-1)/texture.height);
                rect.pivot=new Vector2(cx/(float)w,-bottom/(top-bottom));
                rect.localScale=new Vector3(flip?-1:1,1,1);
                rect.sizeDelta=new Vector2(w*unit,top-bottom);
                rect.anchoredPosition=Vector2.up*lift;
                float sign=flip?-1:1;
                var motion=new TravelRig(breath,wind*sign,drift*sign,brake*TravelMotor.Axis(Facing).x*sign,
                    moving>0?Mathf.Sin(cycle*4*Mathf.PI)*(1-flight):0,lit,layer,balance);
                part.Pose(motion);
                void Copy(TravelProjection? projection)
                {
                    if(projection==null)return;
                    projection.texture=texture;projection.uvRect=part.uvRect;
                    projection.rectTransform.sizeDelta=rect.sizeDelta;
                    projection.rectTransform.pivot=rect.pivot;
                    projection.Pose(motion,lift);
                }
                if(part==Figure){Copy(shadow);Copy(mirrorImage);}else Copy(upperShadow);
                var palm=motion.Point(new Vector2((palmX-cx)*unit,(sole-palmY)*unit));
                return new Vector2(palm.x*sign,palm.y+lift);
            }
            void DrawPose()
            {
                bool left=WorldGait.Mirrored(look);
                var view=WorldGait.Cycle(look,false);
                bool horizontal=view==WorldClip.WalkSide;
                bool turning=look!=Facing;
                bool preparing=gesture<0&&preparation>0&&response<0;
                bool walking=wasMoving||coast>.04f&&touch<0;
                bool split=walking&&(gesture>=0||preparing)&&upper!=null&&response<0;
                if(upper!=null&&split!=upper.gameObject.activeSelf)
                {
                    upper.gameObject.SetActive(split);upperShadow!.gameObject.SetActive(split);
                }
                float lift=flight*(20+3*Mathf.Sin(clock*4.3f));
                float headLift=lift;
                shoeX=0;
                void Clip(WorldClip id,int index,bool mirror=false,TravelBalance balance=default)
                {
                    var f=sheets.Gait.Clips[id].Frames[index];
                    hand=Frame(Figure,sheets.For(id),f.Left,f.Top,f.Width,f.Height,f.Center,f.Sole,f.HandX,f.HandY,
                        mirror,lift,split?-1:0,balance);
                }
                void Still()
                {
                    var stride=sheets.Gait.For(look);
                    int k=Mathf.Repeat(clock+phase+1.15f,3.9f)<.11f?1:0;
                    var (cx,sole)=stride.Pivots[k];
                    hand=Frame(Figure,sheets.For(look),k%stride.Columns*stride.Width,k/stride.Columns*stride.Height,
                        stride.Width,stride.Height,cx,sole,cx+56,sole-219,left,lift,split?-1:0);
                }
                void Step()
                {
                    var direction=look;
                    float gait=cycle;
                    bool run=running||flight>.12f;
                    if(split)
                    {
                        // When retreating, first open the hips towards the camera, then put
                        // the leading foot down backwards. Never sew opposite profiles together.
                        var axis=TravelMotor.Axis(look);
                        if(Mathf.Abs(axis.x)<.1f)direction=WorldFacing.Front;
                        else if((axis.x<0)!=castLeft)
                        {
                            direction=preparation<.55f&&preparing?WorldFacing.Front:
                                castLeft?WorldFacing.FrontLeft:WorldFacing.FrontRight;
                            gait=Mathf.Repeat(.5f-cycle,1);
                        }
                    }
                    if(wasAloft&&horizontal)
                    {
                        Clip(WorldClip.Turn,7,left,new TravelBalance(new Vector2(0,7)));
                        return;
                    }
                    var id=WorldGait.Cycle(direction,run);
                    var track=sheets.Gait.Clips[id];
                    int key=Mathf.Min(11,(int)(gait*12));
                    if(wasAloft)key=5;
                    var registration=Stride(track,key,gait,direction,run,Body.localScale.y,ref lift);
                    Clip(id,key,WorldGait.Mirrored(direction),registration);
                }
                if(ReceivingEcho&&response==5&&responseSheet==WorldClip.Spells)
                {
                    var f=sheets.Gait.Cast.Frames[3];
                    hand=Frame(Figure,sheets.Casting,f.Left,f.Top,f.Width,f.Height,f.Center,f.Sole,f.HandX,f.HandY,false,0,0);
                }
                else if(response>=0)Clip(responseSheet,response,castLeft&&!ReceivingEcho,
                    new TravelBalance(new Vector2(-14*recoil,-6*recoil)));
                else if(gesture<0||split)
                {
                    if(touch>=0&&!wasMoving)Clip(WorldClip.Touch,touch);
                    else if(walking||flight>.02f)
                    {
                        if(!split&&turning&&flight<.1f&&view==WorldClip.WalkFront)Clip(WorldClip.Turn,6,left,new TravelBalance(new Vector2(0,9)));
                        else if(!split&&turning&&moving<.15f&&speed<200&&(view==WorldClip.WalkNear||view==WorldClip.WalkAway))
                            Clip(WorldClip.Turn,view==WorldClip.WalkAway?2:0,left);
                        else if(!split&&horizontal&&moving>0&&moving<.046f)Clip(WorldClip.Turn,4,left);
                        else Step();
                    }
                    else if(brake>.08f&&horizontal)
                    {
                        float flex=Mathf.Sin(Mathf.PI*brake);
                        Clip(WorldClip.Turn,5,left,new TravelBalance(new Vector2(5*brake,10-5*flex-compression)));
                    }
                    else if(scene.arena&&real)
                    {
                        bool lookLeft=castLeft;
                        if(arrival>.31f)Clip(WorldClip.Turn,0,lookLeft);
                        else if(arrival>.18f)Clip(WorldClip.Turn,4,lookLeft);
                        else if(tired&&Mathf.Repeat(clock+phase,5)<1.2f)Clip(WorldClip.Solstice,7,lookLeft);
                        else Clip(WorldClip.Spells,0,lookLeft);
                    }
                    else if(idle==8)Clip(WorldClip.Turn,3,left);
                    else if(idle>=0)Clip(WorldClip.Leisure,idle,left,new TravelBalance(new Vector2(0,-7)));
                    else if(horizontal)Clip(WorldClip.Turn,1,left);
                    else if(view==WorldClip.WalkNear)Clip(WorldClip.Turn,0,left);
                    else if(view==WorldClip.WalkAway)Clip(WorldClip.Turn,2,left);
                    else Still();
                }
                if(preparing)
                {
                    bool reverse=walking&&Mathf.Abs(TravelMotor.Axis(look).x)>.1f&&left!=castLeft;
                    int index=reverse&&preparation<.67f?6:0;
                    var f=sheets.Gait.Clips[WorldClip.Turn].Frames[index];
                    hand=Frame(split?upper!:Figure,sheets.For(WorldClip.Turn),f.Left,f.Top,f.Width,f.Height,
                        f.Center,f.Sole,f.HandX,f.HandY,reverse&&preparation<.34f?left:castLeft,lift,split?1:0,
                        new TravelBalance(new Vector2(0,(index==6?9:0)-4*Mathf.Sin(Mathf.PI*preparation))));
                }
                else if(gesture>=0&&response<0)
                {
                    var (sheet,k)=CastPose();
                    var f=sheet.Frames[k];
                    var tex=sheet==sheets.Gait.Cast?sheets.Casting:sheets.For(spell==WorldArt.Nova&&gesture!=0?WorldClip.Solstice:WorldClip.Spells);
                    float push=released<0?TravelInk.Bell(Mathf.InverseLerp(.62f,.90f,lit)):0;
                    float draw=released<0?TravelInk.Bell(Mathf.InverseLerp(.24f,.64f,lit)):0;
                    float weight=spell==WorldArt.Nova?1.4f:spell==WorldArt.Strike?1:.58f;
                    var drive=new Vector2(3+weight*(7*push-4*draw),
                        weight*((spell==WorldArt.Nova?4:-3)*draw-4*push));
                    hand=Frame(split?upper!:Figure,tex,f.Left,f.Top,f.Width,f.Height,f.Center,f.Sole,f.HandX,f.HandY,
                        castLeft,lift,split?1:0,new TravelBalance(drive));
                }
                clearance=lift;
                Attire(headLift);LightAtFeet(At,clock);
            }
            void LightAtFeet(Vector2 position,float clock)
            {
                float lamp=scene.Illumination(position);
                float x=position.x,y=position.y;
                float door=scene.layered?Mathf.Clamp01(1-TravelMotor.Ground(position-new Vector2(.1f,.927f)).magnitude/322):0;
                float mirror=scene.ice?Mathf.Clamp01(1-TravelMotor.Ground(position-scene.entrance).magnitude/500):0;
                float band=(x-.27f*y);
                float sun=scene.layered?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.41f,.77f,band)):0;
                float pool=Mathf.Max(door,Mathf.Max(lamp,mirror*(.19f+.81f*scene.illuminate)));
                float light=Mathf.Max(Mathf.Max(pool,sun),Mathf.Max(lit,flight*.55f));
                float direction=scene.ice?.72f:scene.layered?-.55f:-.26f;
                if(lamp>0&&scene.Post.HasValue)
                    direction=Mathf.Lerp(direction,Mathf.Clamp((x-scene.Post.Value.x)*10,-1,1),lamp);
                if(door>0)direction=Mathf.Lerp(direction,.72f,door);
                float facing=Figure.rectTransform.localScale.x;
                var blue=scene.ice?new Color(.76f,.86f,1):scene.arena?new Color(.96f,.90f,.96f):new Color(.84f,.86f,1);
                if(scene.indoor)blue=new Color(1,.88f,.72f);
                var tint=Color.Lerp(blue,new Color(1,.91f,.76f),light);
                if(rim>0)
                {
                    direction=Mathf.Lerp(direction,throwDirection*.83f,rim);
                    tint=Color.Lerp(tint,new Color(.56f,.58f,.79f),rim*.55f);
                    light=Mathf.Max(light,.42f*rim);
                }
                Figure.Rim(rimColor,rim,underlight);
                upper?.Rim(rimColor,rim,underlight);
                Figure.color=daylight;
                Figure.Illuminate(tint,light,direction*facing,scene.ice);
                if(shadow==null)return;
                var scaled=Vector3.Scale(Figure.rectTransform.localScale,Body.localScale);
                float suspended=Mathf.SmoothStep(0,1,clearance/24);
                float density=(scene.arena?.34f:.32f)+.23f*light+.2f*rim;
                float length=scene.ice?.38f:.22f+light*.1f+.10f*rim;
                shadow.Place(direction*facing,length);
                shadow.color=new Color(.038f,.032f,.1f,density*(1-.38f*suspended));
                shadow.rectTransform.anchoredPosition=Body.anchoredPosition;
                shadow.rectTransform.localScale=scaled;
                if(upper!=null&&upper.gameObject.activeSelf)
                {
                    upper.color=daylight;
                    float sign=upper.rectTransform.localScale.x;
                    upper.Illuminate(tint,light,direction*sign,scene.ice);
                    upperShadow!.Place(direction*sign,length);
                    upperShadow.color=shadow.color;
                    upperShadow.rectTransform.anchoredPosition=Body.anchoredPosition;
                    upperShadow.rectTransform.localScale=Vector3.Scale(upper.rectTransform.localScale,Body.localScale);
                }
                if(mirrorImage!=null)
                {
                    bool wet=Puddle(position);
                    mirrorImage.Place(0,scene.ice?.76f:wet?.67f:.44f);
                    mirrorImage.Ripple(clock,scene.ice?.42f:wet?2.3f:1.2f);
                    mirrorImage.color=new Color(.69f,.77f,.98f,scene.ice?.51f:wet?.54f:.17f);
                    mirrorImage.rectTransform.anchoredPosition=Body.anchoredPosition;
                    mirrorImage.rectTransform.localScale=scaled;
                }
                // A large soft penumbra stays on the ground. The small contact patch
                // belongs under the planted shoe and disappears when the sole is airborne.
                float support=1-Mathf.SmoothStep(0,1,clearance/8);
                shade.rectTransform.anchoredPosition=new Vector2(12*direction,-4*lamp);
                shade.rectTransform.localScale=Vector3.one*(1+.24f*suspended);
                shade.color=new Color(.075f,.046f,.13f,Mathf.Lerp(.59f,.23f,suspended));
                soleShade.rectTransform.anchoredPosition=new Vector2(shoeX,0);
                soleShade.color=new Color(.068f,.035f,.10f,(wasMoving||coast>0?.72f:.81f)*support);
            }
        }
    }

    // Illuminate the character's feet, upper body and light-facing edge independently.
    public sealed class TravelLitSprite:RawImage
    {
        Color baseLight=Color.white;
        float strength,side;
        bool cold;
        Vector2 palm;
        Color spellColor;
        float spellPower;
        float rimPower,spill;
        Color rim;
        internal void Rim(Color tint,float power,float ground)
        {
            if(rimPower<=0&&power<=0)return;
            rim=tint;rimPower=power;spill=ground;SetVerticesDirty();
        }
        internal void SpellLight(Vector2 hand,int hue,float power)
        {
            if(spellPower<=0&&power<=0)return;
            palm=hand;spellColor=SceneFrame.Tint(hue);spellPower=power;
            SetVerticesDirty();
        }
        public void Illuminate(Color local,float light,float direction,bool ice)
        {
            if(baseLight==local&&Mathf.Abs(light-strength)<.006f&&Mathf.Abs(side-direction)<.006f&&cold==ice)return;
            baseLight=local;strength=light;side=direction;cold=ice;SetVerticesDirty();
        }
        TravelRig rig;
        internal void Pose(TravelRig motion){rig=motion;SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var bounds=rectTransform.rect;
            var uv=uvRect;
            const int columns=10,rows=18;
            var warm=cold&&strength<.2f?new Color(.85f,.93f,1):new Color(1,.93f,.76f);
            var source=new Vector2(palm.x*rectTransform.localScale.x,palm.y-rectTransform.anchoredPosition.y);
            var low=baseLight*(.82f+.14f*strength);
            var high=Color.Lerp(baseLight,Color.white,.62f);
            for(int j=0;j<=rows;j++)
            {
                float v=j/(float)rows;
                float y=bounds.yMin+v*bounds.height;
                var baseTint=Color.Lerp(low,high,Mathf.InverseLerp(0,211,y));
                for(int i=0;i<=columns;i++)
                {
                    float u=i/(float)columns;
                    var point=rig.Point(new Vector2(bounds.xMin+u*bounds.width,y));
                    var tint=Color.Lerp(baseTint,warm,Mathf.Clamp01(-side*point.x*.023f)*(.18f+.59f*strength));
                    if(rimPower>0)
                    {
                        float edge=Mathf.Clamp01(-side*point.x*.016f+.18f);
                        float top=Mathf.InverseLerp(180,248,y);
                        float reflected=spill*Mathf.InverseLerp(118,4,y);
                        tint=Color.Lerp(tint,rim,.60f*reflected+rimPower*(.53f*edge+.23f*top));
                    }
                    if(spellPower>0)
                    {
                        float range=Mathf.Clamp01(1-(point-source).sqrMagnitude/(145*145));
                        float reflection=range*range*spellPower;
                        // A small colored bounce on the sleeve and hair. Keep facial highlights neutral.
                        float face=Mathf.InverseLerp(24,62,(point-new Vector2(0,201)).magnitude);
                        tint=Color.Lerp(tint,spellColor,reflection*(.11f+.48f*face));
                    }
                    tint.a=rig.Opacity(y);
                    int n=vh.currentVertCount;
                    vh.AddVert(point,color*tint,new Vector2(uv.xMin+u*uv.width,uv.yMin+v*uv.height));
                    if(i==0||j==0)continue;
                    vh.AddTriangle(n-columns-2,n-columns-1,n);vh.AddTriangle(n-columns-2,n,n-1);
                }
            }
        }
    }
}
