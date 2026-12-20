using System;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using TMPro;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        public static void BuildRecords()
        {
            const string bundle="battlerecords.bundle",palette="Assets/RecordsPalette.asset";
            const string master=Records.Dir+"BattleRecords.prefab",bounds="Assets/RecordsPalette.bytes";
            if(!Application.isBatchMode||File.Exists(palette)||File.Exists(bounds))throw new InvalidOperationException("Requires a clean batch editor.");
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/RecordsBundle"))).FullName;
            var root=new Texture2D(1,1){name="RecordsPalette"};
            AssetDatabase.CreateAsset(root,palette);
            try
            {
                var masks=new[]{"Circle","Slice","Fade","Bar","Panel","Ribbon"};
                var common=new[]{"Surfaces/Candidate","Surfaces/CandidateSelected","Buttons/ButtonFace",
                    "Inputs/SegmentSelected","Buttons/ButtonRim","Buttons/PrimaryRim","Decorations/TitleCrest"};
                foreach(var name in masks)
                {
                    var texture=BattleRecordsPreview.MaskTexture(name);
                    texture.name=name+" Texture";AssetDatabase.AddObjectToAsset(texture,root);
                    var icon=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                    icon.name=name;AssetDatabase.AddObjectToAsset(icon,root);
                }
                foreach(var key in common)
                {
                    var path="Assets/Core/GUI/Common/"+key.Replace("/","/Sprites/")+".png";
                    var icon=Object.Instantiate(AssetDatabase.LoadAssetAtPath<Sprite>(path));
                    icon.name=Path.GetFileName(key);AssetDatabase.AddObjectToAsset(icon,root);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(palette,ImportAssetOptions.ForceSynchronousImport);
                File.WriteAllText(bounds,IdleBounds());
                AssetDatabase.ImportAsset(bounds,ImportAssetOptions.ForceSynchronousImport);
                var build=new AssetBundleBuild{assetBundleName=bundle,assetNames=new[]{master,palette,bounds}};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{build},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(bundle).Length!=0)throw new InvalidDataException(bundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,bundle));
                var pack=AssetBundle.LoadFromMemory(bytes);
                if(!pack)throw new InvalidDataException(bundle);
                try
                {
                    var prefab=pack.LoadAsset<GameObject>(master);
                    PanelSurface.ValidatePrefab(prefab);
                    var art=pack.LoadAssetWithSubAssets<Sprite>(palette).ToDictionary(s=>s.name);
                    if(pack.GetAllAssetNames().Length!=3||!pack.LoadAsset<TextAsset>(bounds)||prefab.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font)||
                        masks.Concat(common.Select(k=>Path.GetFileName(k))).Any(name=>!art[name].texture))
                        throw new InvalidDataException("Invalid records palette or prefab");
                }
                finally{pack.Unload(true);}
                var dest=Path.GetFullPath(Path.Combine(Application.dataPath,"../../AuraTools/GUI/Bundles",bundle));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                LibraryArtwork.WriteChanged(dest,bytes);
                Debug.Log("[LibraryGUI] Built "+bundle+" ("+bytes.Length+" bytes)");
            }
            finally
            {
                if(AssetDatabase.GetAssetPath(root)==palette)AssetDatabase.DeleteAsset(palette);
                if(File.Exists(bounds))AssetDatabase.DeleteAsset(bounds);
            }
        }
    }
}
