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
    public sealed partial class SolarPreparationPreview:CompanionPreview
    {
        public enum View { Deck, Origins, Blessings, Review, Empty, Partial, Threshold, CardDetails, Waiting, NoMatches, Recovery, PackPicker, PreparedPack }
        public View sample;
        [Serializable] sealed class Choice
        {
            public string id,name,tag,text,extra,pack,icon;
            public int cost,tier,copies;
        }
        [Serializable] sealed class Origin
        {
            public string name,color;
            public int value,max,add;
            public string[] milestones;
            public int Total=>value+add;
        }
        [Serializable] sealed class Pack { public string id,name,cover; }
        [Serializable] sealed class Example
        {
            public Choice[] cards,blessings;
            public Origin[] origins;
            public string modePack;
            public string[] preparedPacks;
            public Pack[] packs;
        }
        static readonly string[] Pages={"Deck","Origins","Blessings","Review"};
        static readonly string[] Tier={"四阶","三阶","二阶","一阶"};
        static readonly int[] Limits={2,3,5,5};
        static readonly string[] Primary={"分配本源","选择祝福","核对整备","确认整备"};
        Example data;
        InputField search;
        int step,filter,page,selected,rank,blessingPage;
        bool waiting,failed;
        bool Frozen=>waiting||failed;
        GameObject resume;
        CanvasGroup[] background;
        Choice lastCard;
        GameObject lastControl;
        public int Step=>step;
        public int Cards=>data.cards.Sum(c=>c.copies);
        public int Points=>data.origins.Sum(o=>o.add);
        public int Gifts=>data.blessings.Sum(c=>c.copies);
        IEnumerable<Choice> GiftsAt(int index)=>data.blessings.Where(b=>b.tier==4-index);
        int Chosen(int tier)=>GiftsAt(tier).Sum(b=>b.copies);
        bool Full(int index)=>index switch
        {
            0=>Cards==11,1=>Points==50,2=>Enumerable.Range(0,4).All(i=>Chosen(i)==Limits[i]),3=>Ready(3),_=>false
        };
        bool Ready(int destination)=>Enumerable.Range(0,destination).All(Full);
        static string GameArt=>HostReference.Assets;
        Sprite CardArt(Choice c)=>ImageFile(string.IsNullOrEmpty(c.icon)
            ?Path.Combine(Art,"ModResource/Images/Card/Terrias",c.id+".png")
            :Path.Combine(GameArt,"GameResources",c.icon+".png"));
        Sprite Blessing(string name)
        {
            string file=Path.Combine(GameArt,"GameResources/Icon/Blessing",name+".png");
            return ImageFile(file)??Core("Decorations/Sprites/SectionLozenge");
        }
        protected override void Rebuild()=>Draw(sample);
        void SetUp()
        {
            PrepareMaster();
            search=BindInput("Deck/Search","搜索卡牌",s=>{page=0;PaintDeck();});
            Show(window,"Header/Avatar",ImageFile(Path.Combine(Art,"Resources/Characters/Wuna/Avatar.png")));
            Show(window,"Header/Seal",ImageFile(Path.Combine(Art,"ModResource/Images/Card/Terrias/solar_coronation.png")));
            Show(window,"Origins/Figure/Visual/Portrait",ImageFile(Path.Combine(Art,"Resources/Characters/Wuna/CareerPortrait.png")));
            Show(window,"Review/Origins/Visual/Portrait",ImageFile(Path.Combine(Art,"ModResource/Images/Dialogue/WuNa.png")));
            foreach(var e in captions)
            {
                var label=e.Value;
                label.alignByGeometry=true;
                if(e.Key.name=="Description")
                {
                    label.lineSpacing=.92f;
                    if(e.Key.parent.name.StartsWith("Card",StringComparison.Ordinal))label.resizeTextMinSize=15;
                    if(e.Key.parent.name.StartsWith("Gift",StringComparison.Ordinal))label.resizeTextForBestFit=false;
                }
            }
            for(int i=0;i<10;i++)DetailsTrigger(At(window,"Deck/Card"+i));
            for(int i=0;i<8;i++)DetailsTrigger(At(window,"Blessings/Gift"+i));
            Click(window,"Header/Close",Collapse);
            Click(window,"Footer/Back",()=>Go(step-1));
            Click(window,"Detail/Dialog/Close",CloseDetail);
            Click(window,"Deck/Pack",OpenPicker);
            Click(window,"PackPicker/Dialog/Close",ClosePicker);
            foreach(var b in window.GetComponentsInChildren<Button>(true))b.navigation=new Navigation{mode=Navigation.Mode.Automatic};
            background=Pages.Concat(new[]{"Header","Footer"}).Select(id=>At(window,id).gameObject.AddComponent<CanvasGroup>()).ToArray();
            At(window,"Detail/Dialog/Card").GetComponent<Button>().interactable=false;
            resume=Own(Instantiate(transform.Find("Resume").gameObject,transform,false));
            resume.name="ResumeButton";
            LocalLabels(resume.transform);
            resume.GetComponent<Button>().onClick.AddListener(Resume);
        }
        void DetailsTrigger(RectTransform tile)
        {
            var events=tile.gameObject.AddComponent<EventTrigger>();
            var entry=new EventTrigger.Entry{eventID=EventTriggerType.PointerClick};
            entry.callback.AddListener(e=>{
                if(((PointerEventData)e).button!=PointerEventData.InputButton.Right)return;
                Inspect(tile);
            });
            events.triggers.Add(entry);
        }
        void Inspect(Transform tile)
        {
            if(tile.gameObject.activeInHierarchy&&!OverlayOpen
                &&visible.TryGetValue(tile,out var item))Details(item,tile.gameObject);
        }
        public void Draw(View view,string[] prepared=null)
        {
            data=JsonUtility.FromJson<Example>(examples.text);
            LoadPacks(prepared??data.preparedPacks);
            if(!window)SetUp();
            visible.Clear();
            lastControl=null;
            step=view switch{View.Origins or View.Threshold=>1,View.Blessings=>2,View.Review or View.Waiting or View.Recovery=>3,_=>0};
            selected=filter=page=rank=blessingPage=0;
            waiting=view==View.Waiting;failed=view==View.Recovery;
            if(view is View.Empty or View.Partial)
            {
                foreach(var c in data.cards.Skip(view==View.Empty?0:4))c.copies=0;
                foreach(var o in data.origins)o.add=0;
                foreach(var g in data.blessings)g.copies=0;
            }
            if(view==View.Threshold)data.origins[0].add=15;
            // A smaller sample pack selection may invalidate some of the example's starting cards.
            if(!Ready(step))
            {
                step=Enumerable.Range(0,step).First(i=>!Full(i));
                waiting=failed=false;
            }
            lastCard=view==View.Empty?null:data.cards.FirstOrDefault(c=>c.id=="solar_ignition");
            if(view==View.PreparedPack)packFilter=data.packs.FirstOrDefault(p=>p.id!=data.modePack);
            search.SetTextWithoutNotify(view==View.NoMatches?"无匹配项":"");
            Overlay(null);
            Resume();
            if(view==View.CardDetails)Inspect(At(window,"Deck/Card9"));
            if(view==View.PackPicker)OpenPicker();
        }
        void Collapse()
        {
            window.gameObject.SetActive(false);resume.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(resume);
        }
        void Resume()
        {
            bool reopening=resume.activeSelf;
            resume.SetActive(false);window.gameObject.SetActive(true);Paint();
            if(reopening)EventSystem.current?.SetSelectedGameObject(At(window,Frozen?"Header/Close":"Header/Step"+step).gameObject);
        }
        void Go(int to)
        {
            if(Frozen||to<0||to>3||!Ready(to))return;
            step=to;Paint();
        }
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(!window.gameObject.activeSelf)Resume();
                else if(At(window,"Detail").gameObject.activeSelf)CloseDetail();
                else if(At(window,"PackPicker").gameObject.activeSelf)ClosePicker();
                else if(step==0&&search.text.Length!=0)search.text="";
                else if(step>0&&!Frozen)Go(step-1);
                else Collapse();
            }
            if(Input.GetKeyDown(KeyCode.I)&&!search.isFocused&&EventSystem.current?.currentSelectedGameObject is GameObject go)
                Inspect(go.transform);
        }
        void Paint()
        {
            for(int i=0;i<4;i++)
            {
                int ix=i;
                Active(window,Pages[i],step==i);
                var control=At(window,"Header/Step"+i);
                Click(window,"Header/Step"+i,()=>Go(ix),!Frozen&&Ready(i));
                var color=step==i?Gold:i<step?Green:Muted;
                Write(control,"Index",i<step?"✓":(i+1).ToString(),color);
                Write(control,"Name",new[]{"开局牌组","分配本源","选择祝福","确认整备"}[i],color);
                control.Find("Orbit").GetComponent<Image>().color=step==i?Color.white:i<step?Hue("A0DCD9AB"):Hue("B3A5C973");
            }
            switch(step){case 0:PaintDeck();break;case 1:PaintOrigins();break;case 2:PaintGifts();break;case 3:PaintReview();break;}
            var footer=At(window,"Footer");
            Active(footer,"Back",step!=0&&!Frozen);
            var tip=At(footer,"Tip");
            tip.anchoredPosition=new Vector2(step==0||Frozen?0:202,-18);
            string hint=step switch
            {
                0 when Cards==11=>"牌组已满。点击卡牌查看详情，点击右侧减号移除一张。",
                0=>"左键加入牌组　　右键查看详情　　收起后保留选择",
                1=>"点击本源查看超凡祝福。分配后仍可返回修改。",
                2 when Chosen(rank)==Limits[rank]=>"本阶已满。点击左侧查看详情，点击右侧移除一份。",
                2=>"点击左侧选择祝福，点击右侧移除一份。",
                _=>"确认后将替换本局初始牌组，并结算本源和祝福。"
            };
            if(waiting)hint="已提交整备，正在等待房主确认。可收起窗口。";
            if(failed)hint="尚未收到确认，请查询上次提交的结果。";
            Write(footer,"Tip",hint,failed?Red:Muted);
            string progress=step switch
            {
                0=>Cards==11?"已选满 11 张":$"还需选择 {11-Cards} 张",
                1=>Points==50?"已分配 50 点":$"剩余 {50-Points} 点",
                2=>Gifts==15?"已选满 15 份":$"还需选择 {15-Gifts} 份",
                _=>waiting?"等待确认":failed?"结果待核对":"整备齐全"
            };
            Write(footer,"Progress",progress,failed?Red:Full(step)&&!waiting?Green:Gold);
            Write(footer,"Next/Label",waiting?"已提交":failed?"查询结果":Primary[step],Full(step)&&!waiting?Gold:Muted);
            Click(footer,"Next",()=>{
                if(step<3)Go(step+1);
                else {waiting=true;failed=false;Paint();}
            },Full(step)&&!waiting);
        }
        readonly Dictionary<Transform,Choice> visible=new();
        protected override void Release(){visible.Clear();base.Release();}
        void TileFace(Transform tile,Choice card,bool focus)
        {
            Show(tile,"Illustration",CardArt(card));
            Show(tile,"Frame",Core("Deck/Sprites/Deck"+new[]{"Copper","Gold","Prism"}[card.tier-1]));
            Show(tile,"Rank",Core("Deck/Sprites/DeckRank"+card.tier));
            Write(tile,"Name",card.name);Write(tile,"Cost",card.cost);
            Write(tile,"Description",card.text);Write(tile,"Tag",card.tag);
            Active(tile,"Quantity",card.copies>0);
            Write(tile,"Quantity/Count","×"+card.copies);
            Active(tile,"Focus",focus);
        }
        bool OverlayOpen=>At(window,"Detail").gameObject.activeSelf||At(window,"PackPicker").gameObject.activeSelf;
        void Overlay(string panel)
        {
            foreach(var group in background)group.interactable=group.blocksRaycasts=panel==null;
            Active(window,"Detail",panel=="Detail");
            Active(window,"PackPicker",panel=="PackPicker");
        }
        void Details(Choice item,GameObject control)
        {
            lastControl=control;
            var box=At(window,"Detail/Dialog");
            bool card=item.id!=null&&item.id.Length>0;
            Overlay("Detail");
            Active(box,"Orbit",!card);Active(box,"Art",!card);Active(box,"Card",card);
            if(card)TileFace(At(box,"Card"),item,false);
            else Show(box,"Art",Blessing(item.name));
            Write(box,"Title",item.name);
            Write(box,"Kind",card?$"{data.packs.First(p=>p.id==item.pack).name}　·　{item.cost} 费":Tier[4-item.tier]+"祝福");
            Write(box,"Text",string.IsNullOrEmpty(item.extra)?item.text.Replace("\n",""):item.extra);
            EventSystem.current?.SetSelectedGameObject(box.Find("Close").gameObject);
        }
        void CloseDetail()
        {
            Overlay(null);
            if(lastControl)EventSystem.current?.SetSelectedGameObject(lastControl);
        }
    }
}
#endif
