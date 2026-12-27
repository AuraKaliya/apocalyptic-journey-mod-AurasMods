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
    // Only the temporary scene instance gets local fonts, generated icons and input callbacks.
    public abstract class CompanionPreview:MonoBehaviour
    {
        public GameObject master;
        public TextAsset examples;
        [NonSerialized] public RectTransform window;
        [NonSerialized] public ScrollRect scroll;
        protected readonly Dictionary<Transform,Text> captions=new();
        protected readonly Dictionary<string,Sprite> images=new();
        protected readonly List<Object> local=new();
        protected Sprite quiet,chosen,normal,primary,normalRim,primaryRim;
        protected const string AssetsRoot="Assets/Core/GUI/Common/";
        protected static string Repo=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
        protected static string Art=>Path.Combine(Repo,"src/resource/Terrias");
        protected static Color Hue(string code)=>ColorUtility.TryParseHtmlString("#"+code,out var c)?c:Color.white;
        protected static readonly Color Gold=Hue("FFE2A0"),Ivory=Hue("FFF5E2"),Muted=Hue("C0BFD6"),Green=Hue("8DEBD5"),Red=Hue("FFAA9C");
        protected static RectTransform At(Transform root,string path)
        {
            var result=root.Find(path) as RectTransform;
            if(!result)throw new InvalidDataException(root.name+"/"+path);
            return result;
        }
        protected static void Active(Transform p,string key,bool show)=>At(p,key).gameObject.SetActive(show);
        protected static void Y(RectTransform r,float y)=>r.anchoredPosition=new Vector2(r.anchoredPosition.x,-y);
        protected static void Height(RectTransform r,float height)=>r.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,height);
        protected Text Write(Transform parent,string path,object value,Color? color=null)
        {
            var text=captions[At(parent,path)];
            text.text=value?.ToString()??"";
            if(color.HasValue)text.color=color.Value;
            return text;
        }
        protected void Click(Transform p,string key,Action action,bool enabled=true)
        {
            var b=At(p,key).GetComponent<Button>();
            b.onClick.RemoveAllListeners(); b.interactable=enabled;
            if(enabled)b.onClick.AddListener(()=>action());
        }
        protected void Select(Transform p,string id,bool on)
        {
            var im=At(p,id).GetComponent<Image>();
            im.sprite=on?chosen:quiet;
        }
        protected void Command(Transform p,string id,bool on)
        {
            At(p,id).GetComponent<Image>().sprite=on?primary:normal;
            At(p,id+"/Rim").GetComponent<Image>().sprite=on?primaryRim:normalRim;
        }
        protected static Sprite Core(string path)=>AssetDatabase.LoadAssetAtPath<Sprite>(AssetsRoot+path+".png");
        protected T Own<T>(T asset) where T:Object
        {
            asset.hideFlags=HideFlags.HideAndDontSave;
            local.Add(asset);return asset;
        }
        protected Sprite ImageFile(string file,Rect? region=null,int border=0)
        {
            if(images.TryGetValue(file,out var sprite))return sprite;
            if(!File.Exists(file)){images[file]=null;return null;}
            var texture=Own(new Texture2D(2,2,TextureFormat.RGBA32,false));
            texture.filterMode=FilterMode.Point;texture.wrapMode=TextureWrapMode.Clamp;
            if(!texture.LoadImage(File.ReadAllBytes(file),true))throw new InvalidDataException(file);
            sprite=Own(Sprite.Create(texture,region??new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,
                SpriteMeshType.FullRect,Vector4.one*border));
            sprite.name=Path.GetFileNameWithoutExtension(file);
            return images[file]=sprite;
        }
        protected static Image Show(Transform parent,string id,Sprite sprite)
        {
            var image=At(parent,id).GetComponent<Image>();image.sprite=sprite;image.enabled=sprite;
            return image;
        }
        protected abstract void Rebuild();
        protected virtual void OnEnable()=>OnValidate();
        protected void OnValidate()
        {
            EditorApplication.delayCall-=Refresh;
            if(!Application.isBatchMode)EditorApplication.delayCall+=Refresh;
        }
        [ContextMenu("重新预览")]
        protected void Refresh()
        {
            if(!this||!isActiveAndEnabled)return;
            Release();
            if(master&&examples)Rebuild();
        }
        protected virtual void OnDisable()
        {
            EditorApplication.delayCall-=Refresh;
            Release();
        }
        protected virtual void Release()
        {
            if(window)DestroyImmediate(window.gameObject);
            for(int i=local.Count-1;i>=0;i--)if(local[i])DestroyImmediate(local[i]);
            local.Clear();images.Clear();captions.Clear();scroll=null;window=null;
        }
        public Dictionary<Transform,Text> LocalLabels(Transform root)
        {
            var result=new Dictionary<Transform,Text>();
            var font=Own(Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},36));
            // The host supplies TMP assets only in-game. Render the same authored slots using a local font.
            foreach(var src in root.GetComponentsInChildren<TMP_Text>(true))
            {
                src.enabled=false;
                var child=new GameObject("LocalFont",typeof(RectTransform)){layer=5,hideFlags=HideFlags.HideAndDontSave};
                var rect=(RectTransform)child.transform;
                rect.SetParent(src.transform,false);
                rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.anchoredPosition=rect.sizeDelta=Vector2.zero;
                var text=child.AddComponent<Text>();text.raycastTarget=false;text.font=font;text.color=src.color;
                text.fontSize=Mathf.RoundToInt(src.fontSizeMax);
                text.fontStyle=src.fontStyle.HasFlag(FontStyles.Bold)?FontStyle.Bold:FontStyle.Normal;
                text.alignment=src.alignment==TextAlignmentOptions.MidlineLeft?TextAnchor.MiddleLeft:
                    src.alignment==TextAlignmentOptions.MidlineRight?TextAnchor.MiddleRight:TextAnchor.MiddleCenter;
                text.alignByGeometry=src.transform.parent.name is "Tag" or "Badge" or "Page"||
                    src.name=="Name"&&src.transform.parent.name=="Stage";
                text.horizontalOverflow=HorizontalWrapMode.Wrap;
                text.verticalOverflow=VerticalWrapMode.Truncate;
                text.resizeTextForBestFit=true;text.resizeTextMinSize=Mathf.RoundToInt(src.fontSizeMin);
                text.resizeTextMaxSize=text.fontSize;
                text.supportRichText=false;text.text=src.text;
                result.Add(src.transform,text);
            }
            return result;
        }
        protected void PrepareMaster()
        {
            quiet=Core("Surfaces/Sprites/Candidate");chosen=Core("Surfaces/Sprites/CandidateSelected");
            normal=Core("Buttons/Sprites/ButtonFace");primary=Core("Inputs/Sprites/SegmentSelected");
            normalRim=Core("Buttons/Sprites/ButtonRim");primaryRim=Core("Buttons/Sprites/PrimaryRim");
            window=(RectTransform)Instantiate(master,transform,false).transform;
            window.gameObject.name=master.name;
            window.gameObject.hideFlags=HideFlags.DontSave;
            foreach(var pair in LocalLabels(window))captions.Add(pair.Key,pair.Value);
        }
        protected InputField BindInput(string path,string hint,Action<string> changed,int limit=32)
        {
            var root=At(window,path);
            // Use the scene's local font on a transient instance only, like the other preview labels.
            var original=root.GetComponent<TMP_InputField>();
            if(original)DestroyImmediate(original);
            var input=root.gameObject.AddComponent<InputField>();
            input.targetGraphic=root.GetComponent<Image>();input.targetGraphic.raycastTarget=true;
            var text=Write(root,"Viewport/Value","");
            var emptyText=Write(root,"Viewport/Hint",hint,Muted);
            foreach(var t in new[]{text,emptyText})
            {
                t.resizeTextForBestFit=false;t.fontSize=21;t.horizontalOverflow=HorizontalWrapMode.Overflow;
                t.alignment=TextAnchor.MiddleLeft;
            }
            input.textComponent=text;input.placeholder=emptyText;input.characterLimit=limit;
            input.customCaretColor=true;input.caretColor=Gold;
            if(changed!=null)
            {
                Active(root,"Icon",true);
                Show(root,"Icon",Core("Icons/Sprites/SearchLens")).color=Color.white;
                Write(root,"Clear/Label","×",Gold);
                var clear=At(root,"Clear");
                var hit=clear.GetComponent<Image>();hit.raycastTarget=true;
                if(!clear.TryGetComponent<Button>(out _))clear.gameObject.AddComponent<Button>().targetGraphic=hit;
                Click(root,"Clear",()=>{input.text="";input.ActivateInputField();});
                input.onValueChanged.AddListener(value=>changed(value));
            }
            return input;
        }
        protected Sprite PaintIcon(string key,int size,Func<Vector2,Color> pixel)
        {
            if(images.TryGetValue(key,out var cached))return cached;
            var texture=Own(new Texture2D(size,size,TextureFormat.RGBA32,false));
            var colors=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                colors[(size-y-1)*size+x]=pixel(new Vector2(x+.5f,y+.5f)/size);
            texture.SetPixels32(colors);texture.Apply(false,true);
            texture.wrapMode=TextureWrapMode.Clamp;
            return images[key]=Own(Sprite.Create(texture,new Rect(0,0,size,size),Vector2.one*.5f,100,0,SpriteMeshType.FullRect));
        }
        protected Sprite SymbolPath(string key,string outline,Color color)
        {
            if(images.TryGetValue(key,out var cached))return cached;
            var paths=outline.Split(';').Select(s=>s.Split(' ').Select(int.Parse).ToArray()).ToArray();
            return PaintIcon(key,96,p=>{
                float distance=24;
                foreach(int[] points in paths)for(int i=2;i<points.Length;i+=2)
                {
                    var a=new Vector2(points[i-2],points[i-1]);
                    var line=new Vector2(points[i],points[i+1])-a;
                    var delta=p*24-a;
                    distance=Mathf.Min(distance,(delta-line*Mathf.Clamp01(Vector2.Dot(delta,line)/line.sqrMagnitude)).magnitude);
                }
                Color c=color;c.a=Mathf.Clamp01((1.2f-distance)*2);return c;
            });
        }
        public Sprite Seal(bool ring=false)
        {
            Color dark=Hue("151430"),light=Hue("3E3655"),gold=Hue("FADB89"),edge=Hue("B9996A");
            return PaintIcon(ring?"GoldRing":"Medallion",192,p=>{
                float d=(p-Vector2.one*.5f).magnitude*2;
                if(d>1)return Color.clear;
                if(ring)return d>.942f?gold:Color.clear;
                if(d>.963f||d>.823f&&d<.845f)return edge;
                return Color.Lerp(light,dark,d);
            });
        }
    }
}
#endif
