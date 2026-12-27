#nullable enable
using System;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        // One sheet set per street. Only the pose, phase and transform are per player.
        public sealed class Sheets
        {
            public readonly WorldGait Gait;
            readonly Func<string,Texture> load;
            readonly System.Collections.Generic.Dictionary<string,Texture> loaded=new System.Collections.Generic.Dictionary<string,Texture>();
            public Sheets(WorldGait gait,Func<string,Texture> load)
            {
                Gait=gait;this.load=load;
            }
            // Keep the lease in the owning page. Only resolve the first frame actually used by this party.
            Texture Open(string path,int width,int height)
            {
                if(loaded.TryGetValue(path,out var sheet))return sheet;
                sheet=load(path);
                if(sheet.width!=width||sheet.height!=height)throw new ArgumentException("Motion sheet bounds "+path);
                loaded.Add(path,sheet);return sheet;
            }
            public Texture Casting=>Open(Gait.Cast.Atlas,Gait.Cast.Width,Gait.Cast.Height);
            public Texture For(WorldClip clip)
            {
                var track=Gait.Clips[clip];return Open(track.Atlas,track.Width,track.Height);
            }
            public Texture For(WorldFacing facing)
            {
                var track=Gait.For(facing);
                return Open(track.Atlas,track.Columns*track.Width,track.Pivots.Count/track.Columns*track.Height);
            }
        }
        public sealed partial class Walker
        {
            public readonly RectTransform Body,Caption;
            public readonly TravelLitSprite Figure;
            public void Tint(Color color){Figure.color=color;if(upper!=null)upper.color=color;}
            public Vector2 At {get;private set;}
            public WorldFacing Facing {get;private set;}
            readonly TravelWorldView scene;
            readonly Sheets sheets;
            readonly float phase;
            readonly HouseAura shade,soleShade;
            readonly Color daylight;
            readonly TravelProjection? shadow,mirrorImage;
            readonly bool own,real;
            internal readonly RectTransform? Leader;
            internal readonly TravelDecor? Boot;
            internal void Hide()
            {
                if(upperShadow!=null)upperShadow.gameObject.SetActive(false);
                if(landing!=null)landing.gameObject.SetActive(false);
                Caption.gameObject.SetActive(false);Body.gameObject.SetActive(false);
                if(shadow!=null)shadow.gameObject.SetActive(false);
                if(mirrorImage!=null)mirrorImage.gameObject.SetActive(false);
                if(Leader!=null)Leader.gameObject.SetActive(false);
            }
            float cycle,coast;
            bool alternate;
            public Walker(TravelWorldView surface,Sheets set,string name,bool self,int slot,Vector2 at,WorldFacing facing)
            {
                scene=surface;sheets=set;At=at;phase=.81f*slot;Facing=facing;
                int color=Identity(slot);
                Body=Box(surface.actors,"Walker",0,0,1,1);
                shade=Glow(Body,"FootShadow",8,0,193,33,new Color32(22,13,35,184));
                soleShade=Glow(Body,"Contact",0,0,84,16,new Color32(19,9,24,207));
                own=self;real=name.Length>0;
                if(real)
                {
                    TravelProjection Project(bool wet)
                    {
                        var item=Box(surface.floor,wet?"Reflection":"CastShadow",0,0,1,1).gameObject.AddComponent<TravelProjection>();
                        item.raycastTarget=false;item.Reflection=wet;
                        return item;
                    }
                    shadow=Project(false);
                    if(surface.layered||surface.ice)mirrorImage=Project(true);
                }
                if(self&&surface.arena)Boot=Decor(Body,Style.Foot,0,0,137,28,color);
                Figure=Box(Body,"Witch",0,0,1,1).gameObject.AddComponent<TravelLitSprite>();
                Figure.raycastTarget=false;
                if(real)Wardrobe();
                daylight=surface.dusk?new Color(.76f,.78f,.96f,1):Color.white;
                Caption=Box(surface.names,"Name",0,0,169,38);
                Glow(Caption,"Contrast",0,0,257,66,new Color(.02f,.01f,.06f,.89f));
                if(real)
                {
                    Leader=Bar(surface.names,0,0,1,5,0x20102b,.84f);
                    var line=Bar(Leader,0,0,1,2,color,.97f);
                    line.anchorMin=new Vector2(0,.5f);line.anchorMax=new Vector2(1,.5f);
                    line.sizeDelta=new Vector2(0,2);
                    Leader.gameObject.SetActive(false);
                }
                if(self)Decor(Caption,Style.Spark,-43,0,13,15,color);
                surface.Text(Caption,name,self?9:0,0,self?125:155,34,22,color);
                Pose(at,0,0);
            }

            public void Pose(Vector2 position,float dt,float clock,WorldFacing? heading=null)
            {
                Vector2 step=TravelMotor.Ground(position-At);
                float travel=step.magnitude;
                var facing=heading??TravelMotor.Direction(step,Facing);
                bool big=scene.layered||scene.ice;
                float scale=ScaleAt(position.y)*(big?.90f:1);
                float progress=Mathf.Min(travel,dt*650);
                var previous=Facing;
                Facing=facing;
                At=position;
                Body.anchoredPosition=scene.Stage(position);
                Body.localScale=Vector3.one*scale;
                UpdateMotion(progress,previous,dt,clock);
                bool beat=false;
                if(progress>.03f)
                {
                    if(coast<=0){cycle=alternate?.5f:0;alternate=!alternate;}
                    float prior=cycle;
                    if(landingNow)cycle=cycle>=.5f?.5f:0;
                    else if(!wasAloft)cycle=Mathf.Repeat(cycle+progress/StrideLength(facing,scale,running),1);
                    beat=cycle<prior||cycle>=.5f&&prior<.5f;
                    coast=.083f;
                }
                else coast=Mathf.Max(0,coast-dt);
                if(progress>.03f)
                {
                    if(touch>=0){touch=-1;lit=0;}
                    if(released>=0){gesture=released=-1;lit=0;}
                    if(response>=0||contact!=null)EndReaction();
                }
                DrawPose();
                if(landingNow||real&&beat&&flight<=.02f&&returnLight<.38f)
                {
                    scene.Tread(position,clock,cycle>=.5f,own,shoeX*scale);
                    if(landingNow&&own)scene.Play(WorldCue.Chime,.18f,1.64f);
                }
            }
        }
        TravelDecor? selfMark;
        public Walker AddWalker(string key,Sheets sheets,string name,bool self,int slot,Vector2 position,
            WorldFacing facing=WorldFacing.Front)
        {
            var actor=new Walker(this,sheets,name,self,slot,position,facing);
            Walkers.Add(key,actor);depth.Add(actor);
            if(self)hero=actor;
            if(self&&!arena)selfMark=Decor(actor.Body,Style.Foot,0,0,139,21,ink:0xffe399);
            if(selfMark!=null)selfMark.gameObject.SetActive(depth.Count>1);
            if(depth.Count==1)actor.Caption.gameObject.SetActive(false);
            else if(depth.Count==2){depth[0].Caption.gameObject.SetActive(true);actor.Caption.gameObject.SetActive(true);}
            return actor;
        }
    }
}
