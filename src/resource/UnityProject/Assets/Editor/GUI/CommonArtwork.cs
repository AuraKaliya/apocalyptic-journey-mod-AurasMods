using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // An inactive passive prefab carries only references to sprites. No script or font
        // from the editor project is required to deserialize the common bundle in the host.
        [Serializable] sealed class ArtFile
        {
            public string id="",file="",sha256="",mode="",owner="";
            [NonSerialized] public string folder="Common";
            public int width=0,height=0;
            public int[] border=Array.Empty<int>(), design=Array.Empty<int>();
            public string Source=>Path.Combine(Resource,"Sources",folder,file);
            public string Asset=>"Assets/Core/GUI/Common/"+file.Replace("/","/Sprites/");
            public Vector4 Border=>mode=="Sliced"?new Vector4(border[0],border[1],border[2],border[3]):Vector4.zero;
        }
        [Serializable] sealed class Artwork { public ArtFile[] parts=Array.Empty<ArtFile>(); }
        static string Sheet=>Path.Combine(Resource,"Masters/Common/ArtSheet.json");
        static string Cards=>Path.Combine(Resource,"Masters/ToolCards/ArtSheet.json");
        static string Windows=>Path.Combine(Resource,"Masters/DetailWindows/ArtSheet.json");
        static string Sum(byte[] bytes)
        {
            using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        static ArtFile[] ArtFiles()
        {
            var common=JsonUtility.FromJson<Artwork>(File.ReadAllText(Sheet)).parts;
            var cards=JsonUtility.FromJson<Artwork>(File.ReadAllText(Cards)).parts.Where(p=>p.owner=="Core").ToArray();
            foreach(var p in cards)p.folder="ToolCards";
            var windows=JsonUtility.FromJson<Artwork>(File.ReadAllText(Windows)).parts;
            foreach(var p in windows)p.folder="DetailWindows";
            var deck=JsonUtility.FromJson<Artwork>(File.ReadAllText(Path.Combine(Resource,"Masters/CardDisplay/Components.json"))).parts;
            foreach(var p in deck)p.folder="CardDisplay";
            var parts=common.Concat(cards).Concat(windows).Concat(deck).ToArray();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in parts)
                if(!names.Add(p.id)||!Regex.IsMatch(p.id,"^[A-Z][A-Za-z0-9]+$")||
                   !Regex.IsMatch(p.file,"^[A-Z][A-Za-z]+/"+p.id+@"\.png$")||
                   p.design.Length!=2||p.design.Min()<=0||p.mode is not ("Sliced" or "Simple")||
                   p.mode=="Sliced"&&(p.border.Length!=4||p.border.Min()<0||
                      p.border[0]+p.border[2]>=p.width||p.border[1]+p.border[3]>=p.height))
                    throw new InvalidDataException("Invalid control art "+p.id);
            return parts;
        }
        static string ArtDigest()
        {
            // Hash only the Core part of the review sheet. Provider emblems ship in their own package.
            var cards=ArtFiles().Where(p=>p.folder!="Common").Select(p=>
                $"{p.id}|{p.file}|{p.mode}|{p.sha256}|{p.width}x{p.height}|{string.Join(",",p.design)}|{string.Join(",",p.border??Array.Empty<int>())}");
            return Sum(Encoding.UTF8.GetBytes(File.ReadAllText(Sheet).Replace("\r\n","\n")+"\n"+string.Join("\n",cards)));
        }
        static void ImportCommonArt(Library library)
        {
            var parts=ArtFiles();
            if(!library["ControlTheme"].slots.Where(s=>s.type=="Image").Select(s=>s.name).SequenceEqual(parts.Select(p=>p.id)))
                throw new InvalidDataException("Common theme slots do not match the control art sheet.");
            foreach(var p in parts)
            {
                var bytes=File.ReadAllBytes(p.Source);
                if(Sum(bytes)!=p.sha256)throw new InvalidDataException("Unreviewed art "+p.Source);
                Directory.CreateDirectory(Path.GetDirectoryName(p.Asset));
                LibraryArtwork.WriteChanged(p.Asset,bytes);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach(var p in parts)
            {
                var t=(TextureImporter)AssetImporter.GetAtPath(p.Asset);
                var settings=new TextureImporterSettings();
                t.ReadTextureSettings(settings);
                settings.textureType=TextureImporterType.Sprite;
                settings.spriteMode=(int)SpriteImportMode.Single;
                settings.spriteMeshType=SpriteMeshType.FullRect;
                settings.spritePixelsPerUnit=200;
                settings.spriteBorder=p.Border;
                settings.spriteExtrude=0;
                settings.mipmapEnabled=false;
                settings.readable=false;
                settings.alphaIsTransparency=true;
                settings.sRGBTexture=true;
                settings.npotScale=TextureImporterNPOTScale.None;
                settings.wrapMode=TextureWrapMode.Clamp;
                settings.filterMode=p.id=="TitleCrest"?FilterMode.Bilinear:FilterMode.Point;
                t.SetTextureSettings(settings);
                t.maxTextureSize=p.id=="TitleCrest"?256:2048;
                t.textureCompression=TextureImporterCompression.Uncompressed;
                if(AssetDatabase.WriteImportSettingsIfDirty(p.Asset)||!AssetDatabase.LoadAssetAtPath<Sprite>(p.Asset))
                    AssetDatabase.ImportAsset(p.Asset,ImportAssetOptions.ForceSynchronousImport);
            }
        }
        static bool ExtendTheme(GameObject root)
        {
            int before=root.transform.childCount;
            foreach(var p in ArtFiles())
            {
                if(root.transform.Find(p.id)!=null)continue;
                var layer=Layer((RectTransform)root.transform,p.id,Color.white);
                var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(p.Asset);
                if(!sprite)throw new InvalidDataException("Missing "+p.Asset);
                var image=layer.GetComponent<Image>();
                image.sprite=sprite;image.raycastTarget=false;
                image.type=p.mode=="Sliced"?Image.Type.Sliced:Image.Type.Simple;
                layer.sizeDelta=new Vector2(p.design[0],p.design[1]);
                layer.gameObject.SetActive(false);
            }
            return before!=root.transform.childCount;
        }
        static GameObject MakeTheme()
        {
            var root=new GameObject("ControlTheme",typeof(RectTransform),typeof(LayoutElement));
            root.SetActive(false);
            ExtendTheme(root);
            return root;
        }
        static HashSet<string> VerifyCommonArt(Library library)
        {
            var allowed=new HashSet<string>();
            var theme=library.Prefab("ControlTheme");
            var parts=ArtFiles();
            if(!theme||theme.transform.childCount!=parts.Length)throw new InvalidDataException("Incomplete control theme");
            foreach(var p in parts)
            {
                var image=Resolve(theme.transform,p.id).GetComponent<Image>();
                var sprite=image.sprite;
                var t=(TextureImporter)AssetImporter.GetAtPath(p.Asset);
                t.GetSourceTextureWidthAndHeight(out int width,out int height);
                if(!allowed.Add(p.Asset)||image.raycastTarget||image.gameObject.activeSelf||!sprite||
                   image.type!=(p.mode=="Sliced"?Image.Type.Sliced:Image.Type.Simple)||
                   AssetDatabase.GetAssetPath(sprite)!=p.Asset||sprite.border!=p.Border||
                   t.spritePixelsPerUnit!=200||p.mode=="Sliced"&&sprite.pixelsPerUnit!=200||
                   t.mipmapEnabled||t.isReadable||t.textureCompression!=TextureImporterCompression.Uncompressed||
                   width!=p.width||height!=p.height||Sum(File.ReadAllBytes(p.Source))!=p.sha256||Sum(File.ReadAllBytes(p.Asset))!=p.sha256)
                    throw new InvalidDataException($"Incorrect common art {p.id}, {width}x{height}, expected {p.width}x{p.height}, texture {t.textureCompression} / {t.spritePixelsPerUnit} PPU");
            }
            return allowed;
        }
    }
}
