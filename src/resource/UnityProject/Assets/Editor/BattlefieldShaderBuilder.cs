using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Aura.Gui.Editor
{
    public static class BattlefieldShaderBuilder
    {
        public static void Build()
        {
            const string asset="Assets/Core/GUI/BattlefieldSurface.shader", bundle="aura-battlefield-surface.bundle";
            var source=AssetDatabase.LoadAssetAtPath<Shader>(asset);
            if(source==null)throw new Exception("Missing battlefield shader.");
            if(ShaderUtil.ShaderHasError(source))throw new Exception(string.Join(", ",ShaderUtil.GetShaderMessages(source).Select(m=>m.line+" "+m.message)));
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
            string output=Directory.CreateDirectory(Path.Combine(root,"build/gui/FieldShaders")).FullName;
            var result=BuildPipeline.BuildAssetBundles(output,new[]{new AssetBundleBuild{assetBundleName=bundle,assetNames=new[]{asset}}},
                BuildAssetBundleOptions.ChunkBasedCompression|BuildAssetBundleOptions.StrictMode,BuildTarget.StandaloneWindows64);
            if(result==null||!result.GetAllAssetBundles().SequenceEqual(new[]{bundle}))throw new Exception("Unexpected shader bundle.");
            var data=File.ReadAllBytes(Path.Combine(output,bundle));
            var check=AssetBundle.LoadFromMemory(data);
            try
            {
                var shader=check.LoadAsset<Shader>(asset);
                if(check.GetAllAssetNames().Length!=1||shader==null||shader.name!=source.name||!shader.isSupported||
                    shader.FindPropertyIndex("_Phase")<0)throw new Exception("Battlefield shader failed readback.");
            }
            finally{if(check!=null)check.Unload(true);}
            var path=Path.Combine(root,"src/resource/Core/GUI",bundle);
            if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(data))File.WriteAllBytes(path,data);
            Debug.Log("[CoreMedia] PASS battlefield shader Win64 D3D11 bytes="+data.Length);
        }
    }
}
