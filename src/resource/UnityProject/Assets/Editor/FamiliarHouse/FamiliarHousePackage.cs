using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string HouseBundle="familiarhouse.bundle",HousePalette="Assets/FamiliarHousePalette.asset",
            HouseBounds="Assets/FamiliarHousePalette.bytes",HouseMaster=Bag.Cottage.Folder+"FamiliarHouse.prefab";
        static string HousePackage=>Path.Combine(BagSource,"GUI/Bundles",HouseBundle);
        static Dictionary<string,string> Illustrations()
        {
            var paths=new Dictionary<string,string>();
            foreach(var name in new[]{"乌鸦","黑猫","噩梦原型","使魔猫猫","小克莉斯娜"})
                paths.Add("game:sprite/Icon/UI_Icons/Native/战备/战备3.0/战备3.0/"+name,
                    Path.Combine(HostReference.Assets,"Resources/icon/ui_icons/native/战备/战备3.0/战备3.0",name+".png"));
            foreach(var (key,file) in new[]{("Dusk","dusk"),("StarClay","RenKui"),("SandroneCat","桑多涅喵")})
                paths.Add("Terrias/Archive."+key+"Portrait",Path.Combine(BagSource,"ModResource/Images/Partner/Terrias",file+".png"));
            return paths;
        }
        static string HousePlacement()
        {
            var entries=new List<PanelSurface.FrameBounds>();
            var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                foreach(var pair in Illustrations())
                {
                    if(!image.LoadImage(File.ReadAllBytes(pair.Value)))throw new InvalidDataException(pair.Value);
                    var rect=FamiliarHousePreview.InkBounds(image,pair.Value);
                    var normal=new Rect(rect.x/image.width,rect.y/image.height,rect.width/image.width,rect.height/image.height);
                    entries.Add(new PanelSurface.FrameBounds{
                        folder=PanelPose.IllustrationPrefix+pair.Key,name=pair.Key,width=image.width,height=image.height,
                        still=normal,visible=normal,fade=pair.Key.StartsWith("game:",StringComparison.Ordinal)&&!pair.Key.EndsWith("使魔猫猫",StringComparison.Ordinal),
                        floating=pair.Key is "Terrias/Archive.DuskPortrait" or "Terrias/Archive.StarClayPortrait"
                    });
                }
                return JsonUtility.ToJson(new PanelSurface.BoundsTable{entries=entries.ToArray()});
            }
            finally{Object.DestroyImmediate(image);}
        }
        public static void BuildFamiliarHouse()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 for panel bundles");
            if(File.Exists(HousePalette)||File.Exists(HouseBounds))throw new IOException("A palette already exists");
            EditorSceneManager.OpenScene(Bag.Cottage.SceneFile,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<FamiliarHousePreview>();
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/FamiliarHouseBundle"))).FullName;
            var palette=new Texture2D(1,1){name="HousePalette"};
            AssetDatabase.CreateAsset(palette,HousePalette);
            try
            {
                // Bundle only the passive hierarchy, panel art and normalized placement data.
                foreach(var symbol in demo.HouseSymbols())
                {
                    var texture=Object.Instantiate(symbol.Value.texture);
                    texture.hideFlags=HideFlags.None;texture.name=symbol.Key+" Texture";
                    AssetDatabase.AddObjectToAsset(texture,palette);
                    var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                    sprite.name=symbol.Key;AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                foreach(string asset in new[]{"Surfaces/Candidate","Surfaces/CandidateSelected","Buttons/ButtonFace",
                    "Inputs/SegmentSelected","Buttons/ButtonRim","Buttons/PrimaryRim","Icons/SearchLens","Icons/Close"})
                {
                    var source=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Core/GUI/Common/"+asset.Replace("/","/Sprites/")+".png");
                    var sprite=Object.Instantiate(source);sprite.name=Path.GetFileName(asset);AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                File.WriteAllText(HouseBounds,HousePlacement());
                AssetDatabase.ImportAsset(HouseBounds,ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(HousePalette,ImportAssetOptions.ForceSynchronousImport);
                var request=new AssetBundleBuild{assetBundleName=HouseBundle,assetNames=new[]{HouseMaster,HousePalette,HouseBounds}};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{request},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(HouseBundle).Length!=0)throw new InvalidDataException(HouseBundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,HouseBundle));
                CheckHousePackage(bytes);
                LibraryArtwork.WriteChanged(HousePackage,bytes);
                Debug.Log("[LibraryGUI] Built "+HouseBundle+" ("+bytes.Length+" bytes)");
            }
            finally
            {
                if(AssetDatabase.GetAssetPath(palette)==HousePalette)AssetDatabase.DeleteAsset(HousePalette);
                if(File.Exists(HouseBounds))AssetDatabase.DeleteAsset(HouseBounds);
            }
        }
        static void CheckHousePackage(byte[] bytes)
        {
            var pack=AssetBundle.LoadFromMemory(bytes);
            if(!pack)throw new InvalidDataException(HouseBundle);
            try
            {
                PanelSurface.ValidatePrefab(pack.LoadAsset<GameObject>(HouseMaster));
                var icons=pack.LoadAssetWithSubAssets<Sprite>(HousePalette).ToDictionary(s=>s.name);
                var entries=PanelSurface.ReadBounds(pack.LoadAsset<TextAsset>(HouseBounds).text).entries.ToDictionary(p=>p.name);
                if(pack.GetAllAssetNames().Length!=3||icons.Count!=36||icons.Values.Any(i=>!i.texture)||
                    entries.Count!=8||Illustrations().Keys.Except(entries.Keys).Any()||entries.Values.Count(p=>p.fade)!=4||
                    entries.Values.Any(e=>e.still.width<=0||e.still.height<=0||e.folder!=PanelPose.IllustrationPrefix+e.name))
                    throw new InvalidDataException("Invalid familiar house palette or portraits");
            }
            finally{pack.Unload(true);}
        }
    }
}
