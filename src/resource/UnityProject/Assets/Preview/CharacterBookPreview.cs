#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Preview
{
    // Preview-only sample data. Each sample is layered over the actual nested prefabs, never saved to a bundle.
    [ExecuteAlways]
    public sealed partial class CharacterBookPreview : MonoBehaviour
    {
        public RectTransform book;
        readonly List<Object> temporary=new();
        readonly Dictionary<Transform,string> captions=new();
        static string Native=>HostReference.Assets;
        static string Town=>Path.Combine(Native,"Resources/icon/ui_icons/native/魔女小镇");
        void OnEnable(){if(!Application.isBatchMode)EditorApplication.delayCall+=Refresh;}
        void OnValidate()
        {
            if(!Application.isBatchMode && isActiveAndEnabled)
            {EditorApplication.delayCall-=Refresh;EditorApplication.delayCall+=Refresh;}
        }
        void Refresh()
        {
            if(!this || !isActiveAndEnabled || !book)return;
            DrawProfile(chapter);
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
        void DrawLabels(Transform right)
        {
            foreach(var b in right.GetComponentsInChildren<Button>(true))
                if(b.transform.Find("Label") && b.interactable)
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
