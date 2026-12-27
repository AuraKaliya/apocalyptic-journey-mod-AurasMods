#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class EndlessAbyssPreview
    {
        [Serializable] sealed class Topic { public string name,text; }
        [Serializable] sealed class Theme { public string title,cover; public string[] cards; }
        [Serializable] sealed class Card { public string key,name,kind,tag,icon,cost,text,detail; public int rank; }
        [Serializable] sealed class Instance { public string key,seal; public bool burn,crack,reserve; }
        [Serializable] sealed class Relic { public string name,text,icon; public int tier; }
        const int ThemesPerPage=4;
        int selectedTheme,previewTheme,guidePage,themePage;
        int ThemeCount=>current==View.AcademyOnly?1:data.themes.Length;
        RectTransform book,guide;
        void ResetBook()
        {
            selectedTheme=current switch {View.OpeningChosen or View.ThemePreview=>0,View.Ritual=>10,_=>-1};
            previewTheme=current==View.ThemePreview?1:Math.Max(0,selectedTheme);
            themePage=previewTheme/ThemesPerPage;
            guidePage=current switch {View.Ritual=>2,View.Guide=>1,_=>0};
        }
        void Pager(Transform parent,int index,int count)
        {
            Write(parent,"Pages/Index",(index+1)+" / "+count);
            SetEnabled(parent,"Pages/Prev",index>0);SetEnabled(parent,"Pages/Next",index+1<count);
        }
        void PageActions(Transform parent,Action<int> change)
        {
            Click(parent,"Pages/Prev",()=>change(-1));
            Click(parent,"Pages/Next",()=>change(1));
        }
        void Observe(Transform control,Action inspect=null)
        {
            var trigger=control.gameObject.AddComponent<EventTrigger>();
            Bind(trigger,EventTriggerType.Select,()=>{returnFocus=control;inspect?.Invoke();});
            if(inspect!=null)Bind(trigger,EventTriggerType.PointerEnter,inspect);
        }
        void ConnectBook()
        {
            book=At(opening,"Book");guide=At(opening,"Guide");
            PageActions(guide,delta=>{
                guidePage+=delta;ReadGuide();
                bool forward=delta>0?guidePage+1<data.guide.Length/3:guidePage==0;
                Focus(At(guide,forward?"Pages/Next":"Pages/Prev"));
            });
            PageActions(book,delta=>{
                themePage+=delta;previewTheme=themePage*ThemesPerPage;
                PaintThemes();Focus(At(book,"Theme0"));
            });
            for(int i=0;i<ThemesPerPage;i++)
            {
                int j=i;
                int CurrentTheme()=>themePage*ThemesPerPage+j;
                var theme=At(book,"Theme"+i);
                Observe(theme,()=>PreviewCards(CurrentTheme()));
                Click(book,"Theme"+i,()=>{
                    selectedTheme=CurrentTheme();previewTheme=selectedTheme;
                    returnFocus=theme;PaintThemes();
                });
                Click(book,"Slot"+i,()=>{
                    var card=FindCard(data.themes[previewTheme].cards[j]);
                    Inspect(At(book,"Slot"+j),card,null,null,"主题牌　·　"+data.themes[previewTheme].title);
                });
            }
            Click(opening,"Confirm",()=>{
                if(selectedTheme<0)return;
                ShowProgress("牌组已确认",data.themes[selectedTheme].title+"　·　11 张基础牌 ＋ 4 张主题牌",
                    "全员已完成开局，接下来由房主选择队伍震荡。","Seal","",()=>Draw(View.Arrival),"进入震荡");
            });
        }
        void OpenBook()
        {
            ReadGuide();PaintThemes();
            Enter(Step.Opening,At(book,"Theme"+(previewTheme%ThemesPerPage)),"无尽深渊",
                "首次启程　·　选择自己的起始牌组");
        }
        void ReadGuide()
        {
            Pager(guide,guidePage,data.guide.Length/3);
            for(int i=0;i<3;i++)
            {
                var topic=data.guide[guidePage*3+i];
                var item=At(guide,"Section"+i);
                Write(item,"Heading",topic.name);
                Write(item,"Text",topic.text);
            }
        }
        void PaintThemes()
        {
            Pager(book,themePage,(ThemeCount+ThemesPerPage-1)/ThemesPerPage);
            Write(book,"Heading","可选主题　·　"+ThemeCount+" 套");
            for(int i=0;i<ThemesPerPage;i++)
            {
                var p=At(book,"Theme"+i);
                int count=Math.Min(ThemesPerPage,ThemeCount-themePage*ThemesPerPage);
                p.anchoredPosition=new Vector2(40+i*232+(ThemesPerPage-count)*116,-74);
                int index=themePage*ThemesPerPage+i;
                p.gameObject.SetActive(index<ThemeCount);
                if(index>=ThemeCount)continue;
                var theme=data.themes[index];
                var icon=ImageFile(Path.Combine(Repo,Native,"Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/卡包封面",theme.cover+".png"));
                Show(p,"Cover",icon?icon:ArtAt("Seal"));
                Active(p,"Selected",index==selectedTheme);
                Write(p,"Label",theme.title);
            }
            PreviewCards(previewTheme);
            SetEnabled(opening,"Confirm",selectedTheme>=0);
            Write(opening,"Confirm/Label","确认主题");
            Write(opening,"Selection",selectedTheme<0?"请先点选主题，再确认 15 张起始牌":
                "已选「"+data.themes[selectedTheme].title+"」　·　11 张基础牌 ＋ 4 张主题牌");
        }
        void PreviewCards(int index)
        {
            if(index<0||index>=ThemeCount)return;
            previewTheme=index;
            var theme=data.themes[index];
            Write(book,"Caption","预览「"+theme.title+"」　·　点击卡牌查看详情");
            for(int i=0;i<4;i++)DrawCard(At(book,"Slot"+i+"/Card"),FindCard(theme.cards[i]),null);
        }
        Card FindCard(string key)=>data.cards.Single(c=>c.key==key);
        static string Tags(Card card,Instance copy)
        {
            string value=card.tag;
            if(copy!=null)
            {
                if(copy.burn&&!value.Contains("焚毁"))value+=(value.Length==0?"":" · ")+"焚毁";
                if(copy.crack)value+=(value.Length==0?"":" · ")+"裂痕";
            }
            return value.Length==0?card.kind:value;
        }
        void DrawCard(RectTransform p,Card card,Instance copy)
        {
            Show(p,"Art",LocalArt(card.icon,"Visitor"));
            Show(p,"Frame",Core("Deck/Sprites/Deck"+new[]{"Copper","Gold","Prism"}[card.rank-1]));
            Show(p,"Rank",Core("Deck/Sprites/DeckRank"+card.rank));
            Write(p,"Caption",card.name);Write(p,"Cost",card.cost);
            Write(p,"Text",card.text);Write(p,"Tag",Tags(card,copy));
        }
    }
}
#endif
