using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;

namespace Terrias.Adventure;

internal sealed class AbyssOpening:AbyssSheet,IOpeningPanel
{
    private const string Root=Stage+"Opening/",Book=Root+"Book/",Guide=Root+"Guide/";
    private static readonly (string Title,string Text)[] Topics={
        ("开局牌组","法杖敲头 ×3、魔能屏障 ×4、冥想针剂 ×2\n无锋重刃、火雨术，另加 4 张主题牌。"),
        ("地图节点","每层共 6 站，首战和末位首领固定。\n房主从 8 张节点牌中选 4 张安排路线。"),
        ("深入或撤离","深渊没有终点。全员完成必选项后，\n房主可在地图撤离，按累计深度结算。"),
        ("潜行阶段","前 6 层，房主在每层开始时选择震荡。\n从第 2 层起，每人每层领一次里程碑。"),
        ("无尽阶段","第 7 层起注视至少为 5。战斗胜利后，\n领完奖励触发震荡，再增加 1 点注视。"),
        ("深渊震荡","房主选策略，各人先付代价再获收益。\n注视越高，必选项越多，敌人越强。"),
        ("战后奖励","战胜可获选牌和遗物等奖励。第 7 层起，\n普通战和精英战的奖励不再包含祝福。"),
        ("焚毁与裂痕","新牌入主牌组和备用区均附带焚毁。裂痕\n只选主牌组，累计打出 3 次后本场碎裂。"),
        ("本源上限","进图后三类本源上限至少为 50。\n保留更高上限，当前值仍需自行成长。")
    };
    private int guide,page,preview;
    private string revision="";
    private OpeningPanelChange result=null!;
    public void Reset(){Clear();guide=page=preview=0;revision="";}
    private void Fold()=>result=new OpeningPanelChange(OpeningPanelCommand.Collapse);
    public OpeningPanelChange Input(ViewAction input)
    {
        result=new OpeningPanelChange(OpeningPanelCommand.Refresh);
        if(input.Key=="Close"){if(!CloseDetail())Fold();}
        else if(actions.TryGetValue(input.Key,out var act))act();
        return result;
    }
    public ViewComponent Render(OpeningPanelState state)
    {
        var form=state.Form;
        if(state.Waiting)
        {
            Clear();
            Wait("正在核对主题牌组",state.Notice.Length>0?state.Notice:"等待房主确认 15 张起始牌。","收起后可从地图继续查看。",state.CanQuery?"查询进度":"收起",
                ()=>result=new OpeningPanelChange(state.CanQuery?OpeningPanelCommand.Query:OpeningPanelCommand.Collapse));
            return Finish();
        }
        var cards=form.Cards.ToDictionary(c=>c.Id,StringComparer.Ordinal);
        var themes=EndlessExpedition.Decks.Where(t=>(t.RequiredPack==null||form.Packs.Contains(t.RequiredPack,StringComparer.OrdinalIgnoreCase))&&
            t.Cards.All(cards.ContainsKey)).ToArray();
        int selected=Array.FindIndex(themes,t=>t.Cards.SequenceEqual(state.Draft.Cards));
        if(themes.Length==0)
        {
            Clear();Wait("主题牌组尚未就绪","等待起始牌资料。","请从地图重新打开选牌。","收起",Fold);return Finish();
        }
        if(revision!=form.Revision||preview>=themes.Length)
        {Reset();revision=form.Revision;preview=Math.Max(0,selected);page=preview/4;Focus(Book+"Theme"+(preview%4));}
        Begin("Opening","无尽深渊","首图整备　·　选择 1 套主题牌组");
        Button(Header+"Fold","收起",Fold);
        for(int i=0;i<3;i++)
        {
            var item=Topics[guide*3+i];string path=Guide+"Section"+i+"/";
            sheet.Text(path+"Heading",item.Title);sheet.Text(path+"Text",item.Text);
        }
        Pages(Guide,guide,3,n=>guide=n);
        Pages(Book,page,(themes.Length+3)/4,n=>{page=n;preview=page*4;Focus(Book+"Theme0");});
        sheet.Text(Book+"Heading","可选主题　·　"+themes.Length+" 套");
        for(int i=0;i<4;i++)
        {
            int index=page*4+i;string path=Book+"Theme"+i;
            sheet.Visible(path,index<themes.Length);
            if(index>=themes.Length)continue;
            sheet.Rect(path,x:40+i*232+(4-Math.Min(4,themes.Length-page*4))*116);
            var theme=themes[index];
            Art(path+"/Cover",ContentKind.CardPack,theme.RequiredPack??"cardpack_1");
            sheet.Text(path+"/Label",theme.Title);sheet.Visible(path+"/Selected",selected==index);
            Button(path,theme.Title,()=>{
                preview=index;
                result=new OpeningPanelChange(OpeningPanelCommand.Edit,
                    new OpeningSelection(theme.Cards,form.Origins.ToDictionary(o=>o.Name,_=>0),Array.Empty<string>()),3);
            });
            Hover(path,()=>preview=index);
        }
        var shown=themes[preview];
        sheet.Text(Book+"Caption","预览「"+shown.Title+"」　·　点击卡牌查看详情");
        for(int i=0;i<4;i++)
        {
            string slot=Book+"Slot"+i;var card=cards[shown.Cards[11+i]];
            Card(slot+"/Card/",card);
            Button(slot,"查看"+card.Name,()=>Inspect(slot,card,"主题牌　·　"+shown.Title));
        }
        sheet.Text(Root+"Selection",state.Notice.Length>0?state.Notice:selected<0?"请先点选主题，再确认 15 张起始牌":
            "已选「"+themes[selected].Title+"」　·　11 张基础牌与 4 张主题牌");
        sheet.Text(Root+"Confirm/Label","确认主题");
        Button(Root+"Confirm","确认主题",()=>result=new OpeningPanelChange(OpeningPanelCommand.Submit),selected>=0&&state.Step==3);
        return Finish();
    }
}
