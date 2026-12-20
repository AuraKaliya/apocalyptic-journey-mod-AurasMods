using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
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
        const string BagBundle="spiritbag.bundle";
        const string BagPalette="Assets/SpiritBagPalette.asset";
        const string BagBounds="Assets/SpiritBagPalette.bytes";
        const string BagMaster=Bag.Dir+"SpiritBag.prefab";
        static string BagSource=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias"));
        static string BagPackage=>Path.Combine(BagSource,"GUI/Bundles",BagBundle);
        static readonly string[] BagElements={"Anemo","Cryo","Dendro","Electro","Geo","Hydro","Pyro"};

        // Native textures need not be CPU-readable in the player. Bound the entire idle cycle
        // here, and apply it only when both the sprite name and original dimensions match.
        static string IdleBounds()
        {
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../../开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/GameResources/AnimationLib"));
            var entries=new List<PanelSurface.FrameBounds>();
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                foreach(string folder in Directory.GetDirectories(root,"Idle",SearchOption.AllDirectories))
                {
                    var files=Directory.GetFiles(folder,"*.png").OrderBy(f=>f.Length).ThenBy(f=>f,StringComparer.Ordinal).ToArray();
                    if(files.Length==0)continue;
                    int left=int.MaxValue,right=0,bottom=int.MaxValue,top=0,w=0,h=0;
                    bool uniform=true;
                    foreach(string file in files)
                    {
                        if(!texture.LoadImage(File.ReadAllBytes(file)))throw new InvalidDataException(file);
                        if(w!=0&&(w!=texture.width||h!=texture.height)){uniform=false;break;}
                        w=texture.width;h=texture.height;
                        var pixels=texture.GetPixelData<Color32>(0);
                        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                        {
                            if(pixels[y*w+x].a<8)continue;
                            left=Math.Min(left,x);right=Math.Max(right,x+1);
                            bottom=Math.Min(bottom,y);top=Math.Max(top,y+1);
                        }
                    }
                    if(!uniform||left>=right||bottom>=top)continue;
                    var box=UnityEngine.Rect.MinMaxRect((float)left/w,(float)bottom/h,(float)right/w,(float)top/h);
                    entries.Add(new PanelSurface.FrameBounds{name=Path.GetFileNameWithoutExtension(files[0]),width=w,height=h,visible=box});
                }
            }
            finally{Object.DestroyImmediate(texture);}
            var table=new PanelSurface.BoundsTable{entries=entries.GroupBy(e=>e.name).Where(g=>g.Count()==1)
                .Select(g=>g.First()).OrderBy(e=>e.name,StringComparer.Ordinal).ToArray()};
            if(table.entries.Length==0)throw new InvalidDataException("No idle bounds found.");
            return JsonUtility.ToJson(table);
        }

        public static void BuildSpiritBag()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task BuildSpiritBag");
            if(File.Exists(BagPalette)||File.Exists(BagBounds))throw new IOException("A palette already exists at "+BagPalette);
            EditorSceneManager.OpenScene(Bag.SceneFile,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<SpiritBagPreview>();
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/BagBundle"))).FullName;
            var palette=new Texture2D(1,1){name="BagPalette"};
            AssetDatabase.CreateAsset(palette,BagPalette);
            try
            {
                // Copy the art, never the editor-only scene, demo scripts, sample data or host frames.
                void Add(string id,Texture2D texture,Vector4 border=default)
                {
                    texture.name=id+" Texture";texture.hideFlags=HideFlags.None;
                    AssetDatabase.AddObjectToAsset(texture,palette);
                    var icon=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect,border);
                    icon.name=id;AssetDatabase.AddObjectToAsset(icon,palette);
                }
                void FileIcon(string name,string file,int border=0)
                {
                    var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                    if(!texture.LoadImage(File.ReadAllBytes(Path.Combine(BagSource,file))))throw new InvalidDataException(file);
                    Add(name,texture,Vector4.one*border);
                }
                foreach(var name in BagElements)FileIcon(name.ToLowerInvariant(),"ModResource/Images/Buff/GenshinImpact/"+name+".png",2);
                FileIcon("Bag","GUI/Map/spirit.png");
                for(int i=0;i<=8;i++)Add("Glyph"+i,Object.Instantiate(demo.Glyph(i).texture));
                Add("Medallion",Object.Instantiate(demo.Seal().texture));
                Add("Ring",Object.Instantiate(demo.Seal(true).texture));
                File.WriteAllText(BagBounds,IdleBounds());
                AssetDatabase.ImportAsset(BagBounds,ImportAssetOptions.ForceSynchronousImport);
                foreach(string path in new[]{"Surfaces/Candidate","Surfaces/CandidateSelected","Buttons/ButtonFace",
                    "Inputs/SegmentSelected","Buttons/ButtonRim","Buttons/PrimaryRim"})
                {
                    var source=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Core/GUI/Common/"+path.Replace("/","/Sprites/")+".png");
                    var sprite=Object.Instantiate(source);sprite.name=Path.GetFileName(path);
                    AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(BagPalette,ImportAssetOptions.ForceSynchronousImport);
                var request=new AssetBundleBuild{assetBundleName=BagBundle,assetNames=new[]{BagMaster,BagPalette,BagBounds}};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{request},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(BagBundle).Length!=0)throw new InvalidDataException(BagBundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,BagBundle));
                CheckBagPackage(bytes);
                LibraryArtwork.WriteChanged(BagPackage,bytes);
                Debug.Log("[LibraryGUI] Built "+BagBundle+" ("+bytes.Length+" bytes)");
            }
            finally
            {
                if(AssetDatabase.GetAssetPath(palette)==BagPalette)AssetDatabase.DeleteAsset(BagPalette);
                if(File.Exists(BagBounds))AssetDatabase.DeleteAsset(BagBounds);
            }
        }
        static void CheckBagPackage(byte[] bytes)
        {
            var pack=AssetBundle.LoadFromMemory(bytes);
            if(!pack)throw new IOException(BagBundle);
            try
            {
                var master=pack.LoadAsset<GameObject>(BagMaster);
                var sprites=pack.LoadAssetWithSubAssets<Sprite>(BagPalette).ToDictionary(s=>s.name);
                PanelSurface.ValidatePrefab(master);
                if(!pack.LoadAsset<TextAsset>(BagBounds)||pack.GetAllAssetNames().Length!=3||sprites.Count!=25||
                   sprites.Values.Any(s=>!s.texture)||BagElements.Any(n=>sprites[n.ToLowerInvariant()].border!=Vector4.one*2))
                    throw new InvalidDataException("Invalid released panel or sprite palette "+sprites.Count);
            }
            finally{pack.Unload(true);}
        }
    }
}
