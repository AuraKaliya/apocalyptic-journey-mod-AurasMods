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
    // Only the scene owns demonstration data, input callbacks and local textures.
    [ExecuteAlways]
    public sealed partial class SpiritBagPreview:MonoBehaviour
    {
        public enum View { Attributes, Sources, Attack, AttackSources, Abilities, PassiveDetail, Intent, EmptySlot,
            Passive, CatAbilities, Equipment, GearTotals, Compare, Changes, Empty, CatEquipment }
        public GameObject master;
        public TextAsset examples;
        public View sample;
        [NonSerialized] public RectTransform window;
        [NonSerialized] public ScrollRect scroll;
        [Serializable] sealed class Spirit
        {
            public string name,nativeEnemyId;
            public int level,xp,aptitude,passive,frames,ms,left,width,height,size;
            public int[] attributes,skills,learned,learnedPassives,equipment;
        }
        [Serializable] sealed class Typing { public string nativeEnemyId,variantId,element; }
        [Serializable] sealed class ElementTable { public Typing[] profiles; }
        Dictionary<string,int> speciesElements;
        int ElementOf(Spirit spirit)=>speciesElements[spirit.nativeEnemyId];
        [Serializable] sealed class Skill
        {
            public string name,note,icon,kind;
            public int cost,delay;
        }
        [Serializable] sealed class Gear
        {
            public int id,set,slot,grade,level;
            public string name,art;
            public int[] rolls;
        }
        [Serializable] sealed class SetInfo { public string name; public string[] effects; public int[] bonuses; }
        [Serializable] sealed class Example
        {
            public Spirit[] spirits;
            public Skill[] intents,passives;
            public Gear[] gear;
            public SetInfo[] sets;
        }
        Example data;
        Spirit Current=>data.spirits[member];
        int member,next,tab,stat,slot,sheet,edit,pick,expanded;
        string mode;
        bool empty;
        float restore;
        bool keepPosition;
        Transform returnTo;
        readonly Dictionary<Transform,Text> captions=new();
        readonly Dictionary<string,Sprite> images=new();
        readonly List<Object> local=new();
        readonly List<Image> elementIcons=new();
        Canvas previewCanvas;
        float elementScale;
        Sprite quiet,chosen,normal,primary,normalRim,primaryRim;
        Rect portraitArea;
        const string AssetsRoot="Assets/Core/GUI/Common/";
        static string Repo=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
        static string Art=>Path.Combine(Repo,"src/resource/Terrias");
        static string Game=>Path.Combine(Repo,"开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/GameResources");
        static readonly string[] Names={"生命","攻击","护甲","意图能量","速度"};
        static readonly string[] Keys={"魔力","精神","幸运","感知","生命","速度","意图能量上限","超凡","护甲"};
        static readonly string[] Elements={"水","雷","岩","草","火","冰","风"};
        static readonly string[] ElementArt={"Hydro","Electro","Geo","Dendro","Pyro","Cryo","Anemo"};
        static readonly string[] Parts={"花","羽","沙","杯","冠"};
        static readonly string[] Tiles={"Attributes","Abilities","Equipment"};
        static Color Hue(string code)=>ColorUtility.TryParseHtmlString("#"+code,out var c)?c:Color.white;
        static readonly Color Gold=Hue("FFE2A0"),Ivory=Hue("FFF5E2"),Muted=Hue("C0BFD6"),Green=Hue("8DEBD5"),Red=Hue("FFAA9C");
        static readonly Color[] Tones={Hue("FF959C"),Hue("FFCA83"),Hue("ABC9FF"),Hue("D5A0FC"),Hue("8CE9D8")};
        static readonly Color[] Hues={Hue("7CEBFF"),Hue("DBA4FF"),Hue("FECE71"),Hue("B7F594"),Hue("FF9981"),Hue("C0F3FF"),Hue("78EFCB")};
        static RectTransform At(Transform root,string path)
        {
            var result=root.Find(path) as RectTransform;
            if(!result)throw new InvalidDataException(root.name+"/"+path);
            return result;
        }
        static void Active(Transform p,string key,bool show)=>At(p,key).gameObject.SetActive(show);
        static void Y(RectTransform r,float y)=>r.anchoredPosition=new Vector2(r.anchoredPosition.x,-y);
        static void Height(RectTransform r,float height)=>r.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,height);
        Text Write(Transform parent,string path,object value,Color? color=null)
        {
            var text=captions[At(parent,path)];
            text.text=value?.ToString()??"";
            if(color.HasValue)text.color=color.Value;
            return text;
        }
        void Click(Transform p,string key,Action action,bool enabled=true)
        {
            var b=At(p,key).GetComponent<Button>();
            b.onClick.RemoveAllListeners(); b.interactable=enabled;
            if(enabled)b.onClick.AddListener(()=>action());
        }
        void Select(Transform p,string id,bool on)
        {
            var im=At(p,id).GetComponent<Image>();
            im.sprite=on?chosen:quiet;
        }
        void Command(Transform p,string id,bool on)
        {
            At(p,id).GetComponent<Image>().sprite=on?primary:normal;
            At(p,id+"/Rim").GetComponent<Image>().sprite=on?primaryRim:normalRim;
        }
        static Sprite Core(string path)=>AssetDatabase.LoadAssetAtPath<Sprite>(AssetsRoot+path+".png");
        T Own<T>(T asset) where T:Object
        {
            asset.hideFlags=HideFlags.HideAndDontSave;
            local.Add(asset);return asset;
        }
        Sprite ImageFile(string file,Rect? region=null,int border=0)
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
        static Image Show(Transform parent,string id,Sprite sprite)
        {
            var image=At(parent,id).GetComponent<Image>();image.sprite=sprite;image.enabled=sprite;
            return image;
        }
        Sprite Relic(Gear piece)=>piece==null?null:ImageFile(Path.Combine(Art,"Resources/Companions/Art/"+piece.art+".png"));
        // All seven elements have art. Only five are registered as attachable buffs.
        Sprite Element(int index)=>ImageFile(Path.Combine(Art,"ModResource/Images/Buff/GenshinImpact",ElementArt[index]+".png"),border:2);
        Image ShowElement(Transform parent,string id,Sprite sprite)
        {
            var icon=Show(parent,id,sprite);
            icon.type=Image.Type.Sliced;
            elementIcons.Add(icon);
            return icon;
        }
        void FitElementFrames()
        {
            if(elementIcons.Count==0)return;
            float scale=previewCanvas.scaleFactor;
            if(Mathf.Approximately(scale,elementScale))return;
            elementScale=scale;
            // Keep both one-texel outlines at a whole number of display pixels when the Game view resizes.
            float density=scale/Mathf.Max(1,Mathf.Round(scale));
            foreach(var icon in elementIcons)if(icon)icon.pixelsPerUnitMultiplier=density;
        }
        Sprite Idle(Spirit spirit,int frame)
        {
            string prefix=spirit.name+(spirit.name=="使魔猫猫"?"（帽子）":"");
            // One bottom-aligned alpha envelope across the full idle loop, including the hat and tail.
            return ImageFile(Path.Combine(Game,"AnimationLib",spirit.name,"Idle",prefix+frame+".png"),
                new Rect(spirit.left,0,spirit.width,spirit.height));
        }
        static Rect BoundsOf(RectTransform area)=>new Rect(area.anchoredPosition-new Vector2(0,area.rect.height),area.rect.size);
        void Portrait(Transform stage,Spirit spirit)
        {
            var area=tab==2?BoundsOf(At(stage,"Equipment/PortraitBounds")):portraitArea;
            var r=Show(stage,"Portrait",Idle(spirit,1)).rectTransform;
            lastFrame=1;
            float scale=Mathf.Min(Mathf.Min(spirit.size,area.height)/spirit.height,area.width/spirit.width);
            r.sizeDelta=new Vector2(spirit.width,spirit.height)*scale;
            r.anchoredPosition=new Vector2(area.center.x-r.sizeDelta.x*.5f,area.yMin+r.sizeDelta.y);
        }
        void OnEnable()
        {
            previewCanvas=GetComponent<Canvas>();
            Canvas.preWillRenderCanvases+=FitElementFrames;
            OnValidate();
        }
        void OnValidate()
        {
            EditorApplication.delayCall-=Refresh;
            if(!Application.isBatchMode)EditorApplication.delayCall+=Refresh;
        }
        [ContextMenu("重新预览")]
        void Refresh()
        {
            if(!this||!isActiveAndEnabled)return;
            Release();
            if(master&&examples)Draw(sample);
        }
        void OnDisable()
        {
            Canvas.preWillRenderCanvases-=FitElementFrames;
            EditorApplication.delayCall-=Refresh;
            Release();
        }
        void Release()
        {
            elementIcons.Clear();
            if(window)DestroyImmediate(window.gameObject);
            for(int i=local.Count-1;i>=0;i--)if(local[i])DestroyImmediate(local[i]);
            local.Clear();images.Clear();captions.Clear();scroll=null;window=null;lastFrame=-1;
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
        public Sprite[] LocalPose(string subject)
        {
            var actor=data.spirits.FirstOrDefault(s=>s.nativeEnemyId==subject);
            if(actor==null)return Array.Empty<Sprite>();
            string key="Raw/"+subject;
            if(!images.TryGetValue(key,out var sprite))
            {
                var texture=Idle(actor,1).texture;
                images[key]=sprite=Own(Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),
                    Vector2.one*.5f,100,0,SpriteMeshType.FullRect));
                sprite.name=Idle(actor,1).name;
            }
            return new[]{sprite};
        }
        public Sprite LocalIcon(string key)
        {
            const string prefix="Terrias/Artifact.";
            return key.StartsWith(prefix,StringComparison.Ordinal)?
                ImageFile(Path.Combine(Art,"Resources/Companions/Art/"+key.Substring(prefix.Length)+".png")):
                ImageFile(Path.Combine(Game,key+".png"));
        }
        void Prepare()
        {
            if(window)return;
            // The preview represents the base forms. Their elements come from the same species table as birth.
            var source=File.ReadAllText(Path.Combine(Art,"Resources/Companions/spirit-elements.json"));
            speciesElements=JsonUtility.FromJson<ElementTable>(source).profiles.Where(p=>p.variantId=="*")
                .ToDictionary(p=>p.nativeEnemyId,p=>Array.FindIndex(ElementArt,n=>n.Equals(p.element,StringComparison.OrdinalIgnoreCase)));
            quiet=Core("Surfaces/Sprites/Candidate");chosen=Core("Surfaces/Sprites/CandidateSelected");
            normal=Core("Buttons/Sprites/ButtonFace");primary=Core("Inputs/Sprites/SegmentSelected");
            normalRim=Core("Buttons/Sprites/ButtonRim");primaryRim=Core("Buttons/Sprites/PrimaryRim");
            window=(RectTransform)Instantiate(master,transform,false).transform;
            window.gameObject.name="SpiritBag";
            window.gameObject.hideFlags=HideFlags.DontSave;
            foreach(var pair in LocalLabels(window))captions.Add(pair.Key,pair.Value);
            portraitArea=BoundsOf(At(window,"Stage/Portrait"));
            for(int i=0;i<3;i++)Show(window,"Pages/Tab"+i+"/Icon",Glyph(5+i));
            // Bind all foreground sockets before activating any page. Page changes never reparent the background.
            var ring=At(window,"Stage/Equipment");
            foreach(var image in window.GetComponentsInChildren<Image>(true).Where(im=>im.name=="Seal"))
            {
                image.sprite=Seal();image.color=Color.white;
            }
            for(int i=0;i<Parts.Length;i++)
            {
                var socket=Show(ring,"Slot"+i,Seal());
                socket.color=Color.white;
                Show(socket.transform,"Selected",Seal(true));
            }
            Show(window,"Title/Icon",ImageFile(Path.Combine(Art,"GUI/Map/spirit.png")));
            var chart=At(window,"Pages/Attributes/Scroll/Viewport/Content/Origins/Chart");
            var node=new GameObject("Radar",typeof(RectTransform)){layer=5,hideFlags=HideFlags.HideAndDontSave};
            var axes=(RectTransform)node.transform;axes.SetParent(chart,false);
            axes.anchorMin=Vector2.zero;axes.anchorMax=Vector2.one;axes.anchoredPosition=axes.sizeDelta=Vector2.zero;
            radar=node.AddComponent<Aura.Core.Presentation.PanelRadar>();radar.raycastTarget=false;
        }
        Aura.Core.Presentation.PanelRadar radar;
        public void Draw(View view)
        {
            Prepare();
            data=JsonUtility.FromJson<Example>(examples.text);
            foreach(var s in data.spirits)
            {
                if(!speciesElements.TryGetValue(s.nativeEnemyId,out int element)||element<0||!s.learnedPassives.Contains(s.passive))
                    throw new InvalidDataException("Missing species element or learned passive for "+s.name);
                s.skills=s.skills.Concat(Enumerable.Repeat(-1,3)).Take(3).ToArray();
            }
            empty=view==View.Empty;
            member=slot=tab=sheet=0;next=1;ResetPreview();
            switch(view)
            {
                case View.Attack:case View.AttackSources:stat=1;break;
                case View.Abilities:case View.PassiveDetail:tab=1;break;
                case View.Intent:tab=1;mode="Intent";edit=0;pick=6;break;
                case View.EmptySlot:member=1;tab=1;mode="Intent";edit=2;pick=8;break;
                case View.Passive:member=2;tab=1;mode="Passive";pick=2;break;
                case View.CatAbilities:member=1;tab=1;break;
                case View.Equipment:case View.GearTotals:tab=2;break;
                case View.CatEquipment:member=1;tab=2;break;
                case View.Compare:case View.Changes:tab=2;mode="Gear";pick=10;break;
            }
            window.gameObject.SetActive(true);
            Paint();
            if(view is View.AttackSources or View.Sources or View.PassiveDetail or View.Changes or View.GearTotals or View.EmptySlot)Jump(true);
        }
        void ResetPreview()
        {
            mode=null;stat=pick=expanded=-1;edit=0;restore=1;returnTo=null;keepPosition=false;
        }
        void Switch(int newMember,int newTab)
        {
            ResetPreview();member=newMember;tab=newTab;sheet=0;Paint();
        }
        void Paint(float position=1)
        {
            elementIcons.Clear();elementScale=0;
            if(scroll)scroll.onValueChanged.RemoveAllListeners();
            var team=At(window,"Team");
            Write(team,"Heading/Note",empty?"0 / 6":data.spirits.Length+" / 6");
            for(int i=0;i<6;i++)
            {
                int id=i;string key="Slot"+i;
                var tile=At(team,key);
                bool filled=!empty&&id<data.spirits.Length;
                Select(team,key,filled&&member==i);
                Active(tile,"Selected",filled&&i==member);Active(tile,"Badge",filled&&i==next);
                Click(team,key,()=>Switch(id,tab),filled);
                Write(tile,"Name",filled?data.spirits[i].name:"空位",!filled?Muted:i==member?Gold:Ivory);
                Write(tile,"Level",filled?"Lv. "+data.spirits[i].level:"");
                if(filled)
                {
                    Show(tile,"Portrait",Idle(data.spirits[i],1));
                    ShowElement(tile,"Element",Element(ElementOf(data.spirits[i])));
                }
                else {Show(tile,"Portrait",null);Show(tile,"Element",null);}
            }
            Active(window,"Stage",!empty);Active(window,"Pages",!empty);Active(window,"Empty",empty);
            Active(window,"Separator",!empty);Active(window,"Title/Next",!empty);
            Click(window,"Title/Close",Close);
            Write(window,"Footer/Keys",empty?"Esc　关闭":"←  →　切换精灵　　 Q  E　切换分页　　 Esc　"+(mode==null&&stat<0&&expanded<0?"关闭":"返回"));
            Write(window,"Footer/Hint",empty?"本局携带 0 / 6":mode!=null?"确认后保存到当前精灵，下次出战生效":
                tab==0?"点选上方出战属性，查看数值来源":tab==1?"点选意图或被动查看详情，只能装配已学能力":"选择部位后，点选装备格查看穿戴效果");
            if(empty){scroll=null;return;}
            Write(window,"Title/Next/Name",next<0?"未指定":data.spirits[next].name);
            Click(window,"Title/Next",()=>Switch(next,tab),next>=0);
            var s=Current;var stage=At(window,"Stage");
            Portrait(stage,s);
            var title=Write(stage,"Name",s.name);
            int element=ElementOf(s);
            var emblem=ShowElement(stage,"Element",Element(element));
            emblem.rectTransform.anchoredPosition=new Vector2(266-title.preferredWidth/2-51,-451);
            Write(stage,"Info","Lv. "+s.level+"　 │ 　资质 "+s.aptitude+"　 │　 "+Elements[element]+"元素");
            int n=s.level-1;Write(stage,"Points",s.xp+" / "+(20+2*n+n*n/24));
            At(stage,"Progress").sizeDelta=new Vector2(468f*s.xp/(20+2*n+n*n/24),8);
            Write(stage,"Deploy/Label",next==member?"取消出战":"设为出战");Command(stage,"Deploy",next!=member);
            Click(stage,"Deploy",()=>{next=next==member?-1:member;Paint(Position);});
            Active(stage,"Equipment",tab==2);
            var pages=At(window,"Pages");
            for(int i=0;i<3;i++)
            {
                int index=i;
                Click(pages,"Tab"+i,()=>Switch(member,index));Command(pages,"Tab"+i,i==tab);
            }
            var pageName=tab==1&&mode!=null?"Comparison":Tiles[tab];
            foreach(string name in Tiles.Append("Comparison"))Active(pages,name,pageName==name);
            var pane=At(pages,pageName);
            scroll=At(pane,"Scroll").GetComponent<ScrollRect>();
            scroll.StopMovement();
            var head=At(pane,"Header");var actions=At(pane,"Actions");
            var body=scroll.content;
            bool comparing=mode!=null;
            Active(actions,"Back",comparing||stat>=0);Active(actions,"Apply",comparing);
            Active(actions,"Count",!comparing&&stat<0);
            Write(actions,"Back/Label",stat>=0?"返回本源图":"取消");
            Click(actions,"Back",Back);Click(actions,"Jump",()=>Jump(Position>SectionPosition()+.01f));
            if(tab==0)Attributes(head,body,actions);
            else if(tab==1&&mode==null)Abilities(head,body,actions);
            else if(tab==1)Compare(head,body,actions);
            else Equipment(head,body,actions);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition=position;
            UpdateJump(actions);
            scroll.onValueChanged.AddListener(_=>UpdateJump(actions));
            Canvas.ForceUpdateCanvases();
        }
        float Position=>scroll?Mathf.Clamp01(scroll.verticalNormalizedPosition):1;
        float SectionPosition()
        {
            float space=scroll.content.rect.height-scroll.viewport.rect.height;
            if(space<=2)return 0;
            string key=tab==0?"Sources":tab==1?(mode==null?"PassiveHeading":"Compare"):"Report";
            return Mathf.Clamp01(1+(At(scroll.content,key).anchoredPosition.y+6)/space);
        }
        void Jump(bool down,bool end=false)
        {
            if(!scroll)return;
            scroll.StopMovement();scroll.verticalNormalizedPosition=down?(end?0:SectionPosition()):1;
            UpdateJump(At(scroll.transform.parent,"Actions"));Canvas.ForceUpdateCanvases();
        }
        void UpdateJump(Transform actions)
        {
            bool overflow=scroll.content.rect.height>scroll.viewport.rect.height+2;
            var bar=scroll.verticalScrollbar;
            bar.gameObject.SetActive(overflow);
            if(overflow)
            {
                bar.size=Mathf.Clamp01(scroll.viewport.rect.height/scroll.content.rect.height);
                bar.SetValueWithoutNotify(Position);
            }
            Active(actions,"Jump",overflow);Active(actions,"Note",!overflow&&mode!=null);
            string bottom=tab==0?"查看装备来源":tab==1?(mode==null?"查看被动效果":"查看效果对比"):
                mode==null?"查看套装与加成":"查看穿戴变化";
            Write(actions,"Jump/Text",Position<=SectionPosition()+.01f?"↑  返回顶部":"↓  "+bottom);
        }
        void Preview(string kind,int index,Transform origin,int candidate=-1)
        {
            expanded=-1;restore=Position;returnTo=origin;keepPosition=true;mode=kind;edit=index;pick=candidate;
            Paint();
        }
        void Back()
        {
            if(mode==null&&stat<0&&expanded<0){Close();return;}
            var target=returnTo;
            float y=expanded>=0?Position:keepPosition?restore:1;
            ResetPreview();Paint(y);
            if(target&&target.gameObject.activeInHierarchy&&EventSystem.current)
                EventSystem.current.SetSelectedGameObject(target.gameObject);
        }
        void Close(){ResetPreview();window.gameObject.SetActive(false);}
        int lastFrame=-1;
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            if(!window.gameObject.activeSelf)
            {
                if(Input.GetKeyDown(KeyCode.Escape)){window.gameObject.SetActive(true);Paint();}
                return;
            }
            if(Input.GetKeyDown(KeyCode.Escape)){Back();return;}
            if(empty)return;
            if(Input.GetKeyDown(KeyCode.Q))Switch(member,(tab+2)%3);
            if(Input.GetKeyDown(KeyCode.E))Switch(member,(tab+1)%3);
            int count=data.spirits.Length;
            if(Input.GetKeyDown(KeyCode.LeftArrow))Switch((member+count-1)%count,tab);
            if(Input.GetKeyDown(KeyCode.RightArrow))Switch((member+1)%count,tab);
            if(Input.GetKeyDown(KeyCode.Home))Jump(false);
            if(Input.GetKeyDown(KeyCode.End))Jump(true,true);
            if(Input.GetKeyDown(KeyCode.PageDown)||Input.GetKeyDown(KeyCode.PageUp))
            {
                float page=scroll.viewport.rect.height/Mathf.Max(1,scroll.content.rect.height-scroll.viewport.rect.height);
                scroll.verticalNormalizedPosition=Mathf.Clamp01(Position+(Input.GetKeyDown(KeyCode.PageUp)?page:-page));
            }
            int frame=1+(int)(Time.unscaledTime*1000/Current.ms)%Current.frames;
            if(frame!=lastFrame){Show(window,"Stage/Portrait",Idle(Current,frame));lastFrame=frame;}
        }
    }
}
#endif
