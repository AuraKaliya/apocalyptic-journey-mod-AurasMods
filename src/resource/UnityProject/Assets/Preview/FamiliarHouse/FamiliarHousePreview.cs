#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    [ExecuteAlways]
    public sealed partial class FamiliarHousePreview:CompanionPreview
    {
        public enum View
        {
            Home, Roster, Portrait, Growth, Blessings, ConfirmChoice, TwoOptions, Guide, History,
            Rebirth, ConfirmRebirth, AfterRebirth, Rename, Filter, Empty
        }
        public View sample;
        [Serializable] sealed class Round { public int aptitude; public string[] blessings; }
        [Serializable] sealed class Member
        {
            public string id,species,story,trait,description,icon,portrait,tint;
            public int level,experience,aptitude,afterRebirth;
            public string[] owned,choices;
            public Round[] past;
            [NonSerialized] public string nickname;
            public bool Pending=>choices.Length>0;
            public bool Ready=>level==10&&!Pending&&owned.Length==4;
            public int Required=>20+15*(level-1);
        }
        [Serializable] sealed class Example { public Member[] members;public Label[] labels; }
        [Serializable] sealed class Label { public string id,description,icon; }
        [Serializable] sealed class Species { public string fullSpeciesId;public string[] tags; }
        [Serializable] sealed class Trait
        {
            public string id,name,description,iconPath,category;
            public int tier,requiredLevel;
            public string[] allowedSpecies,requiredTags;
            public bool Growth=>category=="growth";
            public string Kind=>category switch{
                "growth"=>"成长","final-species"=>"种族最终","final-tag"=>"标签最终",_=>"通用最终"};
            public bool Matches(string id,string[] tags)=>
                (allowedSpecies==null||allowedSpecies.Length==0||allowedSpecies.Contains(id))&&
                (requiredTags==null||requiredTags.Length==0||requiredTags.Any(tags.Contains));
        }
        [Serializable] sealed class Table { public Species[] speciesProfiles;public Trait[] blessings; }
        Table table;
        Member[] all,visible;
        Dictionary<string,Trait> byId;
        Member selected;
        InputField search,rename,lookup;
        RectTransform detail,overlay;
        CanvasGroup[] underlay;
        GameObject priorFocus;
        int submitFrame=-1;
        bool composing;
        string dialog;
        int chapter,stage,option,filter,sort;
        bool cards;
        static readonly string[] Tabs={"Overview","Growth","Blessings","Rebirth"};
        static readonly string[] Filters={"全部使魔","有待选祝福","可重生","已重生过"};
        static readonly string[] Order={"默认顺序","等级从高到低","资质从高到低","名字顺序"};
        static readonly string[] Tips={
            "点选使魔查看资料，出战使魔在战备中选择","点选成长节点查看解锁条件与效果",
            "本轮选定后无法更换，已出发的冒险不受影响","重生会清除本轮经验与祝福，往轮记录可随时查阅"};
        static string TypeOf(int j)=>j==3?"最终祝福":"成长祝福";
        static string Level(int i)=>"Lv. "+i;
        static string Turn(int i)=>"第 "+i+" 轮";
        static string RoundName(Member m)=>Turn(m.past.Length+1);
        static string Stats(Member m)=>Level(m.level)+"　·　资质 "+m.aptitude+"　·　"+RoundName(m);
        protected override void Rebuild()=>Draw(sample);
        protected override void Release()
        {
            all=visible=null;table=null;byId=null;selected=null;search=rename=lookup=null;
            priorFocus=null;detail=overlay=null;dialog=null;underlay=null;
            reading=null;floating.Clear();homePositions.Clear();submitFrame=-1;composing=false;
            base.Release();
        }
        void LoadSamples()
        {
            var example=JsonUtility.FromJson<Example>(examples.text);
            all=example.members;
            table=JsonUtility.FromJson<Table>(File.ReadAllText(Path.Combine(Art,"Resources/Familiars/Growth.json")));
            byId=table.blessings.ToDictionary(t=>t.id);
            foreach(var t in table.blessings)
            {
                // The editor has no native text resolver. Keep the preview's resolved text and icon aliases out of the game.
                var label=example.labels.FirstOrDefault(x=>x.id==t.id);
                if(!string.IsNullOrEmpty(label?.description))t.description=label.description;
                t.iconPath=!string.IsNullOrEmpty(label?.icon)?label.icon:
                    (t.iconPath.StartsWith("Mods/",StringComparison.Ordinal)?t.iconPath.Substring(5):"Host/GameResources/"+t.iconPath)+".png";
            }
            foreach(var m in all)
            {
                m.nickname=m.species;
                if(m.owned.Length>4||m.Pending&&(m.choices.Length!=(m.aptitude>=70?3:2)||m.owned.Length==4)||
                    m.choices.Any(id=>!Matches(byId[id],m)||m.owned.Contains(id)||byId[id].requiredLevel>2*m.owned.Length+2))
                    throw new InvalidDataException("Invalid sample: "+m.id);
            }
        }
        bool Matches(Trait t,Member m)
        {
            var species=table.speciesProfiles.FirstOrDefault(s=>s.fullSpeciesId==m.id||"Partner_"+s.fullSpeciesId.TrimStart('*')==m.id);
            return t.Matches(species?.fullSpeciesId??m.id,species?.tags??Array.Empty<string>());
        }
        void SetUp()
        {
            PrepareMaster();
            // Best-fit can compress a paragraph to a single tiny line in the local uGUI font.
            foreach(var pair in captions)
            {
                var label=pair.Value;
                if(pair.Key.name is "Story" or "Description" or "Effect" or "Text" or "Body")
                {
                    label.resizeTextForBestFit=false;
                    label.lineSpacing=1.07f;
                }
            }
            detail=At(window,"Detail");
            scroll=At(detail,"Scroll").GetComponent<ScrollRect>();
            overlay=At(window,"Overlay");
            underlay=new[]{"Title","Selection","Detail"}.Select(s=>At(window,s).gameObject.AddComponent<CanvasGroup>()).ToArray();
            search=BindInput("Selection/Search","搜索昵称或种族",s=>Paint());
            lookup=BindInput("Overlay/Guide/Search","搜索祝福名称或效果",s=>DrawGuide(true));
            rename=BindInput("Overlay/Prompt/Input","输入使魔昵称",null,24);
            rename.onValueChanged.AddListener(CheckNickname);
            rename.onSubmit.AddListener(_=>{
                if(rename.isFocused&&!rename.wasCanceled&&!composing&&Input.compositionString.Length==0)
                    submitFrame=Time.frameCount;
            });
            var title=At(window,"Title");
            for(int i=0;i<4;i++)
            {
                int n=i;
                string slot="Tab"+i;
                IconLabel(title,slot,new[]{"使魔名录","成长路线","本轮祝福","使魔重生"}[i],i);
                Click(title,slot,()=>Open(n));
            }
            Click(title,"Close",Exit);
            var left=At(window,"Selection");
            Click(left,"Filter",()=>Options(false));
            Click(left,"Sort",()=>Options(true));
            Click(left,"Switch",()=>{cards=!cards;Paint();});
            Click(left,"Empty/Clear",()=>{filter=0;search.SetTextWithoutNotify("");Paint();});
            var actions=At(detail,"Actions");
            IconLabel(actions,"History","往轮历程",4);IconLabel(actions,"Guide","祝福图鉴",5);
            Click(actions,"History",History);Click(actions,"Guide",Guide);
            foreach(Transform pane in overlay)if(pane.name!="Shade")Click(pane,"Close",Dismiss);
            foreach(var btn in window.GetComponentsInChildren<Selectable>(true))
                btn.navigation=new Navigation{mode=Navigation.Mode.None};
        }
        public void Draw(View view)
        {
            if(!window)SetUp();
            LoadSamples();
            if(dialog!=null)Dismiss();
            window.gameObject.SetActive(true);
            chapter=filter=sort=0;cards=view==View.Roster;search.SetTextWithoutNotify("");
            Focus(view switch{
                View.TwoOptions=>"Partner_10004",View.History or View.Rebirth or View.ConfirmRebirth or View.AfterRebirth=>"Partner_10002",
                _=>"Terrias_terrias_dusk"});
            switch(view)
            {
                case View.Growth:chapter=1;break;
                case View.TwoOptions:case View.Blessings:case View.ConfirmChoice:chapter=2;option=0;break;
                case View.Rebirth:case View.ConfirmRebirth:chapter=3;break;
                case View.Empty:search.SetTextWithoutNotify("没有匹配的名字");break;
            }
            Paint();
            switch(view)
            {
                case View.Portrait:Portrait();break;
                case View.ConfirmChoice:Ask();break;
                case View.Guide:Guide();break;
                case View.History:History();break;
                case View.ConfirmRebirth:Restart();break;
                case View.AfterRebirth:NewRound();break;
                case View.Rename:Rename();break;
                case View.Filter:Options(false);break;
            }
            Canvas.ForceUpdateCanvases();
        }
        void Focus(string id)
        {
            selected=all.Single(m=>m.id==id);
            stage=Math.Min(3,selected.owned.Length);option=-1;
        }
        void Open(int page)
        {
            chapter=page;Focus(selected.id);Paint();
        }
        void Pick(Member m)
        {
            Focus(m.id);Paint();
        }
        void Paint(bool retain=false)
        {
            string term=search.text.Trim();
            var rows=all.Where(m=>(m.nickname.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||
                m.species.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)&&
                (filter switch{1=>m.Pending,2=>m.Ready,3=>m.past.Length>0,_=>true}));
            visible=(sort switch{1=>rows.OrderByDescending(m=>m.level),2=>rows.OrderByDescending(m=>m.aptitude),
                3=>rows.OrderBy(m=>m.nickname,StringComparer.CurrentCulture),_=>rows}).ToArray();
            if(retain&&!visible.Contains(selected))
            {
                filter=0;search.SetTextWithoutNotify("");Paint();return;
            }
            if(visible.Length>0&&!visible.Contains(selected))Focus(visible[0].id);
            for(int i=0;i<4;i++)Command(window,"Title/Tab"+i,i==chapter);
            Write(window,"Footer/Hint",Tips[chapter]);
            Selection();
            bool any=visible.Length>0;
            Active(window,"Hint",!any);detail.gameObject.SetActive(any);
            if(!any)return;
            Detail();
        }
        void Exit()
        {
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(null);
            window.gameObject.SetActive(false);
        }
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            if(!window.gameObject.activeSelf)
            {
                if(Input.GetKeyDown(KeyCode.Return))window.gameObject.SetActive(true);
                return;
            }
            if(dialog==null)Animate();
            if(composing||Input.compositionString.Length!=0)return;
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(dialog!=null)Dismiss();
                else if(search.isFocused)search.DeactivateInputField();
                else Exit();
                return;
            }
            if(dialog!=null||search.isFocused)return;
            if(Input.GetKeyDown(KeyCode.Q))Open((chapter+3)%4);
            if(Input.GetKeyDown(KeyCode.E))Open((chapter+1)%4);
            int shift=Input.GetKeyDown(KeyCode.LeftArrow)?-1:Input.GetKeyDown(KeyCode.RightArrow)?1:0;
            if(shift!=0&&visible.Length>0)Pick(visible[(Array.IndexOf(visible,selected)+shift+visible.Length)%visible.Length]);
        }
        void LateUpdate()
        {
            if(!Application.isPlaying||!window)return;
            composing=Input.compositionString.Length!=0;
            // Restore focus only after EventSystem has consumed the input field's submit.
            if(submitFrame==Time.frameCount&&!composing)SaveNickname();
            submitFrame=-1;
        }
    }
}
#endif
