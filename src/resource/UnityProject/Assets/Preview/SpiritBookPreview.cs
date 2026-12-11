#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Preview
{
    // Preview-only sample data. Each sample is layered over the actual nested prefabs, never saved to a bundle.
    [ExecuteAlways]
    public sealed partial class SpiritBookPreview : MonoBehaviour
    {
        public RectTransform book;
        public enum Spread { Collection,Training,Inventory,Formation }
        public Spread spread;
        public bool equipmentShortcut;
        readonly List<Object> temporary=new();
        readonly Dictionary<Transform,string> captions=new();
        static readonly string[] Names={"红心女仆","普拉提黏黏","混血狼裔","梅花侍从","方片舞者","黑桃骑士"};
        static readonly string[] Levels={"18","12","20","16","17","19"};
        static readonly string[] Parts={"flower","plume","sands","goblet","circlet","flower"};
        static readonly string[] Sets={"gladiators-finale","shimenawas-reminiscence","golden-troupe","deepwood-memories","husk-of-opulent-dreams","viridescent-venerer"};
        static string Native=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../开发参考资料/资源解包/25641160/ExportedProject/Assets"));
        static string Town=>Path.Combine(Native,"Resources/icon/ui_icons/native/魔女小镇");
        static string Artifact(int n)=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias/Resources/Companions/Art",Sets[n]+"."+Parts[n]+".png"));
        static string Actor(int n,string folder)
        {
            var dir=Path.Combine(Native,"GameResources/AnimationLib",Names[n],folder);
            return Directory.Exists(dir)?Directory.GetFiles(dir,"*.png").OrderBy(s=>s.Length).ThenBy(s=>s).FirstOrDefault():null;
        }
        void OnEnable(){if(!Application.isBatchMode)EditorApplication.delayCall+=Refresh;}
        void OnValidate()
        {
            if(!Application.isBatchMode && isActiveAndEnabled)
            {EditorApplication.delayCall-=Refresh;EditorApplication.delayCall+=Refresh;}
        }
        void Refresh()
        {
            if(!this || !isActiveAndEnabled || !book)return;
            if(book.name=="SpiritArchive")Draw(spread,equipmentShortcut);
            else DrawProfile(chapter);
        }
        void OnDisable()
        {
            EditorApplication.delayCall-=Refresh;
            Clear();
        }
        void Clear()
        {
            for(int i=temporary.Count-1;i>=0;i--)if(temporary[i])DestroyImmediate(temporary[i]);
            temporary.Clear();captions.Clear();
        }
        RectTransform Layer(Transform parent)
        {
            var go=new GameObject("Local preview",typeof(RectTransform)){hideFlags=HideFlags.HideAndDontSave};
            temporary.Add(go);
            go.layer=parent.gameObject.layer;
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);
            r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
            r.sizeDelta=r.anchoredPosition=Vector2.zero;
            return r;
        }
        void ImageAt(Transform parent,string file,Rect? crop=null,bool stretch=false,bool behind=false)
        {
            if(!parent || string.IsNullOrEmpty(file) || !File.Exists(file))return;
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            temporary.Add(texture);
            if(!texture.LoadImage(File.ReadAllBytes(file),true))return;
            texture.filterMode=parent.name=="Art.0"?FilterMode.Bilinear:FilterMode.Point;
            var r=Layer(parent);
            if(behind)r.SetAsFirstSibling();
            var image=r.gameObject.AddComponent<RawImage>();
            image.raycastTarget=false;
            image.texture=texture;
            if(crop.HasValue)
            {
                var uv=crop.Value;
                image.uvRect=new Rect(uv.x/texture.width,uv.y/texture.height,uv.width/texture.width,uv.height/texture.height);
            }
            if(!stretch)
            {
                var fit=r.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=texture.width*image.uvRect.width/(texture.height*image.uvRect.height);
            }
        }
        public void Draw(Spread current,bool equipForSelected=false)
        {
            Clear();
            // A fontless TMP object cannot cull against the ScrollRect in edit mode.
            // Only this scene uses transient system-font labels. Runtime binds native fonts before activation.
            foreach(var text in book.GetComponentsInChildren<TMP_Text>(true))if(!text.font)text.enabled=false;
            ImageAt(book,Path.Combine(Town,"书籍底面.png"),null,true,true);
            foreach(Spread id in Enum.GetValues(typeof(Spread)))
            {
                book.Find("Bookmarks/"+id+"/Selected").gameObject.SetActive(current==id);
                book.Find("Pages/"+id).gameObject.SetActive(current==id);
            }
            var page=book.Find("Pages/"+current);
            var left=page.Find("Left");
            var right=page.Find("Right");
            bool inventory=current==Spread.Inventory;
            void Set(string path,string value){var node=page.Find(path);if(node)captions[node]=value;}
            Set("Left/Tools/SearchBar/Search/Viewport/Hint",inventory?"搜索圣遗物":"搜索精灵");
            for(int i=0;i<6;i++)
            {
                string key="Left/Grid/Viewport/Rows/Cell"+i;
                var cell=page.Find(key);
                ImageAt(cell.Find("Clip/Portrait"),inventory?Artifact(i):Actor(i,"Dict"));
                Set(key+"/Caption",inventory?"Lv. "+(i%5+1):"Lv. "+Levels[i]);
                cell.Find("Selected").gameObject.SetActive(i==0);
                var parent=current==Spread.Collection?left.Find("Roster/Slot"+i):current==Spread.Formation?right.Find("Roster/Position"+i+"/Slot"):null;
                if(parent && i<2)
                {
                    parent.Find("Empty").gameObject.SetActive(false);
                    parent.Find("Filled").gameObject.SetActive(true);
                    ImageAt(parent.Find("Filled/Portrait"),Actor(i,"Dict"));
                }
                Set("Right/Roster/Position"+i+"/Name",i<2?Names[i]:"空位 "+(i+1));
            }
            Set("Left/Focus","红心女仆    Lv. 18");
            Set("Left/Count",inventory?"仓库    36 件":"共 58 只");
            Set("Right/Name",inventory?"角斗士的留恋":"红心女仆");
            Set("Right/Level","Lv. 18");
            Set("Right/Health","126");Set("Right/Attack","32");Set("Right/Armor","18");
            Set("Right/Experience","经验     186 / 320");Set("Right/Aptitude","资质   98");
            Set("Right/Element","元素    火");Set("Right/Passive","被动    —");
            Set("Right/Capacity","2 / 6");Set("Right/Position","当前位于第 1 位");
            for(int i=0;i<4;i++)Set("Right/Origin"+i,new[]{"魔力   14","精神   12","幸运   8","感知   11"}[i]);
            for(int i=0;i<3;i++)Set("Right/Skill"+i+"/Name","意图 "+(i+1));
            if(inventory)
            {
                Set("Right/Context",equipForSelected?"为「红心女仆」更换装备    Lv. 18":"全局仓库");
                Set("Right/Equip/Label",equipForSelected?"更换装备":"穿戴");
                Set("Right/Quality","花    ·    3 星    ·    Lv. 1");
                Set("Right/Wearer","穿戴者    红心女仆");
                Set("Right/Primary","生命   + 12");Set("Right/Extra0","感知   + 2");Set("Right/Extra1","魔力   + 1");
                Set("Right/Set","角斗士的终幕礼");Set("Right/Preset","未加入预设");
                ImageAt(right.Find("Mount/Icon"),Artifact(0));
            }
            if(current==Spread.Collection || current==Spread.Training)
                ImageAt(right.Find("Showcase/Body"),Actor(0,"Idle"),new Rect(146,0,189,356));
            var rows=(RectTransform)left.Find("Grid/Viewport/Rows");
            rows.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,inventory?2740:4570);
            if(current==Spread.Collection)
                for(int i=0;i<5;i++)
                {
                    var slot=right.Find("Worn/Part"+i);
                    ImageAt(slot.Find("Icon"),Artifact(i));
                    captions[slot.Find("Symbol")]="";
                }
            DrawLabels(right);
        }
        void DrawLabels(Transform right)
        {
            foreach(var b in right.GetComponentsInChildren<Button>(true))
                if(b.transform.Find("Label") && (b.interactable || book.name=="SpiritArchive"))
                    ImageAt(b.transform,Path.Combine(Town,"子菜单散件.png"),new Rect(328,982,235,69),true,true);
            var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},24);
            if(!font)return;
            temporary.Add(font);
            foreach(var t in book.GetComponentsInChildren<TMP_Text>(true))
            {
                if(t.font || !t.gameObject.activeInHierarchy)continue;
                string value=captions.TryGetValue(t.transform,out var v)?v:t.text;
                if(string.IsNullOrEmpty(value))continue;
                if(value=="▾")value="▼";
                if(value=="✧")value="◇";
                var label=Layer(t.transform).gameObject.AddComponent<Text>();
                label.font=font;label.raycastTarget=false;
                label.fontSize=Mathf.RoundToInt(t.fontSize);
                label.color=t.color;
                label.alignment=t.alignment==TextAlignmentOptions.MidlineLeft?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;
                label.horizontalOverflow=HorizontalWrapMode.Overflow;
                if(t.alignment==TextAlignmentOptions.TopLeft)
                {
                    label.alignment=TextAnchor.UpperLeft;
                    label.horizontalOverflow=HorizontalWrapMode.Wrap;
                    label.lineSpacing=1.1f;
                }
                label.verticalOverflow=VerticalWrapMode.Overflow;
                label.text=value;
            }
        }
    }
}
#endif
