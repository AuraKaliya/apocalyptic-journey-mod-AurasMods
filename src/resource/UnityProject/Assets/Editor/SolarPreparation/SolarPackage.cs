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
        const string SolarBundle="solarpreparation.bundle",SolarPalette="Assets/SolarPreparationPalette.asset",
            SolarMaster=Bag.Solar.Folder+"SolarPreparation.prefab";
        static string SolarPackage=>Path.Combine(BagSource,"GUI/Bundles",SolarBundle);
        static readonly string[] SolarSprites={
            "Surfaces/Candidate","Surfaces/CandidateSelected","Buttons/ButtonFace","Inputs/SegmentSelected",
            "Buttons/ButtonRim","Buttons/PrimaryRim","Icons/SearchLens","Decorations/AstralDial","Decorations/SectionLozenge",
            "Deck/DeckCopper","Deck/DeckGold","Deck/DeckPrism","Deck/DeckRank1","Deck/DeckRank2","Deck/DeckRank3"
        };
        public static void BuildSolarPreparation()
        {
            if(!Application.isBatchMode||File.Exists(SolarPalette))throw new InvalidOperationException("Expected a clean batch project.");
            Bag.Solar.Prepare();
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SolarPreparationBundle"))).FullName;
            var palette=new Texture2D(1,1){name="SolarPreparationPalette"};
            AssetDatabase.CreateAsset(palette,SolarPalette);
            try
            {
                foreach(var name in SolarSprites)
                {
                    var sprite=Object.Instantiate(AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Core/GUI/Common/"+name.Replace("/","/Sprites/")+".png"));
                    sprite.name=Path.GetFileName(name);
                    AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(SolarPalette,ImportAssetOptions.ForceSynchronousImport);
                var request=new AssetBundleBuild{assetBundleName=SolarBundle,assetNames=new[]{SolarMaster,SolarPalette}};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{request},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(SolarBundle).Length!=0)throw new InvalidDataException(SolarBundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,SolarBundle));
                var pack=AssetBundle.LoadFromMemory(bytes);
                if(!pack)throw new InvalidDataException(SolarBundle);
                try
                {
                    PanelSurface.ValidatePrefab(pack.LoadAsset<GameObject>(SolarMaster));
                    var art=pack.LoadAssetWithSubAssets<Sprite>(SolarPalette).ToDictionary(s=>s.name);
                    if(pack.GetAllAssetNames().Length!=2||SolarSprites.Any(key=>!art[Path.GetFileName(key)].texture))
                        throw new InvalidDataException("Incomplete opening palette");
                }
                finally{pack.Unload(true);}
                LibraryArtwork.WriteChanged(SolarPackage,bytes);
                Debug.Log("[LibraryGUI] Built "+SolarBundle+" ("+bytes.Length+" bytes)");
            }
            finally{if(AssetDatabase.GetAssetPath(palette)==SolarPalette)AssetDatabase.DeleteAsset(SolarPalette);}
        }
    }
}
