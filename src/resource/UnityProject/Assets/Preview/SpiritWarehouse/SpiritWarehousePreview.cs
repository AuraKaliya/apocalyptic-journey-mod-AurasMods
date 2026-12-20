#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    [ExecuteAlways]
    public sealed partial class SpiritWarehousePreview:SpiritDetailPreview
    {
        public enum View
        {
            Collection, Sources, Abilities, Intent, CatAbilities, Equipment, Compare, Changes,
            Growth, Unlocks, Allocation, Ascension, Confirm, Vault, Transfer, Wishes, Presets,
            Dismantle, Formation, Filters, Empty, ConfirmWish, WishReveal, WishResults
        }
        public View sample;
        [Serializable] sealed class Profile
        {
            public int serial,value;
            public bool locked,protectedInRun;
            public int[] allocation,lessons;
            [NonSerialized] public bool consumed;
        }
        [Serializable] sealed class Pool { public string name; public int[] sets; }
        [Serializable] sealed class Archive
        {
            public Profile[] entries;
            public int[] team,locked;
            public Pool[] banners;
        }
        Archive demo;
        Profile Entry=>demo.entries[member];
        int chapter,lesson,seat;
        int[] Team=>demo.team;
        int[] visible=Array.Empty<int>();
        int[] growthDraft;
        readonly HashSet<int> materials=new();
        readonly Dictionary<int,string> facets=new();
        int sort;
        string search="";
        InputField find,gearFind,prompt;
        bool modal;
        protected override bool SwapIntents=>true;
        protected override void Rebuild()=>Draw(sample);
        protected override void Release()
        {
            ReleaseWish();
            find=gearFind=prompt=null;
            demo=null;modal=false;
            base.Release();
        }
        const string BodyKey="Scroll/Viewport/Content";
        static readonly string[] Symbols={
            "12 2 22 8 12 14 2 8 12 2;2 12 12 18 22 12;2 16 12 22 22 16",
            "12 2 15 9 22 12 15 15 12 22 9 15 2 12 9 9 12 2;3 2 3 6;1 4 5 4;21 18 21 22;19 20 23 20",
            "12 7 9 2 5 4 6 9 2 10 2 14 7 16 7 20 11 22 14 17 18 20 22 16 18 12 22 8 18 4 12 7;12 9 15 12 12 15 9 12 12 9",
            "9 4 5 6 5 10 9 12 13 10 13 6 9 4;2 20 4 16 9 14 14 16 16 20;16 5 19 7 19 10 16 12;18 15 21 17 22 20",
            "5 10 19 10 19 21 5 21 5 10;8 10 8 5 11 3 14 3 16 5 16 10;12 14 12 17",
            "5 10 19 10 19 21 5 21 5 10;8 10 8 5 11 3 14 3 16 5;12 14 12 17",
            "2 4 22 4 14 13 14 19 10 21 10 13 2 4","3 5 12 5;3 10 10 10;3 15 9 15;17 3 17 21;13 17 17 21 21 17",
            "4 12 10 18 21 5","4 12 20 12;12 4 12 20","2 10 6 4 18 4 22 10 12 21 2 10 22 10;12 4 8 10 12 21 16 10 12 4"
        };
        public Sprite Mark(int id)=>SymbolPath("Warehouse"+id,Symbols[id],Gold);
        Sprite Face(int id)=>Idle(data.spirits[id],1);
        string NameOf(int id)=>data.spirits[id].name+(demo.entries[id].serial>0?" #"+demo.entries[id].serial:"");
        IEnumerable<int> Owned()=>Enumerable.Range(0,data.spirits.Length).Where(i=>!demo.entries[i].consumed&&!empty);
        int PositionOf(int id)=>Array.IndexOf(Team,id);
        static readonly int[] Ranks={1,2,4,8,16},Budget={0,2,6,12,20,30};
        static int Rank(int points)=>Ranks.Count(v=>v<=points);
        void Sync(int id)=>data.spirits[id].rank=Rank(demo.entries[id].value);
        void ResetEdit()
        {
            ResetPreview();sheet=0;seat=-1;materials.Clear();
            growthDraft=Entry.allocation.ToArray();
        }
        public void Draw(View view)
        {
            CloseWish();
            Prepare();
            demo=JsonUtility.FromJson<Archive>(examples.text);
            if(demo.entries.Length!=data.spirits.Length||Team.Length!=6)throw new InvalidDataException("Invalid warehouse examples");
            for(int id=0;id<data.spirits.Length;id++)
            {
                Sync(id);
                for(int j=0;j<4;j++)data.spirits[id].attributes[j]+=demo.entries[id].allocation[j];
            }
            empty=view==View.Empty;modal=false;chapter=lesson=member=sort=slot=tab=0;
            search="";facets.Clear();ResetVault();
            if(empty){Array.Fill(Team,-1);foreach(var spirit in data.spirits)Array.Fill(spirit.equipment,-1);}
            if(!find)SetupFields();
            find.SetTextWithoutNotify("");gearFind.SetTextWithoutNotify("");
            BlockBehindSheet(false);
            ResetEdit();
            switch(view)
            {
                case View.Abilities:tab=1;break;
                case View.CatAbilities:tab=1;member=2;break;
                case View.Intent:tab=1;mode="Intent";edit=0;pick=4;break;
                case View.Equipment:tab=2;break;
                case View.Compare:case View.Changes:tab=2;mode="Gear";pick=60;break;
                case View.Growth:chapter=1;break;
                case View.Unlocks:chapter=1;member=2;break;
                case View.Allocation:chapter=lesson=1;growthDraft[0]++;break;
                case View.Ascension:case View.Confirm:chapter=1;lesson=2;materials.Add(12);break;
                case View.Vault:case View.Transfer:case View.Wishes:case View.Presets:case View.Dismantle:
                case View.ConfirmWish:case View.WishReveal:case View.WishResults:chapter=2;break;
                case View.Formation:chapter=3;member=4;seat=1;break;
            }
            window.gameObject.SetActive(true);
            Paint();
            if(view is View.Changes or View.Sources)Jump(true);
            if(view==View.Confirm)ReviewMerge();
            if(view==View.Transfer)Transfer(1,false);
            if(view==View.Filters)Filters();
            if(view==View.Wishes)Wishes();
            if(view==View.ConfirmWish)ReviewWish();
            if(view is View.WishReveal or View.WishResults)PresentWish(GrantExampleBatch(),view==View.WishReveal?.63f:1.2f);
            if(view==View.Presets)Presets();
            if(view==View.Dismantle){batch=1;selected.UnionWith(new[]{0,30});Paint();ReviewBatch();}
            Canvas.ForceUpdateCanvases();
        }
        void Open(int section,int pane=0)
        {
            chapter=section;tab=lesson=slot=0;
            if(section==0)tab=pane;
            if(section==1)lesson=pane;
            if(section!=2){batch=0;selected.Clear();}
            ResetEdit();Paint();
        }
        protected override void Switch(int id,int page)
        {
            member=id;tab=page;
            ResetEdit();Paint();
        }
        void Locate(int id)
        {
            if(!visible.Contains(id)){search="";find.SetTextWithoutNotify("");facets.Clear();}
            Switch(id,tab);
        }
        protected override void Paint(float position=1)
        {
            BeginPaint();scroll=null;
            for(int i=0;i<4;i++)
            {
                int n=i;string key="Title/Section"+n;
                Show(window,key+"/Icon",Mark(i));Command(window,key,i==chapter);
                Click(window,key,()=>Open(n));
            }
            Click(window,"Title/Close",Close);
            bool inventory=chapter==2;
            Active(window,"Collection",!inventory);Active(window,"Inventory",inventory);
            if(!inventory)Collection();
            bool valid=!inventory&&visible.Length>0;
            Active(window,"Empty",!inventory&&!valid);
            Active(window,"Stage",valid);Active(window,"Separator",valid);
            Active(window,"Pages",valid&&chapter==0);
            Active(window,"Training",valid&&chapter==1);
            Active(window,"Formation",valid&&chapter==3);
            bool nested=mode!=null||stat>=0||expanded>=0||seat>=0||batch!=0;
            Write(window,"Footer/Keys",(!valid?"":"←  →　切换精灵　　 "+(chapter<2?"Q  E　切换分页　　 ":""))+"Esc　"+(nested?"返回":"关闭"));
            string hint=chapter switch{
                1=>new[]{"能力随等级解锁，归元升星可获得本源点","调整的本源点数在保存后生效","归元会永久消耗同种精灵，穿戴的装备将返还"}[lesson],
                2=>batch==0?"圣遗物由本人收藏中的精灵共用":batch==1?"跨页选择装备后查看分解明细，受保护的装备不可分解":"每个部位选择一件圣遗物，未包含的部位会卸下",
                3=>"默认编队只用于新冒险，已有冒险的携带队不变",
                _=>mode!=null?"确认后保存到当前精灵，下次出战生效":new[]{"点选出战属性，查看本源与装备加成","点选意图或被动查看详情，固有元素不可更换","点选部位与装备格，确认后更换圣遗物"}[tab]};
            Write(window,"Footer/Hint",valid||inventory?hint:"精灵收藏");
            if(inventory)Vault(position);
            else if(!valid)
            {
                Show(window,"Empty/Icon",At(window,"Title/Icon").GetComponent<Image>().sprite);
                Write(window,"Empty/Title",empty?"精灵仓库还是空的":"没有找到精灵");
                Write(window,"Empty/Hint",empty?"在冒险中捕获精灵后，可在这里查看和培养。":"修改搜索词或清空筛选条件。");
            }
            else
            {
                Stage();
                if(chapter==0)PaintDetail(position);
                if(chapter==1)Training(position);
                if(chapter==3)Formation();
            }
            Canvas.ForceUpdateCanvases();
        }
        void Stage()
        {
            var stage=At(window,"Stage");var s=Current;int team=PositionOf(member);
            bool gear=tab==2;
            Active(stage,"Equipment",gear);Active(stage,"Badge",team>=0&&!gear);Active(stage,"Lock",!gear);
            Write(stage,"Badge/Label","编队 "+(team+1));
            Show(stage,"Lock/Icon",Mark(Entry.locked?4:5));
            Click(stage,"Lock",()=>{
                var selectedEntry=Entry;
                string action=selectedEntry.locked?"解除锁定":"锁定个体";
                Confirm(action,MemberLine(member)+"\n\n锁定后不能作为归元材料，仍可进行培养与编队。",action,()=>{
                    selectedEntry.locked=!selectedEntry.locked;Paint(Position);
                });
            });
            Portrait(stage,s);
            for(int i=0;i<5;i++)Write(stage,"Star"+i,"★",i<s.rank?HoneyStar:Hue("6D6580"));
            var title=Write(stage,"Name",NameOf(member));
            int element=ElementOf(s);
            var emblem=ShowElement(stage,"Element",Element(element));
            emblem.rectTransform.anchoredPosition=new Vector2(250-title.preferredWidth/2-51,-498);
            Write(stage,"Info","Lv. "+s.level+"　 │ 　资质 "+s.aptitude+"　 │　 "+Elements[element]+"元素");
            int n=s.level-1,cap=20+2*n+n*n/24;
            Write(stage,"Points",s.xp+" / "+cap);
            At(stage,"Progress").sizeDelta=new Vector2(444f*s.xp/cap,8);
            Write(stage,"First/Label",chapter==0?"培养":"查看属性");
            Write(stage,"Second/Label",chapter==0?(team<0?"加入编队":"调整编队"):chapter==1?"装配能力":"更换装备");
            Click(stage,"First",()=>Open(chapter==0?1:0));
            Click(stage,"Second",()=>{if(chapter==0)Open(3);else Open(0,chapter==1?1:2);});
        }
        static readonly Color HoneyStar=Hue("FFD77C");
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            bool escape=Input.GetKeyDown(KeyCode.Escape);
            if(UpdateWish(escape))return;
            if(!window.gameObject.activeSelf)
            {
                if(escape){window.gameObject.SetActive(true);Paint();}
                return;
            }
            if(modal){if(escape&&!prompt.isFocused)Dismiss();return;}
            if(find.isFocused||gearFind.isFocused)return;
            if(escape)
            {
                if(seat>=0){seat=-1;Paint();}
                else if(batch!=0){batch=0;selected.Clear();Paint();}
                else Back();
                return;
            }
            if(chapter!=2&&visible.Length>0)
            {
                int pageShift=Input.GetKeyDown(KeyCode.Q)?2:Input.GetKeyDown(KeyCode.E)?1:0;
                if(pageShift>0&&chapter<2)Open(chapter,((chapter==0?tab:lesson)+pageShift)%3);
                int step=Input.GetKeyDown(KeyCode.LeftArrow)?-1:Input.GetKeyDown(KeyCode.RightArrow)?1:0;
                if(step!=0)Switch(visible[(Array.IndexOf(visible,member)+visible.Length+step)%visible.Length],tab);
                Animate();
            }
            if(!scroll)return;
            if(Input.GetKeyDown(KeyCode.Home))scroll.verticalNormalizedPosition=1;
            if(Input.GetKeyDown(KeyCode.End))scroll.verticalNormalizedPosition=0;
            int direction=Input.GetKeyDown(KeyCode.PageUp)?1:Input.GetKeyDown(KeyCode.PageDown)?-1:0;
            if(direction!=0)scroll.verticalNormalizedPosition=Mathf.Clamp01(Position+direction*scroll.viewport.rect.height/Mathf.Max(1,scroll.content.rect.height-scroll.viewport.rect.height));
        }
    }
}
#endif
