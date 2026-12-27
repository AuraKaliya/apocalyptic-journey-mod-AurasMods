using System;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Careers;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class SceneryBackdrop
{
    private struct Wave
    {
        private float start;
        private bool active;
        internal void Begin(float now)
        {
            if(active&&now<start+.32f)return;
            active=true;start=now;
        }
        internal float Progress(float now,float span)=>!active||now<start?1:Mathf.Clamp01((now-start)/span);
    }
    private struct Motion
    {
        internal Wave Accent,Settle,Rebirth;
    }
    private Motion motion;
    internal void ClearResponse(){motion=default;pulse=0;nextFrame=0;}
    internal void Respond(FieldCue cue,float now)
    {
        if(reduced||intensity<=0||style?.Motif==BattlefieldMotif.Stars||cue==FieldCue.None)return;
        if((cue&(FieldCue.Enter|FieldCue.Increase))!=0)motion.Accent.Begin(now);
        if((cue&(FieldCue.Applied|FieldCue.Healing))!=0)motion.Settle.Begin(now);
        if((cue&FieldCue.Bonus)!=0)motion.Rebirth.Begin(now);
        nextFrame=0;
    }
    private static float Envelope(float f)=>f>=1?0:Mathf.Clamp01(.24f+f*6)*Mathf.SmoothStep(1,0,Mathf.InverseLerp(.28f,1,f));
    private static Color Alpha(Color color,float value){color.a=Mathf.Clamp01(value);return color;}
    private float Pixel=>Mathf.Min(bounds.width/1600,bounds.height/900);
    private void DrawAir(Rect r,float power)
    {
        var mesh=particles!;var s=style!;mesh.Clear();
        float unit=Pixel;
        for(int i=0;i<Math.Min(s.ParticleCount,reduced?6:36);i++)
        {
            float seed=Mathf.Repeat(i*.618033989f+(int)s.Motif*.127f,1);
            bool ember=s.Motif==BattlefieldMotif.Embers,petal=s.Motif==BattlefieldMotif.Petals;
            float phase=Mathf.Repeat(clock*(.75f+.57f*seed)*(ember?.123f:petal?.093f:.043f)+i*.381966f,1);
            float x=i%3==0?seed:i%2==0?seed*.2f:.80f+seed*.20f;
            float y=petal?1-phase:phase;
            float alpha=power*Mathf.Sin(phase*Mathf.PI)*.93f;
            if(x>.24f&&x<.90f&&y>.29f&&y<.72f)alpha*=.28f;
            var p=new Vector2(r.xMin+r.width*x+unit*(petal?57:21)*Mathf.Sin(phase*10+i),r.yMin+r.height*y);
            if(petal)
            {
                float a=phase*10+i;
                mesh.Petal(p,(4+seed*6)*unit,a,Alpha(i%3==0?new Color(1,.74f,.69f):accent,alpha));
                mesh.Petal(p+Vector2.up*unit,unit*3,a-.64f,Alpha(Color.white,alpha*.77f));
            }
            else if(ember)
            {
                mesh.Glow(p,unit*8,unit*11,Alpha(primary,alpha*.56f),8);
                mesh.Petal(p,unit*(2+seed*2),1.19f+Mathf.Sin(i+phase)*.5f,Alpha(accent,alpha));
            }
            else
            {
                mesh.Glow(p,unit*8,unit*8,Alpha(primary,alpha*.65f),8);
                mesh.Spark(p,unit*(3+seed*6),Alpha(Color.white,alpha*(.72f+.28f*Mathf.Sin(clock*3.15f+i))));
            }
        }
        mesh.Commit();
    }

    private void DrawGround(Vector2 ground,float power,float travel)
    {
        var mesh=groundLight!;mesh.Clear();
        var center=new Vector2(bounds.center.x,ground.y);
        if(style!.Motif==BattlefieldMotif.Embers)Fire(mesh,center,power,travel);
        else if(style.Motif==BattlefieldMotif.Petals)Flowers(mesh,center,power,travel);
        else if(style.Motif==BattlefieldMotif.Stars)Moonlight(mesh,center,power);
        mesh.Commit();
    }

    private void Fire(SceneryMesh mesh,Vector2 center,float power,float travel)
    {
        float u=Pixel;
        var sheet=style!.Layers;
        if(layers!=null&&sheet?.Glow is {} glow)
        {
            var sky=layers.Sky;
            var sun=new Vector2(sky.xMin+sky.width*glow.X/1600,sky.yMax-sky.height*glow.Y/900);
            if(lastLevel>=glow.Start)
            {
                float radius=sky.width*(lastLevel>=glow.Flare?.173f:.112f);
                mesh.Glow(sun,radius,radius*.9f,Alpha(primary,power*(lastLevel>=glow.Flare?.29f:.12f)),32);
                if(lastLevel>=glow.Peak)
                {
                    mesh.Glow(sun,sky.width*.061f,sky.width*.061f,Alpha(new Color(1,.97f,.58f),power*.92f),32);
                    mesh.Glow(sun,sky.width*.025f,sky.width*.025f,Alpha(Color.white,power*.86f),24);
                }
                for(int i=0;i<lastLevel&&i<9;i++)
                {
                    var p=new Vector2(sky.xMin+sky.width*(.22f+.075f*i),sky.yMax-sky.height*(.54f+.018f*Mathf.Sin(i*4)));
                    mesh.Glow(p,32*u,54*u,Alpha(primary,power*(.27f+.1f*Mathf.Sin(clock*3+i))),12);
                }
            }
            int limit=Math.Min(lastLevel,sheet.MarkCenters.Count);
            for(int i=0;i<limit;i++)
            {
                Rect cell=layers.Layout.Mark(sheet.MarkCenters[i]);
                var p=new Vector2(cell.center.x,center.y);
                float ignite=i==limit-1?Envelope(motion.Accent.Progress(clock,.66f)):0;
                float pass=1-Mathf.Clamp01(Mathf.Abs(Mathf.Abs(p.x-center.x)/bounds.width-.6f*travel)*8);
                mesh.Glow(p,u*58,u*14,Alpha(primary,power*(.38f+.25f*pass*pulse+.55f*ignite)),12);
                mesh.Spark(p,u*(4+7*pulse*pass+13*ignite),Alpha(accent,power*(.65f+.26f*Mathf.Sin(clock*3+i))));
            }
        }
        for(int i=-1;i<=1;i+=2)
        {
            var p=center+new Vector2(i*bounds.width*.58f*travel,12*u*(1-travel));
            mesh.Glow(p,u*151,u*19,Alpha(accent,power*pulse*.78f),24);
            mesh.Glow(p,u*104,u*5,Alpha(Color.white,power*pulse*.68f),18);
        }
        mesh.Glow(center,bounds.width*.46f,10*u,Alpha(primary,power*(lastLevel>=7?.48f:.19f)),24);
    }

    private void Flowers(SceneryMesh mesh,Vector2 center,float power,float travel)
    {
        float u=Pixel;
        var petals=style!.Layers?.Details;
        var gold=new Color(1,.84f,.39f);
        if(layers!=null&&petals!=null&&petals.Count>0)
        {
            for(int i=0;i<petals.Count;i++)
            {
                var a=petals[i];var rect=layers.Water.Flower(a.X,a.Y,a.Size);
                var p=new Vector2(rect.center.x,rect.yMin+rect.height*.28f);
                float radius=rect.width*.54f;
                bool open=lastLevel>i;
                var light=open?gold:primary;
                mesh.Ring(p,radius,6*u,u,Alpha(light,power*.70f),32);
                if(!open)continue;
                float opened=i==lastLevel-1?Envelope(motion.Accent.Progress(clock,.85f)):0;
                var heart=p+Vector2.up*(rect.height*.20f);
                mesh.Glow(heart,radius*1.3f,radius*.68f,Alpha(gold,power*(.25f+.56f*pulse+.54f*opened)),16);
                mesh.Spark(heart,u*(6+11*pulse+10*opened),Alpha(Color.white,power*(.72f+.24f*Mathf.Sin(clock*2+i))));
                if(pulse>0)mesh.Ring(p,radius*(.8f+travel*1.7f),u*(5+19*travel),u*1.8f,Alpha(gold,power*pulse),36);
                if(i==petals.Count-1&&lastLevel>=petals.Count)
                {
                    for(int side=-1;side<=1;side+=2)
                    {
                        for(int j=0;j<3;j++)
                        {
                            float dx=side*(53+j*52)*u;
                            var point=p+new Vector2(dx,0);
                            mesh.Ring(point,42*u,(8-j)*u,1.4f*u,Alpha(gold,power*.97f),24);
                            mesh.Spark(point+Vector2.right*(26*side*u),u*(9+3*Mathf.Sin(clock*2+j)),Alpha(gold,power));
                        }
                    }
                    mesh.Glow(p,221*u,25*u,Alpha(gold,power*(.29f+.48f*pulse)),24);
                }
            }
        }
        float growth=motion.Rebirth.Progress(clock,1.48f);
        if(growth<1)
            for(int i=0;i<18;i++)
            {
                float f=Mathf.Clamp01(growth*1.36f-i%5*.09f);
                var p=center+new Vector2((i%2==0?-1:1)*(81+i*9+Mathf.Sin(f*7+i)*43)*u,(f*(205+i%4*32)-104)*u);
                mesh.Petal(p,u*(6+i%3*2),f*8+i,Alpha(i%3==0?gold:accent,power*Mathf.Sin(Mathf.PI*f)));
            }
        // A healing wave crosses the landing even with the personal backdrop disabled.
        if(pulse>0)
        {
            mesh.Ring(center,bounds.width*(.036f+.48f*travel),u*(6+23*travel),2.6f*u,Alpha(primary,power*pulse),52);
            mesh.Glow(center,bounds.width*.42f,u*23,Alpha(primary,power*pulse*.47f),24);
        }
    }

    private void Moonlight(SceneryMesh mesh,Vector2 center,float power)
    {
        float u=Pixel;
        var focus=center+new Vector2(24*u,-64*u);
        for(int i=0;i<3;i++)
        {
            float f=reduced?i/3f:Mathf.Repeat(clock*.28f+i/3f,1);
            mesh.Ring(focus,(56+162*(1-f))*u,(9+18*(1-f))*u,1.4f*u,
                Alpha(accent,power*.19f*Mathf.Sin(Mathf.PI*f)),40);
        }
        if(!reduced)
            for(int i=0;i<11;i++)
            {
                float f=Mathf.Repeat(i*.33f+clock*(.31f+.06f*(i%3)),1);
                var p=focus+new Vector2(u*((i%2==0?-1:1)*(88+i*7)+5*Mathf.Sin(f*3+i)),u*f*(112+i%4*16));
                mesh.Petal(p,(2+i%3)*u,Mathf.PI*.5f,Alpha(accent,power*.85f*Mathf.Sin(f*Mathf.PI)));
            }
    }
}
