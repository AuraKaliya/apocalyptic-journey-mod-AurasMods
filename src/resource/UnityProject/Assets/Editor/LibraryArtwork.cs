using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace Aura.Gui.Editor
{
    // Source artwork lives outside Assets. No source texture or AI prompt is bundled.
    internal static class LibraryArtwork
    {
        internal const string Folder = "Assets/Core/GUI/LibraryBook";
        internal static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "../../Core/GUI"));
        [Serializable] internal sealed class Set
        {
            public string theme, reference, referenceSha256, spreadReference, spreadSha256;
            public Art[] assets;
        }
        [Serializable] internal sealed class Art
        {
            public string id, sha256, owner;
            public bool fullBleed;
            public int width, height, artWidth, artHeight, border;
            public string Owner => string.IsNullOrEmpty(owner) ? "Core" : owner;
            public string PathName => "Assets/" + Owner + "/GUI/LibraryBook/Sprites/" + id + ".png";
        }
        internal static Set Read() => JsonUtility.FromJson<Set>(File.ReadAllText(Path.Combine(Root, "LibraryBook.json")));
        internal static void WriteChanged(string path, byte[] data)
        {
            if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(data)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // A preview or diff reader may still hold the previous bundle mapped. Replace the
            // complete, validated file without truncating bytes underneath existing readers.
            if(path.EndsWith(".bundle",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))
            {
                string next=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    File.WriteAllBytes(next,data);
                    File.Replace(next,path,null);
                }
                finally { if(File.Exists(next))File.Delete(next); }
                return;
            }
            File.WriteAllBytes(path, data);
        }

        private static byte[] Source(string file, string hash)
        {
            var bytes = File.ReadAllBytes(Path.Combine(Root, file));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            if (actual != hash) throw new InvalidDataException(file + " has changed. Review artwork and update the source digest.");
            return bytes;
        }

        [MenuItem("Aura/GUI/Import library art")]
        public static void Import()
        {
            var set = Read();
            Source(set.reference, set.referenceSha256);
            if(!string.IsNullOrEmpty(set.spreadReference))Source(set.spreadReference,set.spreadSha256);
            foreach (Art art in set.assets)
            {
                var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (art.Owner != "Core" && art.Owner != "Terrias" && art.Owner != "AuraTools")
                        throw new InvalidDataException("Unknown GUI owner " + art.Owner);
                    if (!source.LoadImage(Source("../../"+art.Owner+"/GUI/Sources/" + set.theme + "/" + art.id + ".png", art.sha256)))
                        throw new InvalidDataException(art.id);
                    WriteChanged(art.PathName, Prepare(source, art));
                }
                finally { UnityEngine.Object.DestroyImmediate(source); }
                AssetDatabase.ImportAsset(art.PathName, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(art.PathName);
                if (!sprite || sprite.rect.width != art.width || sprite.rect.height != art.height ||
                    sprite.border != Vector4.one * art.border || sprite.pixelsPerUnit != 200)
                    throw new InvalidDataException("Sprite import mismatch: " + art.PathName);
            }
        }

        // Keep the antialiased contour. Alpha 8 defines the useful region for these opaque symbols
        // only. Do not apply this profile to soft shadows, transparent glass or glow textures.
        static byte[] Prepare(Texture2D source, Art art)
        {
            var data = source.GetPixels32();
            int w = source.width, h = source.height, l = w, b = h, r = -1, t = -1;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (data[y*w+x].a < 8) continue;
                l = Math.Min(l,x); r = Math.Max(r,x); b = Math.Min(b,y); t = Math.Max(t,y);
            }
            if (art.fullBleed) { l=b=0; r=w-1; t=h-1; }
            else if (l <= 0 || b <= 0 || r >= w-1 || t >= h-1 || r < l || t < b)
                throw new InvalidDataException("Empty or clipped source: " + art.id);
            int width = r-l+1, height = t-b+1;
            double ratio = Math.Min((double)art.artWidth/width, (double)art.artHeight/height);
            int tw = (int)Math.Round(width*ratio), th = (int)Math.Round(height*ratio);
            if(art.fullBleed) { tw=art.width; th=art.height; }
            int left = (art.width-tw)/2, bottom = (art.height-th)/2;
            if ((!art.fullBleed && (left < 1 || bottom < 1)) || tw < 1 || th < 1 || 2*art.border >= Math.Min(tw,th))
                throw new InvalidDataException("Invalid inset or border: " + art.id);
            // Integrate the covered source area with alpha weighting. No matte RGB bleeds into the edge.
            var pixels = new Color32[art.width*art.height];
            for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                double x0 = l + (double)x*width/tw, x1 = l + (double)(x+1)*width/tw;
                double y0 = b + (double)y*height/th, y1 = b + (double)(y+1)*height/th;
                double red = 0, green = 0, blue = 0, alpha = 0;
                for (int sy = (int)y0; sy < y1; sy++)
                for (int sx = (int)x0; sx < x1; sx++)
                {
                    var c = data[sy*w+sx];
                    if (c.a < 8) continue;
                    double area = (Math.Min(sx+1,x1)-Math.Max(sx,x0))*(Math.Min(sy+1,y1)-Math.Max(sy,y0));
                    double weight = area * (c.a >= 240 ? 255 : c.a);
                    alpha += weight;
                    red += c.r*weight; green += c.g*weight; blue += c.b*weight;
                }
                if (alpha > 0) pixels[(y+bottom)*art.width+x+left] = new Color32(
                    Byte(red/alpha), Byte(green/alpha), Byte(blue/alpha), Byte(alpha/((x1-x0)*(y1-y0))));
            }
            var dst = new Texture2D(art.width, art.height, TextureFormat.RGBA32, false);
            try
            {
                dst.SetPixels32(pixels);
                dst.Apply();
                Debug.Log($"[LibraryArt] {art.id} source={w}x{h} useful={width}x{height} placed={tw}x{th} border={art.border}");
                return dst.EncodeToPNG();
            }
            finally { UnityEngine.Object.DestroyImmediate(dst); }
        }
        private static byte Byte(double value) => (byte)Math.Max(0,Math.Min(255,Math.Round(value)));
    }

    internal sealed class LibrarySpriteImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/GUI/LibraryBook/Sprites/")) return;
            var art = LibraryArtwork.Read().assets.SingleOrDefault(a => a.PathName == assetPath);
            if (art == null) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = 200;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.sRGBTexture = true;
            ti.isReadable = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.spriteBorder = Vector4.one * art.border;
            var s = new TextureImporterSettings();
            ti.ReadTextureSettings(s);
            s.spriteMeshType = SpriteMeshType.FullRect;
            s.spriteAlignment = (int)SpriteAlignment.Center;
            s.spritePivot = new Vector2(.5f,.5f);
            s.spriteGenerateFallbackPhysicsShape = false;
            ti.SetTextureSettings(s);
        }
    }
}
