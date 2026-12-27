using System;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

// The small Core bundle holds the generic surface program only. Scene textures stay on the provider's media lease.
internal sealed class BattlefieldSurface : IDisposable
{
    private static AssetBundle? bundle;
    private static Shader? program;
    private static int owners;
    private static readonly int Mood=Shader.PropertyToID("_Mood"),Phase=Shader.PropertyToID("_Phase");
    private bool owned;
    internal Shader? ShaderProgram=>owned?program:null;
    internal BattlefieldSurface()
    {
        try
        {
            if(bundle==null)
            {
                using var input=typeof(BattlefieldSurface).Assembly.GetManifestResourceStream("Aura.Core.GUI.BattlefieldSurface.bundle");
                if(input==null)return;
                using var read=new System.IO.BinaryReader(input);
                bundle=AssetBundle.LoadFromMemory(read.ReadBytes(checked((int)input.Length)));
                if(bundle!=null)program=bundle.LoadAsset<Shader>("Assets/Core/GUI/BattlefieldSurface.shader");
            }
            if(program!=null&&program.isSupported){owners++;owned=true;}
        }
        catch(Exception error){Debug.LogWarning("[Aura.Core] Battlefield shader unavailable: "+error.GetBaseException().Message);}
        finally{if(!owned&&owners==0)Unload();}
    }
    internal enum Pass { Distance, Ground, Reflection }
    internal static void Bind(Material surface,int motif,int level,Pass pass,float strength,float time,bool quiet,float hit,float travel)
    {
        surface.SetVector(Mood,new Vector4(motif,level,(int)pass,strength));
        surface.SetVector(Phase,new Vector4(quiet?0:time,quiet?0:strength,quiet?0:hit,quiet?0:travel));
    }
    private static void Unload()
    {
        program=null;
        if(bundle!=null)bundle.Unload(true);
        bundle=null;
    }
    public void Dispose()
    {
        if(!owned)return;
        owned=false;
        if(--owners==0)Unload();
    }
}
