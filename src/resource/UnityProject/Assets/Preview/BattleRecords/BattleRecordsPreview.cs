#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Preview
{
    [ExecuteAlways]
    public sealed partial class BattleRecordsPreview:MonoBehaviour
    {
        // Preview data, temporary host images and listeners are never serialized in the masters.
        public enum Sample { PlayerDpt, RoleDpt, Solo, Adventure, Growth, Watch, Playback, RoundRecord, Forest, StatisticsOnly, Empty, TeammateEffect, TeammateRecord, SecondSeat }
        public GameObject master;
        public TextAsset examples;
        public Sample sample;
        [NonSerialized] public RectTransform window;
        [Serializable] sealed class Data { public Hero[] heroes;public Run[] runs; }
        [Serializable] sealed class Hero { public string who,role,job; }
        // The preview profile stands in for the signed-in player, independent of any opened recording.
        const string LocalPlayer="qinghe";
        [Serializable] sealed class Run
        {
            public string date,time,done;
            public int stage,minutes;
            public bool fav;
            public int[] member;
            // Party order is a layout choice. Only the player who recorded the run owns private state.
            public string[] players;
            public string viewer;
            public int Self
            {
                get
                {
                    int seat=viewer!=LocalPlayer||players==null?-1:Array.IndexOf(players,LocalPlayer);
                    return seat>=0&&seat<member.Length?member[seat]:-1;
                }
            }
            public string[] cards,relics;
            public Battle[] battles;
            public Entry[] log;
        }
        [Serializable] sealed class Entry { public string kind,at;public int floor,slot; }
        [Serializable] sealed class HandFrame
        {
            public int sec,round,energy;
            public string[] cards;
        }
        [Serializable] sealed class PersonalView
        {
            public string owner,ability;
            public HandFrame[] hand;
        }
        [Serializable] sealed class Battle
        {
            public string foe,bg;
            public bool watch;
            public Hit[] events;
            public PersonalView personal;
            public int Turns=>events.Last().round;
            public int End=>events.Last().sec+3;
            public Hit Peak=>events.OrderByDescending(x=>x.Amount).First();
        }
        [Serializable] sealed class Hit
        {
            public string card;
            public int hero,round,life,shield,sec;
            public int Amount=>life+shield;
        }
        enum Page { Dpt, Adventure, Replay }
        Data data;
        Run RunNow=>data.runs[run];
        Battle Film=>RunNow.battles[replay];
        Hero Character(int id)=>data.heroes[id];
        Page page;
        int run,hero,scope,replay,metric,filter;
        bool role,favorites;
        float journalPos=1;
        readonly Stack<Action> history=new();
        Transform modalFocus;
        RectTransform journal=>Find(window,"Journal");
        RectTransform archive=>Find(journal,"Adventure");
        RectTransform screen=>Find(window,"Replay");
        RectTransform dialog=>Find(window,"Dialog");
        readonly Dictionary<Transform,Text> labels=new();
        readonly Dictionary<string,Sprite> sprites=new();
        readonly List<Object> temporary=new();
        static string AssetBase=>HostReference.Assets;
        const string Gold="F8D990",Light="FFF2D9",Muted="BCBEDB";
        static readonly string[] Hues={"F4C374","86CAFF","E79BAC","86D6CC"};
        static Color Tint(string hex)=>ColorUtility.TryParseHtmlString("#"+hex,out var c)?c:Color.white;
        static string Num(int n)=>n.ToString("N0",System.Globalization.CultureInfo.InvariantCulture);
        static string Timecode(float v)=>$"{(int)v/60:00}:{(int)v%60:00}";
        static RectTransform Find(Transform p,string path)
        {
            if(p.Find(path) is RectTransform r)return r;
            throw new InvalidDataException(p.name+"/"+path);
        }
        static void Visible(Transform p,string path,bool on)=>Find(p,path).gameObject.SetActive(on);
        static void Move(RectTransform r,float x,float y)=>r.anchoredPosition=new Vector2(x,-y);
        static void Size(RectTransform r,float w,float h)=>r.sizeDelta=new Vector2(w,h);
        static void Width(RectTransform r,float w)=>r.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,w);
        static void Focus(Transform target)
        {
            if(Application.isPlaying&&EventSystem.current&&target&&target.gameObject.activeInHierarchy)
                EventSystem.current.SetSelectedGameObject(target.gameObject);
        }
        Text Write(Transform p,string key,string value,string color=null)
        {
            var t=labels[Find(p,key)];
            if(t.text!=value)t.text=value;
            if(color!=null)t.color=Tint(color);
            return t;
        }
        // Measure the displayed name before attaching the local player's mark. Portrait captions
        // center the name and mark together inside the slanted crop.
        void PlayerName(Transform parent,string path,int id,float left,float width,bool centered=false)
        {
            var label=Write(parent,path,Who(id));
            var rect=Find(parent,path);
            var badge=Find(parent,"Self");
            bool mine=id==RunNow.Self;
            badge.gameObject.SetActive(mine);
            float extra=mine?badge.rect.width+8:0;
            float room=Mathf.Max(1,width-extra);
            float textWidth=Mathf.Min(room,Mathf.Ceil(label.preferredWidth));
            float x=centered?left+Mathf.Round((room-textWidth)*.5f):left;
            Width(rect,centered?textWidth:room);
            rect.anchoredPosition=new Vector2(x,rect.anchoredPosition.y);
            if(!mine)return;
            // The preview font's CJK glyphs sit a little below the midpoint of its line box.
            float glyphCenter=-rect.anchoredPosition.y+rect.rect.height*.5f+label.fontSize*.14f;
            Move(badge,x+textWidth+8,Mathf.Round(glyphCenter-badge.rect.height*.5f));
        }
        void Click(Transform p,string path,Action action)
        {
            var button=Find(p,path).GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            button.interactable=action!=null;
            if(action!=null)button.onClick.AddListener(()=>action());
        }
        static Sprite Core(string id)=>AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Core/GUI/Common/"+id.Replace("/","/Sprites/")+".png");
        void Selected(Transform p,string path,bool yes)
        {
            var rect=Find(p,path);var rim=rect.Find("Rim");
            rect.GetComponent<Image>().sprite=Core(rim?(yes?"Inputs/SegmentSelected":"Buttons/ButtonFace"):
                (yes?"Surfaces/CandidateSelected":"Surfaces/Candidate"));
            if(rim)rim.GetComponent<Image>().sprite=Core(yes?"Buttons/PrimaryRim":"Buttons/ButtonRim");
            if(rect.Find("Focus"))Visible(rect,"Focus",yes);
        }
        T Own<T>(T item) where T:Object
        {
            item.hideFlags=HideFlags.HideAndDontSave;temporary.Add(item);return item;
        }
        Sprite Make(string key,Texture2D t)
        {
            t.wrapMode=TextureWrapMode.Clamp;
            var s=Own(Sprite.Create(t,new Rect(0,0,t.width,t.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect));
            return sprites[key]=s;
        }
        public Sprite Asset(string id)
        {
            if(sprites.TryGetValue(id,out var s))return s;
            string path=id.StartsWith("Sky/")?Path.Combine(Application.dataPath,"../../../../src/resource/Terrias/Resources/Media/Scenery",id.Substring(4)+".png"):
                Path.Combine(AssetBase,id.StartsWith("UI/")?"Resources/icon/"+id.Substring(3):"GameResources/"+id)+".png";
            if(!File.Exists(path))return sprites[id]=null;
            var t=Own(new Texture2D(2,2,TextureFormat.RGBA32,false));
            t.filterMode=id.StartsWith("Images/")||id.StartsWith("Sky/")?FilterMode.Bilinear:FilterMode.Point;
            if(!t.LoadImage(File.ReadAllBytes(path),true))throw new InvalidDataException(path);
            return Make(id,t);
        }
        // Generate the same alpha masks for the preview and the released sprite palette.
        Sprite MaskArt(string id)
        {
            if(sprites.TryGetValue(id,out var s))return s;
            return Make(id,Own(MaskTexture(id)));
        }
        public static Texture2D MaskTexture(string id)
        {
            const int n=128;
            var t=new Texture2D(n,n,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            for(int j=0;j<n;j++)for(int i=0;i<n;i++)
            {
                float x=i/(n-1f),y=j/(n-1f),radius=new Vector2(2*x-1,2*y-1).magnitude;
                float alpha=id switch{
                    "Circle"=>Mathf.Clamp01((1-radius)*90),
                    "Slice"=>x>y*.135f&&x<.865f+y*.135f?1:0,
                    "Glow"=>Mathf.Pow(Mathf.Max(0,1-radius),2),
                    "Flash"=>Mathf.Max(0,(1-Mathf.Abs(2*y-1))*2-Mathf.Abs(2*x-1)*2),
                    "Ribbon"=>Mathf.Clamp01((1-Mathf.Abs(x*2-1))*3),
                    "Panel"=>Mathf.Clamp01((1-y)*5),
                    "Bar"=>.6f+.4f*x,
                    _=>1-y
                };
                t.SetPixel(i,j,new Color(1,1,1,alpha));
            }
            t.Apply(false,true);return t;
        }
        static Image Show(Transform p,string name,Sprite s)
        {
            var im=Find(p,name).GetComponent<Image>();
            im.sprite=s;im.enabled=s;
            return im;
        }
        void Avatar(Transform p,int id)
        {
            Show(p,"Avatar",MaskArt("Circle"));Show(p,"Avatar/Mask",MaskArt("Circle"));
            Show(p,"Avatar/Mask/Face",Asset("Images/Avatar/"+Character(id).role));
        }
        void OnValidate()
        {
            EditorApplication.delayCall-=Reload;
            if(!Application.isBatchMode)EditorApplication.delayCall+=Reload;
        }
        void OnEnable()=>OnValidate();
        void OnDisable()
        {
            EditorApplication.delayCall-=Reload;
            Release();
        }
        [ContextMenu("重新预览")]
        void Reload()
        {
            if(!this||!isActiveAndEnabled)return;
            Release();
            if(master&&examples)Draw(sample);
        }
        void Release()
        {
            playing=false;
            if(window)DestroyImmediate(window.gameObject);
            window=null;labels.Clear();history.Clear();sprites.Clear();
            for(int i=temporary.Count-1;i>=0;i--)if(temporary[i])DestroyImmediate(temporary[i]);
            temporary.Clear();
        }
        void Prepare()
        {
            if(window)return;
            var font=Own(Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Segoe UI Symbol","SimHei","Arial"},36));
            window=(RectTransform)Instantiate(master,transform,false).transform;
            window.gameObject.hideFlags=HideFlags.DontSave;
            window.name="BattleRecords";
            LocalLabels(window,labels,font);
            BindPreview();
        }
        public void LocalLabels(Transform root,Dictionary<Transform,Text> output,Font font)
        {
            foreach(var src in root.GetComponentsInChildren<TMP_Text>(true))
            {
                src.enabled=false;
                var go=new GameObject("PreviewText",typeof(RectTransform)){layer=5,hideFlags=HideFlags.HideAndDontSave};
                var r=(RectTransform)go.transform;
                r.SetParent(src.transform,false);
                r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.anchoredPosition=r.sizeDelta=Vector2.zero;
                var text=go.AddComponent<Text>();
                text.raycastTarget=false;text.font=font;text.color=src.color;
                text.fontSize=Mathf.RoundToInt(src.fontSizeMax);
                text.fontStyle=src.fontStyle.HasFlag(FontStyles.Bold)?FontStyle.Bold:FontStyle.Normal;
                text.alignment=src.alignment==TextAlignmentOptions.MidlineLeft?TextAnchor.MiddleLeft:
                    src.alignment==TextAlignmentOptions.MidlineRight?TextAnchor.MiddleRight:TextAnchor.MiddleCenter;
                text.resizeTextForBestFit=true;text.resizeTextMinSize=Mathf.RoundToInt(src.fontSizeMin);
                text.resizeTextMaxSize=text.fontSize;text.supportRichText=false;text.text=src.text;
                output.Add(src.transform,text);
            }
        }
        void BindPreview()
        {
            var damage=labels[Find(screen,"Hit/Amount")];
            var border=damage.gameObject.AddComponent<Outline>();
            border.effectColor=Tint("8B1515");border.effectDistance=new Vector2(3,-3);
            Click(dialog,"Panel/Close",Dismiss);
            Click(journal,"Header/Back",Back);
            Click(journal,"Header/Close",()=>{history.Clear();Leave();});
            Click(journal,"Empty/Choose",ChooseRun);
            Click(journal,"Header/Tab0",()=>Tab(Page.Dpt));
            Click(journal,"Header/Tab1",()=>Tab(Page.Adventure));
            Click(journal,"Header/Tab2",()=>Tab(Page.Replay));
            ConfigurePlayer();
        }
        public void Draw(Sample view)
        {
            Prepare();
            data=JsonUtility.FromJson<Data>(examples.text);
            foreach(var recording in data.runs.Where(r=>r.Self<0))
                foreach(var battle in recording.battles)battle.watch=false;
            history.Clear();favorites=false;playing=false;
            SelectRun(view==Sample.Solo||view==Sample.StatisticsOnly?1:view==Sample.Empty?2:view==Sample.SecondSeat?3:0);
            if(view==Sample.RoleDpt)role=true;
            if(view==Sample.Growth)filter=4;
            page=view==Sample.Adventure||view==Sample.Growth?Page.Adventure:Page.Dpt;
            if(view==Sample.StatisticsOnly)page=Page.Replay;
            bool teammate=view==Sample.TeammateEffect||view==Sample.TeammateRecord;
            if(view==Sample.Playback||view==Sample.RoundRecord||view==Sample.Watch||view==Sample.Forest||teammate||view==Sample.SecondSeat)
            {
                bool early=view==Sample.Forest||view==Sample.SecondSeat;
                PlayBattle(early?0:3,early?5.2f:teammate?44:41);
                if(!Watching)return;
                review=view==Sample.RoundRecord||view==Sample.TeammateRecord;
                hidden=view==Sample.Watch||view==Sample.Forest;
                PaintFilm();
            }
            else Paint();
        }
    }
}
#endif
