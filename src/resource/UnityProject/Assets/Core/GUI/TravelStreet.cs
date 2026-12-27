#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public readonly Dictionary<string,Walker> Walkers=new Dictionary<string,Walker>();
        readonly List<Walker> depth=new List<Walker>(4);
        RectTransform floor=null!,actors=null!,names=null!,destination=null!;
        bool dusk,layered;
        float FootLine=>depthSpan>=300?-422:-350;
        float depthSpan;
        float zoom=1;
        Vector2 cameraAim;
        bool panned;
        Vector2 Project(Vector2 at)=>Stage(at)*zoom+floor.anchoredPosition;
        bool arena;
        const float ArenaOffset=66,ArenaHeight=1300;
        float offsetY;
        Vector2 entrance;
        Walker? hero;
        public void Scene(Texture photo,Texture? foreground,bool night,Texture? street=null,float floorDepth=160,bool battle=false)
        {
            dusk=night;depthSpan=floorDepth;arena=battle;offsetY=battle?ArenaOffset:0;
            var sky=Backdrop(photo,night?.32f:0);
            layered=street!=null;
            float k=Mathf.Max((layered?2030f:2150f)/photo.width,(battle?ArenaHeight:1170f)/photo.height);
            sky.sizeDelta=new Vector2(photo.width*k,photo.height*k);
            sky.GetChild(0).GetComponent<RectTransform>().sizeDelta=sky.sizeDelta;
            floor=Box(Root,"Path",0,0,2300,1100);
            if(street!=null)
            {
                k=Mathf.Max(2300f/street.width,1170f/street.height);
                var path=ImageAt(floor,street,0,0,street.width*k,street.height*k);
                if(night)path.color=new Color(.65f,.67f,.84f,1);
            }
            destination=Decor(floor,Style.Foot,0,0,94,22,0xffffb1).rectTransform;
            Decor(destination,Style.Down,0,29,23,17,0xffffc1);
            destination.gameObject.SetActive(false);
            actors=Box(Root,"Actors",0,0,1920,1080);
            if(foreground!=null)
            {
                k=Mathf.Max(2430f/foreground.width,1170f/foreground.height);
                Near=Box(Root,"Near",0,0,foreground.width*k,foreground.height*k);
                var canopy=ImageAt(Near,foreground,0,0,Near.sizeDelta.x,Near.sizeDelta.y);
                if(night)canopy.color=new Color(.66f,.69f,.85f,1);
            }
            names=Box(Root,"Names",0,0,1920,1080);
        }

        public TravelPointer Ground()=>Cover(floor,"Walk",true).gameObject.AddComponent<TravelPointer>();
        public Vector2 Point(Vector2 screen,Camera? camera)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(floor,screen,camera,out var local);
            return new Vector2(Mathf.Clamp(local.x/TravelMotor.Width+.5f,.025f,.975f),Mathf.Clamp01((local.y-FootLine)/depthSpan));
        }
        Vector2 Stage(Vector2 p)=>new Vector2((p.x-.5f)*TravelMotor.Width,FootLine+p.y*depthSpan);
        static float ScaleAt(float depth)=>1.146f-depth*.367f;
        public void Destination(Vector2? point)
        {
            float size=0;
            if(point.HasValue)
            {
                var at=Stage(point.Value);
                size=hero==null?1:Mathf.InverseLerp(23,103,Vector2.Distance(at,hero.Body.anchoredPosition));
                if(hero!=null)
                {
                    var face=hero.Body.anchoredPosition+Vector2.up*(hero.Body.localScale.y*207);
                    size*=Mathf.SmoothStep(0,1,Mathf.InverseLerp(42,96,Vector2.Distance(face,at)));
                }
                if(places.Count!=0&&Vector2.Distance(at,Stage(entrance))<50)size=0;
                destination.anchoredPosition=at;
                destination.localScale=Vector3.one*(ScaleAt(point.Value.y)*size);
            }
            if(destination.gameObject.activeSelf!=(size>0))destination.gameObject.SetActive(size>0);
        }
        public void Pan(Vector2 at,float dt=0)
        {
            bool wide=layered||ice;
            if(!panned||dt<=0||!wide)cameraAim=at;
            else cameraAim=Vector2.Lerp(cameraAim,at,1-Mathf.Exp(-dt*9.8f));
            panned=true;
            float dx=.5f-cameraAim.x,dy=.5f-cameraAim.y;
            zoom=wide?1.16f:1;
            var shift=new Vector2(dx*(wide?layered?777:578:216),dy*(wide?194:18)+offsetY);
            floor.localScale=actors.localScale=names.localScale=Landscape!.localScale=Vector3.one*zoom;
            // The final strike still uses the battle camera on a street-sized
            // background. Recede from the battle crop together with the floor.
            if(!arena&&offsetY>0)
                Landscape.localScale*=Mathf.Lerp(1,Mathf.Max(1,ArenaHeight/Landscape.sizeDelta.y),offsetY/ArenaOffset);
            Landscape.anchoredPosition=layered?new Vector2(dx*230,dy*51+39):ice?shift:new Vector2(dx*216,29+dy*18+offsetY);
            floor.anchoredPosition=actors.anchoredPosition=names.anchoredPosition=shift;
            if(Near!=null)
            {
                Near.localScale=Vector3.one*zoom;
                Near.anchoredPosition=new Vector2(dx*913,-32+dy*201);
            }
        }
        public void Idle(float clock,float dt)
        {
            foreach(var unit in depth)
                if(unit.Body.gameObject.activeSelf)unit.Pose(unit.At,dt,clock,unit.Facing);
            Arrange(clock);
        }
        public void Arrange(float clock)
        {
            Signs(clock);
            // Sort by distance at the feet. Labels and controls never join the depth queue.
            for(int i=1;i<depth.Count;i++)
                for(int j=i;j>0&&depth[j].At.y>depth[j-1].At.y;j--)
                {
                    var swap=depth[j-1];depth[j-1]=depth[j];depth[j]=swap;
                }
            bool pending=Lamp!=null;
            int order=0;
            void Place(RectTransform rect)
            {
                if(rect.GetSiblingIndex()!=order)rect.SetSiblingIndex(order);
                order++;
            }
            for(int i=0;i<depth.Count;i++)
            {
                var unit=depth[i];
                if(pending&&unit.At.y<=Post.GetValueOrDefault().y){Place(Lamp!);pending=false;}
                Place(unit.Body);
                var label=unit.Body.anchoredPosition+Vector2.up*(unit.Body.localScale.y*258+26);
                label.x=(Mathf.Clamp(label.x*zoom+names.anchoredPosition.x,-854,854)-names.anchoredPosition.x)/zoom;
                if(arena)
                {
                    label.y-=6;
                    float x=label.x+names.anchoredPosition.x;
                    // The mirror already lifts for nearby actors. Keep their labels in
                    // place across the transition from a solar cast to the next hand.
                    float near=Mathf.InverseLerp(244,125,Mathf.Abs(x-MirrorX));
                    float shift=near*Mathf.Clamp((x-MirrorX)*.82f,-57,57);
                    label.x=Mathf.Clamp(x+shift,-854,854)-names.anchoredPosition.x;
                    label.y-=11*near;
                }
                if(Lamp!=null)
                {
                    float clearance=Lamp.anchoredPosition.y+372*Lamp.localScale.y+32;
                    float avoid=Mathf.InverseLerp(210,136,Mathf.Abs(label.x-Lamp.anchoredPosition.x));
                    label.y=Mathf.SmoothStep(label.y,Mathf.Max(label.y,clearance),avoid);
                }
                for(int j=0;j<i;j++)
                {
                    var earlier=depth[j].Caption.anchoredPosition;
                    if(Mathf.Abs(label.x-earlier.x)<174&&Mathf.Abs(label.y-earlier.y)<43)
                    {label.y=earlier.y+44;j=-1;}
                }
                var top=unit.Body.anchoredPosition+Vector2.up*(unit.Body.localScale.y*251);
                var end=label+Vector2.down*17;
                if(unit.Leader!=null&&unit.Body.gameObject.activeSelf)
                {
                    bool show=depth.Count>1&&(top-end).sqrMagnitude>32*32;
                    if(show)Join(unit.Leader,top,end);
                    if(unit.Leader.gameObject.activeSelf!=show)unit.Leader.gameObject.SetActive(show);
                }
                unit.Caption.anchoredPosition=label;
            }
            if(pending)Place(Lamp!);
            Light(clock);Climate(clock);
        }
    }
}
