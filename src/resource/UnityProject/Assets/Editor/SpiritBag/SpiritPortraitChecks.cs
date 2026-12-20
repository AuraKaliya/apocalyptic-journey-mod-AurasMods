using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        // Exercise the released prefab twice in the same slots. The editor owns only these local frame copies.
        static void CheckPortraitSlots(PanelSurface view,string thumbnail)
        {
            const string engine="AnimationLib/神圣审判机关/Idle",witch="AnimationLib/失心魔女/Idle";
            string game=Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../../../开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/GameResources"));
            var sprites=new System.Collections.Generic.Dictionary<string,Sprite>();
            Sprite[] Read(string folder)
            {
                if(!sprites.TryGetValue(folder,out var sprite))
                {
                    string file=Directory.GetFiles(Path.Combine(game,folder),"*.png")
                        .OrderBy(f=>f.Length).ThenBy(f=>f,StringComparer.Ordinal).First();
                    var texture=new Texture2D(2,2);
                    if(!texture.LoadImage(File.ReadAllBytes(file),true))throw new InvalidDataException(file);
                    sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                    sprite.name=Path.GetFileNameWithoutExtension(file);
                    sprites.Add(folder,sprite);
                }
                // The same first frame is enough to test the timeline, masks and object lifetimes here.
                int count=folder.EndsWith("眼睛/Idle",StringComparison.Ordinal)?32:folder.Contains("Special")||folder==engine?16:1;
                return Enumerable.Repeat(sprite,count).ToArray();
            }
            const string stage="Stage/Portrait";
            PanelSheet.Part Portrait(string path,bool motion)
            {
                var area=(RectTransform)view.transform.Find(path);
                return new PanelSheet.Part{Path=path,Key=motion?"motion":"still",Type=PanelSheet.Kind.Portrait,
                    Width=Mathf.RoundToInt(area.rect.width),Height=Mathf.RoundToInt(area.rect.height)};
            }
            void Bind(string folder)=>view.Bind(new[]{Portrait(stage,true),Portrait(thumbnail,false)},_=>null,_=>null,
                key=>PanelPose.Spirit(folder,key=="motion",Read),(_,_)=>{});
            Image[] Visible(string path)=>view.transform.Find(path).GetComponentsInChildren<Image>(true).Where(i=>i.enabled&&i.sprite).ToArray();
            try
            {
                Bind(engine);
                var layers=Visible(stage);
                var still=Visible(thumbnail);
                if(layers.Length!=6||still.Length!=6||layers.Any(i=>i.raycastTarget)||
                    layers[5].rectTransform.sizeDelta.x/layers[0].rectTransform.sizeDelta.x<1.27f)
                    throw new InvalidDataException("Invalid mechanism layers or hand scale");
                var tick=typeof(PanelSurface).GetMethod("TickPortraits",BindingFlags.Instance|BindingFlags.NonPublic);
                tick.Invoke(view,new object[]{Time.unscaledTime+4.25f});
                float Angle(int index)=>layers[index].rectTransform.localEulerAngles.z;
                if(Mathf.Abs(Mathf.DeltaAngle(Angle(2),-Angle(3)))>.1f||Mathf.Abs(Mathf.DeltaAngle(Angle(2),95.625f))>.2f||
                   Mathf.Abs(Mathf.DeltaAngle(Angle(5),90))>.1f||Mathf.Abs(Mathf.DeltaAngle(Angle(1),-90))>.1f||
                   !layers[4].sprite.name.Contains("裁决之刻")||still.Any(i=>i.rectTransform.localRotation!=Quaternion.identity))
                    throw new InvalidDataException("Mechanism clock leaked into a still or diverged from its native phase");
                foreach(var (time,angle,title) in new[]{(9.05f,-90f,"启明之刻"),(13.85f,0f,"圣械之刻")})
                {
                    tick.Invoke(view,new object[]{Time.unscaledTime+time});
                    if(Mathf.Abs(Mathf.DeltaAngle(Angle(5),angle))>.1f||Mathf.Abs(Mathf.DeltaAngle(Angle(1),-angle))>.1f||
                       !layers[4].sprite.name.Contains(title))throw new InvalidDataException("Wrong fate "+title);
                }
                if(PanelPose.Spirit(engine,true,path=>path.EndsWith("表盘/Idle",StringComparison.Ordinal)?Array.Empty<Sprite>():Read(path)).Frames!=null)
                    throw new InvalidDataException("An incomplete mechanism must allow the dictionary fallback");
                // A later material row is cloned from an already used slot. It must not retain a second sprite.
                string copy=thumbnail.Substring(0,thumbnail.LastIndexOf('/'))+"/RepeatedPortrait";
                var repeat=new PanelSheet.Part{Type=PanelSheet.Kind.Repeat,Path=copy,Value=thumbnail,
                    X=0,Y=0,Width=PanelSheet.Unchanged,Height=PanelSheet.Unchanged};
                var next=Portrait(thumbnail,false);next.Path=copy;next.Key="copy";
                view.Bind(new[]{Portrait(thumbnail,false),repeat,next},_=>null,_=>null,
                    key=>PanelPose.Spirit(key=="copy"?witch:engine,false,Read),(_,_)=>{});
                if(!Visible(copy).Single().sprite.name.StartsWith("失心魔女",StringComparison.Ordinal) ||
                    view.transform.Find(copy).GetComponentsInChildren<Image>(true).Length!=7)
                    throw new InvalidDataException("Cloned slot retained the template pose");
                Bind(witch);
                foreach(var path in new[]{stage,thumbnail})
                {
                    var body=Visible(path).Single().rectTransform;
                    var area=(RectTransform)body.parent;
                    if(body.sizeDelta.y<area.rect.height*1.65f||body.localRotation!=Quaternion.identity)
                        throw new InvalidDataException("An idle canvas was fitted without its alpha bounds "+path);
                }
                view.Bind(Array.Empty<PanelSheet.Part>(),_=>null,_=>null,_=>default,(_,_)=>{});
                if(Visible(stage).Length!=0||Visible(thumbnail).Length!=0||Visible(copy).Length!=0)
                    throw new InvalidDataException("Portrait survived unbind");
                Debug.Log("[LibraryGUI] Portrait slots, alpha fit, mechanism and rebind passed "+thumbnail);
            }
            finally
            {
                foreach(var sprite in sprites.Values)
                {
                    var texture=sprite.texture;
                    Object.DestroyImmediate(sprite);Object.DestroyImmediate(texture);
                }
            }
        }
    }
}
