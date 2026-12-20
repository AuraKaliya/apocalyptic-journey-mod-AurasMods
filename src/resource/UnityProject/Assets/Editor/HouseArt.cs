using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Gui.Preview;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static string HouseArtRoot=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias/GUI"));

        public static void BuildHouseArt()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task BuildHouseArt.");
            foreach(var pair in new[]{("SpiritKeeper",PackKeeper()),("FamiliarCottage",PaintCottage())})
                try
                {
                    string folder=Directory.CreateDirectory(Path.Combine(HouseArtRoot,"House")).FullName;
                    LibraryArtwork.WriteChanged(Path.Combine(folder,pair.Item1+".png"),pair.Item2.EncodeToPNG());
                    Debug.Log("[LibraryGUI] House atlas "+pair.Item1+" "+pair.Item2.width+" x "+pair.Item2.height);
                }
                finally{Object.DestroyImmediate(pair.Item2);}
        }

        // Keep every source pixel on the same foot baseline. Two clear texels protect the bilinear sampler.
        static Texture2D PackKeeper()
        {
            const int count=24,columns=6;
            string folder=Path.Combine(HostReference.Assets,"GameResources/AnimationLib/使魔猫猫/Idle");
            var frames=new List<Color32[]>();
            int left=int.MaxValue,bottom=int.MaxValue,right=0,top=0,w=0,h=0;
            var source=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                for(int n=1;n<=count;n++)
                {
                    string file=Path.Combine(folder,"使魔猫猫（帽子）"+n+".png");
                    if(!source.LoadImage(File.ReadAllBytes(file))||n>1&&(w!=source.width||h!=source.height))
                        throw new InvalidDataException(file);
                    w=source.width;h=source.height;
                    var pixels=source.GetPixels32();frames.Add(pixels);
                    for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(pixels[y*w+x].a!=0)
                    {
                        left=Math.Min(left,x);bottom=Math.Min(bottom,y);
                        right=Math.Max(right,x+1);top=Math.Max(top,y+1);
                    }
                }
            }
            finally{Object.DestroyImmediate(source);}
            if(right<=left||top<=bottom)throw new InvalidDataException("No visible pose.");
            int width=right-left+4,height=top-bottom+4;
            var atlas=new Texture2D(width*columns,height*(count/columns),TextureFormat.RGBA32,false);
            var data=new Color32[atlas.width*atlas.height];
            for(int n=0;n<count;n++)
            {
                int u=n%columns*width+2,v=atlas.height-(n/columns+1)*height+2;
                for(int y=bottom;y<top;y++)
                    Array.Copy(frames[n],y*w+left,data,(v+y-bottom)*atlas.width+u,right-left);
            }
            atlas.SetPixels32(data);atlas.Apply();return atlas;
        }

        static Texture2D PaintCottage()
        {
            var src=File.ReadAllLines(Path.Combine(HouseArtRoot,"Sources/House/FamiliarCottage.pixels"));
            int cut=Array.IndexOf(src,"---");
            var ink=new Dictionary<char,Color32>{{'.',new Color32(0,0,0,0)}};
            foreach(string row in src.Take(cut))
            {
                if(row.Length!=8||!ColorUtility.TryParseHtmlString("#"+row.Substring(2),out var color))
                    throw new InvalidDataException(row);
                ink.Add(row[0],color);
            }
            var grid=src.Skip(cut+1).ToArray();
            if(grid.Length!=40||grid.Any(row=>row.Length!=64))throw new InvalidDataException("Cottage grid needs 64 x 40 cells.");
            // Light changes affect only the windows. The silhouette and moonlit stone remain fixed.
            const int scale=3;
            var atlas=new Texture2D(256*scale,40*scale,TextureFormat.RGBA32,false);
            var pixels=new Color32[atlas.width*atlas.height];
            for(int n=0;n<4;n++)
            for(int y=0;y<40;y++)for(int x=0;x<64;x++)
            {
                char index=grid[y][x];Color32 color=ink[index];
                if("JLS".Contains(index)&&y>20)
                    color=Color.Lerp(color,new Color32(237,105,74,255),n==0?.32f:n==2?0:.14f);
                int root=((39-y)*atlas.width+x+64*n)*scale;
                for(int i=0;i<scale;i++)for(int j=0;j<scale;j++)pixels[root+i*atlas.width+j]=color;
            }
            atlas.SetPixels32(pixels);atlas.Apply();return atlas;
        }
    }
}
