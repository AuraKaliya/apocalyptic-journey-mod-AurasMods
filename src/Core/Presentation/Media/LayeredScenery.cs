using System;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed class LayeredScenery : IDisposable
{
    private readonly BattlefieldLayers sheet;
    private readonly Material material;
    private readonly SceneryMesh floor, wings;
    private readonly float firstCameraX;
    private readonly BattlefieldMotif motif;
    private readonly BattlefieldSurface program;
    private readonly Material distance;
    private Shader? previous;
    internal BattlefieldWaterLayout Water {get;private set;}
    internal float WaterLine=>Water.At(800,sheet.GroundRow+(motif==BattlefieldMotif.Petals?43:13)).y;
    internal BattlefieldLayout Layout {get;private set;}
    internal bool Programmable=>program.ShaderProgram!=null;
    private bool quiet;
    private float strength;
    internal void SetEffects(bool reduced,float value){quiet=reduced;strength=value;marks=-1;}
    internal readonly BattlefieldDecorations Decorations;
    private bool disposed;
    private int marks=-1;
    private float floorY;
    internal Rect Sky {get;private set;}

    internal LayeredScenery(Transform parent,Shader shader,Material sky,Texture atlas,BattlefieldLayers sheet,BattlefieldMotif motif,
        BattlefieldDecorations decorations,float cameraX,bool quiet,float strength)
    {
        this.sheet=sheet;Decorations=decorations;firstCameraX=cameraX;this.quiet=quiet;this.strength=strength;
        if(atlas==null||atlas.width!=BattlefieldLayout.Width||atlas.height!=BattlefieldLayout.AtlasHeight)
            throw new ArgumentException("Unexpected battlefield sheet size.");
        this.motif=motif;distance=sky;
        program=new BattlefieldSurface();
        try
        {
            material=new Material(program.ShaderProgram??shader){mainTexture=atlas};
            if(Programmable){previous=sky.shader;sky.shader=program.ShaderProgram;}
            floor=new SceneryMesh("Landing",parent,material,"middleground",80,true);
            wings=new SceneryMesh("Wings",parent,material,motif==BattlefieldMotif.Stars?"middleground":"foreground",motif==BattlefieldMotif.Stars?84:80,true);
        }
        catch{floor?.Dispose();wings?.Dispose();DestroyMaterial();throw;}
    }

    internal bool Draw(SceneryMesh sky,Rect bounds,int level,float y,bool changed)
    {
        if(disposed||material==null||material.mainTexture==null||!float.IsFinite(y))return false;
        int count=Math.Min(sheet.MarkCenters.Count,Math.Max(level,0));
        var shift=quiet?0:firstCameraX-bounds.center.x;
        if(sheet.Details.Count>0)
        {
            if(!changed&&floorY==y&&marks==level)return true;
            Water=new BattlefieldWaterLayout(bounds,y,sheet.GroundRow,shift);
            Layout=new BattlefieldLayout(bounds,y,sheet.GroundRow,shift);
            if(changed||floorY!=y)
            {
                sky.Clear();
                for(int i=0;i<3;i++){var part=Water.Section(i,true);sky.Quad(part.Area,Color.white,Color.white,part.Uv);}
                sky.Commit();
            }
            floor.Clear();
            for(int i=0;i<3;i++){var part=Water.Section(i,false);floor.Quad(part.Area,Color.white,Color.white,part.Uv);}
            if(motif==BattlefieldMotif.Petals)
            {
                wings.Clear();
                for(int i=0;i<sheet.Details.Count;i++)
                {
                    var a=sheet.Details[i];
                    int stage=BattlefieldWaterLayout.Bloom(i,level,sheet.Details.Count);
                    wings.Quad(Water.Flower(a.X,a.Y,a.Size),Color.white,Color.white,BattlefieldLayout.MarkUv(stage));
                }
                Wing(wings,false,false);Wing(wings,true,false);wings.Commit();
                Wing(floor,false,true);Wing(floor,true,true);
            }
            else if(quiet||strength<=0)Stones(0);
            floor.Commit();floorY=y;marks=level;return true;
        }
        if(!changed&&marks==count&&floorY==y)return true;
        var art=Layout=new BattlefieldLayout(bounds,y,sheet.GroundRow,shift);
        if(changed)
        {
            Sky=art.Sky;
            sky.Clear();sky.Quad(art.Sky,Color.white,Color.white);sky.Commit();
        }
        if(changed||floorY!=y)
        {
            wings.Clear();
            Wing(wings,false,false);Wing(wings,true,false);
            wings.Commit();
        }
        floor.Clear();floor.Quad(art.Floor,Color.white,Color.white,BattlefieldLayout.DeckUv);
        var tint=new Color(1,1,1,Mathf.Lerp(.55f,1,strength));
        for(int i=0;i<count;i++)floor.Quad(art.Mark(sheet.MarkCenters[i]),tint,tint,BattlefieldLayout.MarkUv(i));
        Wing(floor,false,true);Wing(floor,true,true);
        floor.Commit();floorY=y;marks=count;return true;
        void Wing(SceneryMesh mesh,bool right,bool upper)
        {
            var section=Layout.Wing(right,upper,y);
            mesh.Quad(section.Area,Color.white,Color.white,section.Uv);
        }
    }

    internal void Animate(float time,int level,float energy,float travel)
    {
        if(Programmable)
        {
            BattlefieldSurface.Bind(material,(int)motif,level,BattlefieldSurface.Pass.Ground,strength,time,quiet,energy,travel);
            BattlefieldSurface.Bind(distance,(int)motif,level,BattlefieldSurface.Pass.Distance,strength,time,quiet,energy,travel);
        }
        if(!quiet&&strength>0&&sheet.Details.Count>0&&motif==BattlefieldMotif.Stars)Stones(time);
    }
    private void Stones(float time)
    {
        wings.Clear();
        for(int i=0;i<sheet.Details.Count;i++)
        {
            var a=sheet.Details[i];
            float lift=quiet?0:strength*(12+i%3*5)*Mathf.Sin(time*(.93f+.04f*i)+i*2.6f);
            var region=Water.Stone(a.X,a.Y,a.Size,lift);
            wings.Quad(region,Color.white,Color.white,BattlefieldLayout.StoneUv(i));
        }
        wings.Commit();
    }

    internal void Paint(UnityEngine.Rendering.CommandBuffer target,bool foreground)
    {
        if(!foreground)floor.Paint(target);
        if(foreground==(motif!=BattlefieldMotif.Stars))wings.Paint(target);
    }

    private void DestroyMaterial()
    {
        if(distance!=null&&previous!=null)distance.shader=previous;
        program.Dispose();
        if(material==null)return;
        if(Application.isPlaying)UnityEngine.Object.Destroy(material);
        else UnityEngine.Object.DestroyImmediate(material);
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Decorations.Restore();floor.Dispose();wings.Dispose();DestroyMaterial();
    }
}
