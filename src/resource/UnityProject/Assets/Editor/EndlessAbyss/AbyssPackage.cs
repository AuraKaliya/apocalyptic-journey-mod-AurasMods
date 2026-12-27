using System;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string AbyssBundle="endlessabyss.bundle",AbyssPalette="Assets/EndlessAbyssPalette.asset",
            AbyssMaster=Abyss.Folder+"EndlessAbyss.prefab";
        static string AbyssPackage=>Path.Combine(BagSource,"GUI/Bundles",AbyssBundle);
        static string[] AbyssSprites()=>Directory.GetFiles(Abyss.Folder+"Sprites","*.png")
            .Select(path=>path.Replace('\\','/')).Concat(new[]{"DeckCopper","DeckGold","DeckPrism","DeckRank1","DeckRank2","DeckRank3"}
            .Select(name=>"Assets/Core/GUI/Common/Deck/Sprites/"+name+".png")).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        public static void BuildEndlessAbyss()
        {
            if(!Application.isBatchMode||File.Exists(AbyssPalette))throw new InvalidOperationException("Expected a clean batch project.");
            Abyss.Prepare();
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/EndlessAbyssBundle"))).FullName;
            var palette=new Texture2D(1,1){name="EndlessAbyssPalette"};
            AssetDatabase.CreateAsset(palette,AbyssPalette);
            try
            {
                var paths=AbyssSprites();
                foreach(var name in paths)
                {
                    var sprite=Object.Instantiate(AssetDatabase.LoadAssetAtPath<Sprite>(name));
                    sprite.name=Path.GetFileNameWithoutExtension(name);
                    AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(AbyssPalette,ImportAssetOptions.ForceSynchronousImport);
                var request=new AssetBundleBuild{assetBundleName=AbyssBundle,assetNames=new[]{AbyssMaster,AbyssPalette}};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{request},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(AbyssBundle).Length!=0)throw new InvalidDataException(AbyssBundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,AbyssBundle));
                var pack=AssetBundle.LoadFromMemory(bytes);
                if(!pack)throw new InvalidDataException(AbyssBundle);
                try
                {
                    PanelSurface.ValidatePrefab(pack.LoadAsset<GameObject>(AbyssMaster));
                    var art=pack.LoadAssetWithSubAssets<Sprite>(AbyssPalette).ToDictionary(s=>s.name);
                    if(pack.GetAllAssetNames().Length!=2||paths.Any(key=>!art[Path.GetFileNameWithoutExtension(key)].texture))
                        throw new InvalidDataException("Incomplete abyss palette");
                }
                finally{pack.Unload(true);}
                LibraryArtwork.WriteChanged(AbyssPackage,bytes);
                Debug.Log("[LibraryGUI] Built "+AbyssBundle+" ("+bytes.Length+" bytes)");
            }
            finally{if(AssetDatabase.GetAssetPath(palette)==AbyssPalette)AssetDatabase.DeleteAsset(AbyssPalette);}
        }
    }
}
