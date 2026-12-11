#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    // Only the preview scene owns these temporary objects. Native assets stay outside the project.
    [ExecuteAlways]
    public sealed class ArchiveLayoutPreview : MonoBehaviour
    {
        public RectTransform page;
        readonly List<Object> temporary=new();
        readonly Dictionary<Transform,string> samples=new();
        static readonly string[] Names={"红心女仆","黑桃骑士","方片舞者","使魔猫猫","梅花侍从","混血龙裔"};
        static string Native => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../../../开发参考资料/资源解包/25641160/ExportedProject/Assets"));

        void OnEnable()
        {
            if (!Application.isBatchMode) EditorApplication.delayCall+=Draw;
        }
        void OnDisable()
        {
            EditorApplication.delayCall-=Draw;
            for(int i=temporary.Count-1;i>=0;i--) if(temporary[i])DestroyImmediate(temporary[i]);
            temporary.Clear();
            samples.Clear();
        }
        RectTransform Layer(Transform parent,Vector2? size=null)
        {
            var go=new GameObject("Editor guide",typeof(RectTransform)){hideFlags=HideFlags.HideAndDontSave};
            temporary.Add(go);
            go.layer=parent.gameObject.layer;
            var rect=(RectTransform)go.transform;
            rect.SetParent(parent,false);
            if(size==null)
            {
                rect.anchorMin=Vector2.zero;
                rect.anchorMax=Vector2.one;
            }
            rect.sizeDelta=size??Vector2.zero;
            rect.anchoredPosition=Vector2.zero;
            return rect;
        }
        void LocalPicture(Transform parent,string file,bool book=false)
        {
            if(!File.Exists(file))return;
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            temporary.Add(texture);
            if(!texture.LoadImage(File.ReadAllBytes(file),true))return;
            texture.filterMode=book?FilterMode.Bilinear:FilterMode.Point;
            var layer=Layer(parent,book?new Vector2(856,936):null);
            var image=layer.gameObject.AddComponent<RawImage>();
            image.texture=texture;
            image.raycastTarget=false;
            if(book)
            {
                layer.SetAsFirstSibling();
                // Center of the host's Left rect in its 1920 x 1080 book, in bottom-left pixels.
                image.uvRect=new Rect((630-428)/1920f,(582-468)/1080f,856/1920f,936/1080f);
            }
            else
            {
                var aspect=layer.gameObject.AddComponent<AspectRatioFitter>();
                aspect.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                aspect.aspectRatio=(float)texture.width/texture.height;
            }
        }
        public void Draw()
        {
            if(!this || !isActiveAndEnabled || !page || temporary.Count>0)return;
            LocalPicture(page.parent,Path.Combine(Native,"Resources/icon/ui_icons/native/魔女小镇/书籍底面.png"),true);
            for(int i=0;i<Names.Length;i++)
            {
                var tile=page.Find("Grid/Result"+i);
                if(!tile)continue;
                var dir=Path.Combine(Native,"GameResources/AnimationLib",Names[i],"Dict");
                if(!Directory.Exists(dir))continue;
                var images=Directory.GetFiles(dir,"*.png");
                if(images.Length==0)continue;
                samples[tile]=Names[i];
                LocalPicture(tile.Find("Portrait"),images[0]);
            }
            var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},24);
            if(!font)return;
            temporary.Add(font);
            foreach(var t in GetComponentsInChildren<TMP_Text>(true))
            {
                if(t.font)continue;
                var sample=t.text;
                if(t.name=="Hint")sample="搜索精灵";
                if(t.name=="Summary")sample="全部精灵    /    默认顺序";
                if(t.name=="Name")sample=samples.TryGetValue(t.transform.parent,out var name)?name:"精灵名称";
                if(t.name=="Detail")sample="等级  —";
                if(t.name=="Number")sample="1 / 2";
                if(t.name.EndsWith("Chevron"))sample="▼";
                if(string.IsNullOrEmpty(sample))continue;
                var label=Layer(t.transform).gameObject.AddComponent<Text>();
                label.font=font;
                label.raycastTarget=false;
                label.fontSize=Mathf.RoundToInt(t.fontSize);
                label.color=t.color;
                label.alignment=t.alignment==TextAlignmentOptions.MidlineLeft ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                label.horizontalOverflow=HorizontalWrapMode.Overflow;
                label.verticalOverflow=VerticalWrapMode.Overflow;
                label.text=sample;
            }
        }
    }
}
#endif
