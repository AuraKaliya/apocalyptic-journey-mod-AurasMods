using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Presentation;

namespace Terrias.Adventure;

internal sealed partial class AbyssJourney:AbyssSheet,IExpeditionPanel
{
    private const string Shock="Shock/Body/",Footer=Shock+"Footer/",Milestone=Stage+"Milestone/",Picker=Stage+"TargetPicker/",
        Page=Picker+"Page/",Exit=Stage+"Departure/Dialog/";
    private string identity="",option="",target="",back="";
    private int tier=1,page;
    private ExpeditionPanelChange change=null!;
    private bool targets;
    private static readonly Dictionary<string,(string Title,string Sprite,string Effect,string Scope,string Hint)> Options=new()
    {
        ["sacrifice"]=("献祭","Sacrifice","随机失去 1 件已装备遗物","有人未装备时，注视 +1","每人随机获得 2 张牌\n满仓保留，腾位后补领"),
        ["crack-cards"]=("裂痕","Crack","随机给最多 2 张牌附加裂痕","仅主牌组，无目标时注视 +1","每人获得 300 金币"),
        ["increase-gaze"]=("注视","GazeIllustration","全队深渊注视 +1","之后的敌人更强","每人生命上限 +20\n随机一项本源 +2"),
        ["evolution"]=("进化","EvolutionIllustration","敌方进化等级 +1","敌人获得额外特性","每人随机获得 1 个祝福"),
        ["relic"]=("遗物馈赠","RelicGift","挑选 1 件遗物","已解锁的 1 至 3 阶遗物","选定遗物后领取"),
        ["other-dimension-card"]=("异界来客","Visitor","随机获得 1 张次元牌","无需启用【更多的次元】","新牌附带焚毁"),
        ["remove-burnout"]=("焚毁净化","Purify","移除 1 张牌的焚毁","主牌组中带焚毁的牌","保留其他标签和附魔"),
        ["add-extinction"]=("绝灭铭刻","Extinction","为 1 张牌附加绝灭火漆","主牌组中未附魔的牌","打出次数 +5，用后彻底销毁")
    };
    private static string Reason(ExpeditionPanelSlot slot)=>slot.Option switch
    {
        "relic"=>"没有可选的已解锁遗物","remove-burnout"=>"主牌组中没有焚毁牌","add-extinction"=>"主牌组中没有未附魔的牌",
        _=>slot.Full?"主牌组与备用区已满":"本次没有可发放的次元牌"
    };
    public void Reset(){Clear();identity=option=target=back="";tier=1;page=0;targets=false;}
    private void Fold()=>change=new ExpeditionPanelChange(ExpeditionPanelCommand.Collapse);
    private void Back()
    {
        if(CloseDetail())return;
        if(targets){targets=false;Focus(back);return;}
        Fold();
    }
    public ExpeditionPanelChange Input(ViewAction action)
    {
        change=new ExpeditionPanelChange(ExpeditionPanelCommand.Redraw);
        if(action.Key=="Close")Back();else if(actions.TryGetValue(action.Key,out var run))run();
        return change;
    }
    public ViewComponent RenderMap(ExpeditionPanelState state)
    {
        var s=Layers("Map");
        s.Text("Map/Crown/Floor","第 "+state.Floor+" 层");
        s.Text("Map/Crown/Phase",state.Endless?"无尽阶段":"潜行阶段");
        s.Text("Map/Crown/Gaze",state.Pressure.ToString());s.Text("Map/Crown/Evolution",state.Evolution.ToString());
        bool resume=state.Page is not (ExpeditionPage.Map or ExpeditionPage.Departure);
        s.Visible("Map/Resume",resume);
        if(resume)
        {
            string label=state.Page switch{ExpeditionPage.Opening=>"继续选牌",ExpeditionPage.Shock=>"深渊震荡",
                ExpeditionPage.Milestone=>targets&&identity==state.Decision?"继续选取":"个人奖励",_=>"查看进度"};
            s.Image("Map/Resume/Icon",state.Page==ExpeditionPage.Shock?"Gaze":"Seal");
            s.Text("Map/Resume/Label",label);s.Button("Map/Resume","Resume",label);
        }
        return ViewComponent.PanelWindow(s,new Dictionary<string,CharacterAppearance>());
    }
    public ViewComponent Render(ExpeditionPanelState state)
    {
        if(identity!=state.Decision){Reset();identity=state.Decision;}
        switch(state.Page)
        {
            case ExpeditionPage.Shock:Strategies(state);break;
            case ExpeditionPage.Milestone:Rewards(state);break;
            case ExpeditionPage.Departure:Departure(state);break;
            default:
                Clear();Wait("队伍进度",state.Notice,state.Total>0?"已完成 "+state.Ready+" / "+state.Total+"　·　完成后可前进或撤离":"正在核对在场队员。","收起",Fold);break;
        }
        return Finish();
    }
    private void Slot(ExpeditionPanelState state,int i,string path,bool shock)
    {
        var slot=state.Slots[i];var item=Options[slot.Option];
        sheet.Text(path+"Name",item.Title);
        sheet.Visible(path+"Halo",slot.Selected);sheet.Visible(path+"Selected",slot.Selected);
        sheet.Image(path+"Refresh/Face",slot.Refreshed?"Spent":"Refresh");
        sheet.Visible(path+"Refresh/Label",!slot.Refreshed);sheet.Visible(path+"Refresh/Count",!slot.Refreshed);
        sheet.Text(path+"Refresh/Label","刷新",slot.CanRefresh&&state.CanAct?Gold:Muted);
        sheet.Text(path+"Refresh/Count","1 / 1",slot.CanRefresh&&state.CanAct?Ivory:Muted);
        sheet.Tint(path+"Refresh/Face",slot.CanRefresh||slot.Refreshed?"FFFFFF":"837C90");
        sheet.Visible(path+"Refresh/Spent",slot.Refreshed);
        Button(path+"Refresh","刷新",()=>{
            change=new ExpeditionPanelChange(ExpeditionPanelCommand.Refresh,i);Focus(path+"Choose");
        },state.CanAct&&slot.CanRefresh);
        Button(path+"Choose",item.Title,()=>change=new ExpeditionPanelChange(ExpeditionPanelCommand.Pick,i),
            state.CanAct&&(slot.Selected||slot.Available)&&(!shock||slot.Selected||state.Slots.Count(s=>s.Selected)<state.Required));
        if(shock)
        {
            sheet.Image(path+"Illustration/Art",item.Sprite);
            var size=slot.Option switch{"increase-gaze"=>(240,146),"evolution"=>(190,181),"crack-cards"=>(180,180),_=>(181,181)};
            sheet.Rect(path+"Illustration/Art",width:size.Item1,height:size.Item2);
            sheet.Text(path+"Cost",item.Effect);sheet.Text(path+"Condition",slot.Missing?"本次有人无目标，注视 +1":item.Scope,
                slot.Missing?Warning:"DBB3C3");sheet.Text(path+"Reward",item.Hint);
        }
        else
        {
            sheet.Image(path+"Art",item.Sprite,slot.Available?"FFFFFF":"898895");
            sheet.Text(path+"Effect",item.Effect);sheet.Text(path+"Scope",item.Scope);
            sheet.Text(path+"Hint",slot.Available?item.Hint:Reason(slot),slot.Available?"D4D3DE":Warning);
        }
    }
    private void Strategies(ExpeditionPanelState state)
    {
        Begin("Shock");
        sheet.Text(Shock+"Header/Title","深 渊 震 荡");
        sheet.Text(Shock+"Header/Source","第 "+state.SourceFloor+" 层"+(state.Victory?state.SourceFloor<state.Floor?"首领战后":"战后":"")+
            "　·　"+(state.Host?"为队伍选择":"由房主选择")+" "+state.Required+" 项");
        Button(Shock+"Header/Fold","收起",Fold);
        for(int i=0;i<3;i++)Slot(state,i,Shock+"Slot"+i+"/",true);
        int count=state.Slots.Count(s=>s.Selected);
        sheet.Text(Footer+"Count","已选  "+count+" / "+state.Required);
        sheet.Text(Footer+"GazeNow",state.Pressure.ToString());sheet.Text(Footer+"GazeNext",state.NextPressure.ToString());
        sheet.Text(Footer+"EvolutionNow",state.Evolution.ToString());sheet.Text(Footer+"EvolutionNext",state.NextEvolution.ToString());
        sheet.Text(Footer+"Confirm/Label",state.Host?"确认震荡":"等待房主",state.Host?Gold:Muted);
        sheet.Text(Footer+"Explanation",state.Notice.Length>0?state.Notice:
            (state.Passive>0?"已计入战后注视 +"+state.Passive+"。":"")+"同一策略下多人无目标只增加 1 点注视。每人先付代价，再获收益。");
        Button(Footer+"Confirm","确认震荡",()=>change=new ExpeditionPanelChange(ExpeditionPanelCommand.Confirm),state.CanAct&&count==state.Required);
    }
    private void Rewards(ExpeditionPanelState state)
    {
        var chosen=state.Slots.SingleOrDefault(s=>s.Selected);
        if(option!=(chosen?.Option??""))
        {option=chosen?.Option??"";target="";page=0;tier=1;targets=false;Clear();}
        if(targets&&chosen!=null){PickTarget(state);return;}
        Begin("Milestone","深渊里程碑","第 "+state.SourceFloor+" 层　·　从三项奖励中为自己选择一项");
        Button(Header+"Fold","收起",Fold);
        for(int i=0;i<3;i++)Slot(state,i,Milestone+"Slot"+i+"/",false);
        bool instant=option=="other-dimension-card";
        bool ready=chosen?.Available==true&&(instant||state.Targets.Count>0);
        string label=state.CanSkip?"无奖励退出":instant?"确认领取":option=="relic"?"选择遗物":option==""?"确认奖励":"选择卡牌";
        sheet.Text(Milestone+"Selection",state.CanSkip?"所有奖励均不可用":chosen==null?"尚未选择":"已选「"+Options[option].Title+"」");
        sheet.Text(Milestone+"Confirm/Label",label);
        sheet.Text(Milestone+"Explanation",state.Notice.Length>0?state.Notice:state.CanSkip?"没有可领取或可替换的奖励。退出后本层不再发放。":
            chosen!=null&&!ready?Reason(chosen):"每个卡位可免费刷新一次。确认后，本层奖励归本人所有。",state.CanSkip?Warning:Ivory);
        Button(Milestone+"Confirm",label,()=>{
            if(state.CanSkip||instant)
                change=new ExpeditionPanelChange(state.CanSkip?ExpeditionPanelCommand.Skip:ExpeditionPanelCommand.Confirm);
            else
            {
                targets=true;back=Milestone+"Confirm";
                if(option=="relic"&&state.Targets.All(t=>t.Item.Rarity!=tier))tier=state.Targets.Min(t=>t.Item.Rarity);
                Focus(Page+"Slot0/Choose");
            }
        },state.CanAct&&(state.CanSkip||ready));
    }
    private void Departure(ExpeditionPanelState state)
    {
        Clear();Begin("Departure");
        sheet.Text(Exit+"Stat0/Value","第 "+state.Floor+" 层");
        sheet.Text(Exit+"Stat1/Value",state.Nodes+" / 6");sheet.Text(Exit+"Stat2/Value",((state.Floor-1L)*6+state.Nodes).ToString());
        sheet.Text(Exit+"Reason",state.Host?"所有人已完成本层选择，现在可以撤离。":"仅房主可以确认撤离。");
        sheet.Text(Exit+"Back/Label",state.Host?"取消":"返回地图");sheet.Text(Exit+"Confirm/Label",state.Host?"确认撤离":"等待房主");
        Button(Exit+"Back","取消",Fold);Button(Exit+"Confirm","确认撤离",()=>change=new ExpeditionPanelChange(ExpeditionPanelCommand.Depart),state.Host);
        Focus(Exit+"Back");
    }
}
