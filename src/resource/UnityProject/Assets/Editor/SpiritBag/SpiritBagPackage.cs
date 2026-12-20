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

        // Keep the poster and the full loop separate. Native textures need not be CPU-readable in the player.
        static string IdleBounds()
        {
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../../开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/GameResources/AnimationLib"));
            var entries=new List<PanelSurface.FrameBounds>();
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                var native=Directory.GetDirectories(root,"Idle",SearchOption.AllDirectories)
                    .Select(path=>(path,key:"AnimationLib/"+Path.GetRelativePath(root,path).Replace('\\','/')));
                var packaged=Path.Combine(BagSource,"ModResource/AnimationLib");
                var own=Directory.GetDirectories(packaged,"Idle",SearchOption.AllDirectories)
                    .Select(path=>(path,key:"Mods/Terrias/ModResource/AnimationLib/"+Path.GetRelativePath(packaged,path).Replace('\\','/')));
                foreach(var (folder,key) in native.Concat(own))
                {
                    var files=Directory.GetFiles(folder,"*.png").OrderBy(f=>f.Length).ThenBy(f=>f,StringComparer.Ordinal).ToArray();
                    if(files.Length==0)continue;
                    int left=int.MaxValue,right=0,bottom=int.MaxValue,top=0,w=0,h=0;
                    bool uniform=true;
                    Rect still=default;
                    Rect Bounds()=>UnityEngine.Rect.MinMaxRect((float)left/w,(float)bottom/h,(float)right/w,(float)top/h);
                    foreach(string file in files)
                    {
                        if(!texture.LoadImage(File.ReadAllBytes(file)))throw new InvalidDataException(file);
                        if(w!=0&&(w!=texture.width||h!=texture.height)){uniform=false;break;}
                        w=texture.width;h=texture.height;
                        // LoadImage can change the storage to ARGB32. GetPixelData<Color32>().a then reads blue.
                        var pixels=texture.GetPixels32();
                        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                        {
                            if(pixels[y*w+x].a<8)continue;
                            left=Math.Min(left,x);right=Math.Max(right,x+1);
                            bottom=Math.Min(bottom,y);top=Math.Max(top,y+1);
                        }
                        if(file==files[0] && left<right && bottom<top)still=Bounds();
                    }
                    if(!uniform||still.width<=0)continue;
                    entries.Add(new PanelSurface.FrameBounds{folder=key,name=Path.GetFileNameWithoutExtension(files[0]),
                        width=w,height=h,still=still,visible=Bounds()});
                }
            }
            finally{Object.DestroyImmediate(texture);}
            var table=new PanelSurface.BoundsTable{entries=entries.OrderBy(e=>e.folder,StringComparer.Ordinal).ToArray()};
            if(table.entries.Length==0)throw new InvalidDataException("No idle bounds found.");
            return JsonUtility.ToJson(table);
        }

        public static void BuildSpiritBag()=>BuildSpiritPanel(false);
        public static void BuildSpiritWarehouse()=>BuildSpiritPanel(true);
        const string WishMaster=Bag.Warehouse.PathRoot+"/WishPresentation.prefab";
        static void BuildSpiritPanel(bool warehouse)
        {
            string bundle=warehouse?"spiritwarehouse.bundle":BagBundle;
            string path=warehouse?"Assets/SpiritWarehousePalette.asset":BagPalette;
            string bounds=warehouse?"Assets/SpiritWarehousePalette.bytes":BagBounds;
            string master=warehouse?Bag.Warehouse.PathRoot+"/SpiritWarehouse.prefab":BagMaster;
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 for panel bundles");
            if(File.Exists(path)||File.Exists(bounds))throw new IOException("A palette already exists at "+path);
            EditorSceneManager.OpenScene(warehouse?Bag.Warehouse.ScenePath:Bag.SceneFile,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<SpiritDetailPreview>();
            var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui",warehouse?"WarehouseBundle":"BagBundle"))).FullName;
            var palette=new Texture2D(1,1){name=warehouse?"WarehousePalette":"BagPalette"};
            AssetDatabase.CreateAsset(palette,path);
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
                if(demo is SpiritWarehousePreview vault)
                {
                    for(int i=0;i<=10;i++)Add("Mark"+i,Object.Instantiate(vault.Mark(i).texture));
                    FileIcon("WishFrame","GUI/Sources/SpiritWarehouse/WishFrame.png");
                    FileIcon("WishBackdrop","GUI/Sources/SpiritWarehouse/WishBackdrop.png");
                }
                File.WriteAllText(bounds,IdleBounds());
                AssetDatabase.ImportAsset(bounds,ImportAssetOptions.ForceSynchronousImport);
                var names=new List<string>{"Surfaces/Candidate","Surfaces/CandidateSelected","Buttons/ButtonFace",
                    "Inputs/SegmentSelected","Buttons/ButtonRim","Buttons/PrimaryRim"};
                if(warehouse)names.Add("Icons/SearchLens");
                foreach(string sourcePath in names)
                {
                    var source=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Core/GUI/Common/"+sourcePath.Replace("/","/Sprites/")+".png");
                    var sprite=Object.Instantiate(source);sprite.name=Path.GetFileName(sourcePath);
                    AssetDatabase.AddObjectToAsset(sprite,palette);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var assets=new List<string>{master,path,bounds};
                if(warehouse)assets.Add(WishMaster);
                var request=new AssetBundleBuild{assetBundleName=bundle,assetNames=assets.ToArray()};
                var result=BuildPipeline.BuildAssetBundles(output,new[]{request},
                    BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
                if(!result||result.GetAllDependencies(bundle).Length!=0)throw new InvalidDataException(bundle);
                var bytes=File.ReadAllBytes(Path.Combine(output,bundle));
                CheckSpiritPackage(bytes,master,path,bounds,warehouse);
                LibraryArtwork.WriteChanged(Path.Combine(BagSource,"GUI/Bundles",bundle),bytes);
                Debug.Log("[LibraryGUI] Built "+bundle+" ("+bytes.Length+" bytes)");
            }
            finally
            {
                if(AssetDatabase.GetAssetPath(palette)==path)AssetDatabase.DeleteAsset(path);
                if(File.Exists(bounds))AssetDatabase.DeleteAsset(bounds);
            }
        }
        static void CheckBagPackage(byte[] bytes)=>CheckSpiritPackage(bytes,BagMaster,BagPalette,BagBounds,false);
        static void CheckSpiritPackage(byte[] bytes,string prefab,string path,string bounds,bool warehouse)
        {
            var pack=AssetBundle.LoadFromMemory(bytes);
            if(!pack)throw new IOException(prefab);
            try
            {
                var sprites=pack.LoadAssetWithSubAssets<Sprite>(path).ToDictionary(s=>s.name);
                PanelSurface.ValidatePrefab(pack.LoadAsset<GameObject>(prefab));
                if(warehouse)PanelSurface.ValidatePrefab(pack.LoadAsset<GameObject>(WishMaster));
                if(!pack.LoadAsset<TextAsset>(bounds)||pack.GetAllAssetNames().Length!=(warehouse?4:3)||sprites.Count!=(warehouse?39:25)||
                   sprites.Values.Any(s=>!s.texture)||BagElements.Any(n=>sprites[n.ToLowerInvariant()].border!=Vector4.one*2))
                    throw new InvalidDataException("Invalid released panel or sprite palette "+sprites.Count);
                var poses=PanelSurface.ReadBounds(pack.LoadAsset<TextAsset>(bounds).text).entries.ToDictionary(p=>p.folder);
                // Build 27493125. The invisible colour bleed on this sheet extends 31 pixels beyond the alpha.
                var witch=poses["AnimationLib/失心魔女/Idle"];
                if(witch.still!=new Rect(158/512f,194/512f,188/512f,262/512f) ||
                    witch.visible!=new Rect(158/512f,194/512f,188/512f,269/512f) ||
                    poses["AnimationLib/卡洛琳/Idle"].width==poses["AnimationLib/卡洛琳一阶段/Idle"].width ||
                    poses["Mods/Terrias/ModResource/AnimationLib/WuNa_e/Idle"].still.width<=0 ||
                    poses["Mods/Terrias/ModResource/AnimationLib/SecondSunWeel_e/Idle"].still.width<=0)
                    throw new InvalidDataException("Invalid spirit alpha bounds in "+bounds);
            }
            finally{pack.Unload(true);}
        }
    }
}
