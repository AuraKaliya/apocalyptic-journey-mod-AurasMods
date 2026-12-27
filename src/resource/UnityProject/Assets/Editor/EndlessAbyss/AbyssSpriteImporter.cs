using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace Aura.Gui.Editor
{
    internal sealed class AbyssSpriteImporter : AssetPostprocessor
    {
        internal const string Folder="Assets/Terrias/GUI/EndlessAbyss/";
        const string Sprites=Folder+"Sprites/";
        void OnPreprocessTexture()
        {
            if(!assetPath.StartsWith(Sprites,StringComparison.Ordinal))return;
            var ti=(TextureImporter)assetImporter;
            ti.textureType=TextureImporterType.Sprite;
            ti.spriteImportMode=SpriteImportMode.Single;
            ti.spritePixelsPerUnit=200;
            ti.alphaSource=TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency=true;
            ti.textureCompression=TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled=false;
            ti.sRGBTexture=true;
            ti.isReadable=false;
            ti.npotScale=TextureImporterNPOTScale.None;
            ti.wrapMode=TextureWrapMode.Clamp;
            ti.filterMode=FilterMode.Bilinear;
            var settings=new TextureImporterSettings();
            ti.ReadTextureSettings(settings);
            if(Path.GetFileNameWithoutExtension(assetPath) is "Tablet" or "Gilt")
                settings.spriteBorder=Vector4.one*72;
            settings.spriteMeshType=SpriteMeshType.FullRect;
            settings.spriteAlignment=(int)SpriteAlignment.Center;
            settings.spritePivot=Vector2.one*.5f;
            settings.spriteGenerateFallbackPhysicsShape=false;
            ti.SetTextureSettings(settings);
        }

        [Serializable] sealed class Sheet { public Part[] layouts,files; public int pixelsPerUnit; }
        [Serializable] sealed class Part { public string id,sha256; public int width,height; }
        internal static Sprite Read(string id)
        {
            string path=Sprites+id+".png";
            var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
            return sprite?sprite:throw new FileNotFoundException("Missing abyss sprite "+path);
        }

        internal static void Verify()
        {
            string path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias/GUI/Masters/EndlessAbyss/Sprites.json"));
            var inventory=JsonUtility.FromJson<Sheet>(File.ReadAllText(path));
            using var hash=SHA256.Create();
            foreach(var item in inventory.layouts)
            {
                var xml=File.ReadAllText(Path.Combine(Path.GetDirectoryName(path),item.id+".svg")).Replace("\r\n","\n");
                var bytes=System.Text.Encoding.UTF8.GetBytes(xml);
                var digest=BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                if(digest!=item.sha256)throw new InvalidDataException("Regenerate abyss sprites for "+item.id);
            }
            foreach(var item in inventory.files)
            {
                var data=File.ReadAllBytes(Sprites+item.id+".png");
                var digest=BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant();
                var sprite=Read(item.id);
                if(item.id is "Gilt" or "Tablet"&&sprite.border!=Vector4.one*72)
                    throw new InvalidDataException("Invalid nine-slice border: "+item.id);
                if(digest!=item.sha256||sprite.rect.width!=item.width||sprite.rect.height!=item.height||
                   sprite.pixelsPerUnit!=inventory.pixelsPerUnit||sprite.texture.mipmapCount!=1||sprite.vertices.Length!=4)
                    throw new InvalidDataException("Check artwork and importer for "+item.id);
            }
            Debug.Log("[LibraryGUI] EndlessAbyss verified "+inventory.files.Length+" sprites");
        }
    }
}
