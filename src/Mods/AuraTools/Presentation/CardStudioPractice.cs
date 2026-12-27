using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private static readonly string[] SceneNames={"基础练习","半血与濒死","多名敌人","多名友方","空目标","牌区练习"};
    private PracticeScene? stagedScene;
    private IReadOnlyList<PracticeScene> personalScenes=Array.Empty<PracticeScene>();
    private int actorRow,zone,zoneIndex,choicePage;
    private string newPreset="",practiceSearch="";
    private static PracticeScene DefaultScene(int i)
    {
        var s=new PracticeScene{Name=SceneNames[i]};
        s.Actors.Add(new PracticeActor{Name="使用者",Side=VisibleSide.LocalPlayer,Health=i==1?5:8});
        if(i!=4)s.Actors.Add(new PracticeActor{Name="练习敌人",Side=VisibleSide.Enemy,Health=12,MaxHealth=15,Shield=2});
        else s.Target=-1;
        s.Actors.Add(new PracticeActor{Name="练习伙伴",Side=VisibleSide.Ally,Health=i==1?1:6});
        if(i is 2 or 3)
        {
            bool enemy=i==2;
            s.Actors.Add(new PracticeActor{Name=enemy?"持盾木偶":"持盾伙伴",Health=8,MaxHealth=12,Shield=5,Side=enemy?VisibleSide.Enemy:VisibleSide.Ally});
            s.Actors.Add(new PracticeActor{Name=enemy?"受伤木偶":"受伤伙伴",Health=3,MaxHealth=15,Side=enemy?VisibleSide.Enemy:VisibleSide.Ally});
        }
        return s;
    }
    private static PracticeScene CopyScene(PracticeScene s)=>new()
    {
        Name=s.Name,Target=s.Target,Power=s.Power,MaxPower=s.MaxPower,Hand=new(s.Hand),Deck=new(s.Deck),Discard=new(s.Discard),
        Actors=s.Actors.Select(a=>new PracticeActor{Name=a.Name,Side=a.Side,Health=a.Health,MaxHealth=a.MaxHealth,Shield=a.Shield,Status=new(a.Status)}).ToList()
    };
    private PracticeScene CopySnapshot()
    {
        var src=frozen!.Snapshot;
        var scene=new PracticeScene{Name="战斗练习",Target=-1,Power=src.Power,MaxPower=frozen.MaxPower};
        foreach(var u in src.Units.OrderByDescending(n=>n.InstanceId==src.ActorUnitId))
        {
            int n=scene.Actors.Count;
            if(activeTarget==u.InstanceId)scene.Target=n;
            scene.Actors.Add(new PracticeActor{Name=n==0?"使用者":(u.Side==VisibleSide.Enemy?"练习敌人 ":"练习伙伴 ")+n,
                Side=n==0?VisibleSide.LocalPlayer:u.Side==VisibleSide.Enemy?VisibleSide.Enemy:VisibleSide.Ally,
                Health=Math.Max(0,u.Health),MaxHealth=Math.Max(1,u.MaxHealth),Shield=u.Shield,
                Status=u.Buffs.Where(b=>b.Stacks>0).GroupBy(b=>b.Id).ToDictionary(g=>g.Key,g=>g.Sum(b=>b.Stacks))});
        }
        return scene;
    }
    private Result<Unit> EditPractice(PracticeScene scene)
    {
        var available=Trials.ListPractices();
        personalScenes=available.IsSuccess?available.Value:Array.Empty<PracticeScene>();
        stagedScene=scene;actorRow=0;newPreset=scene.Name;trialPage="Scene";
        return Message(!available.IsSuccess?"无法读取个人预设，原始资料已保留。":scene.Name=="战斗练习"?"复制可见数值和状态。角色已重命名，牌区需自行配置。":"练习预设仅保存在本机，不随卡牌分享。");
    }
    private static string ZoneName(int i)=>i==0?"手牌":i==1?"抽牌堆":"弃牌堆";
    private List<string> ZoneCards(int i)=>i==0?stagedScene!.Hand:i==1?stagedScene!.Deck:stagedScene!.Discard;
    private static ViewComponent InputLine(string key,string label,object value)=>Band("Edit/"+key,"Line",new[]{122,-1},
        Label("Name/"+key,label),BookInput("T/"+key,value.ToString()??"",label));
    private ViewComponent PracticeWindow()
    {
        if(trialPage is "Targets" or "Continue" or "Cards" or "Buffs" or "Order")return TrialCatalog();
        var scene=stagedScene!;var u=scene.Actors[actorRow];
        if(trialPage is "Save" or "Delete")
        {
            bool deleting=trialPage=="Delete";
            return Stack("SaveScene","Dialog",new[]{-1,68,78,80,62,-1},Label("PadAbove",""),Head("PresetConfirm",deleting?"删除个人预设":"覆盖同名预设"),
                Label("Center/PresetName",newPreset),Label("Warn/Preset",deleting?"此操作将删除本机保存的场景，不影响当前练习或卡牌。":"将使用当前角色、状态和牌区覆盖原有预设。"),
                Line("PresetButtons",Command("T/Back","取消"),deleting?GuiControls.Danger("T/DeleteConfirm","确认删除"):GuiControls.Primary("T/Overwrite","确认覆盖")),Label("PadBelow",""));
        }
        var scenes=new List<ViewComponent>();
        foreach(int i in Enumerable.Range(0,SceneNames.Length))scenes.Add(GraphAction("T/Preset/"+i,SceneNames[i],true,scene.Name==SceneNames[i]));
        scenes.Add(GuiControls.Section("SavedScenes","我的预设"));
        for(int i=0;i<personalScenes.Count;i++)scenes.Add(GraphAction("T/Personal/"+i,personalScenes[i].Name,true,scene.Name==personalScenes[i].Name));
        var left=Stack("PracticeScenes","Trial",new[]{37,-1,43,42},Head("SceneList","练习场景"),GuiControls.List("ScenePresets",scenes),
            BookInput("T/PresetName",newPreset,"个人预设名称"),Line("SceneSave",Command("T/Save","保存预设"),Command("T/Delete","删除",personalScenes.Any(p=>p.Name==newPreset))));
        var roles=new List<ViewComponent>();
        foreach(var side in new[]{VisibleSide.LocalPlayer,VisibleSide.Ally,VisibleSide.Enemy})
        {
            for(int i=0;i<scene.Actors.Count;i++)
            {
                var a=scene.Actors[i];if(a.Side!=side)continue;
                roles.Add(Band("ActorLine/"+i,"QueueRow",new[]{-4,-5},GraphAction("T/Actor/"+i,a.Name,true,i==actorRow),
                    Label((scene.Target==i?"New/":"Hint/")+"ActorStat/"+i,a.Health+" / "+a.MaxHealth+"   盾 "+a.Shield+(i==scene.Target?" · 目标":""))));
            }
        }
        var middle=Stack("PracticeRoster","Trial",new[]{37,42,-1,44},Head("Roster","出场角色"),
            Line("CreateUnit",Command("T/AddAlly","添加友方"),Command("T/AddEnemy","添加敌人")),GuiControls.List("Units",roles),
            Line("RemoveUnit",Command("T/MakeTarget",scene.Target==actorRow?"取消目标":"设为目标",actorRow>0),Command("T/RemoveActor","移除角色",actorRow>0)));
        var stats=new List<ViewComponent>();
        int j=0;
        foreach(var buff in u.Status)
        {
            int id=j++;
            stats.Add(Band("PracticeBuff/"+id,"QueueRow",new[]{-1,115,107},Label("BuffName/"+id,ResolveStatus(buff.Key)?.Name??"来源不可用"),
                BookInput("T/Stacks/"+id,buff.Value.ToString(),"层数"),Command("T/RemoveStatus/"+id,"移除")));
        }
        if(stats.Count==0)stats.Add(Hint("NoStatus","尚未设置初始状态。"));
        var info=new List<ViewComponent>{InputLine("ActorName","角色名称",u.Name),Line("Life",
                InputLine("Health","生命",u.Health),InputLine("MaxHealth","生命上限",u.MaxHealth)),
            Line("Armor",InputLine("Shield","护盾",u.Shield),Label("New/Ratio","生命比例    "+(u.Health/(double)Math.Max(1,u.MaxHealth)).ToString("0.#%"))),
            Line("Power",InputLine("Power","本人能量",scene.Power),InputLine("MaxPower","能量上限",scene.MaxPower)),
            Line("PracticeStatus",Head("CurrentStatus","初始状态"),Command("T/Buffs","添加状态")),GuiControls.List("PracticeBuffs",stats),
            Head("Zones","本人牌区")};
        for(int i=0;i<3;i++)
        {
            var cards=ZoneCards(i);
            info.Add(Band("Zone/"+i,"Line",new[]{154,-1,104},Command("T/Zone/"+i,ZoneName(i)),Hint("ZoneCards/"+i,
                cards.Count==0?"暂无卡牌":string.Join("、",cards.Take(3).Select(id=>Inventory().FirstOrDefault(a=>a.LocalId==id)?.Name??"已移除"))),Label("Center/Total/"+i,cards.Count+" 张")));
        }
        info.Add(Hint("PracticeNote","选择牌区可添加已保存作品及调整顺序。初始牌堆由顶到底排列。"));
        info.Add(Line("ApplyScene",Command("T/Back","取消"),GuiControls.Primary("T/Apply","应用场景")));
        return Band("PracticeLayout","Line",new[]{-22,-27,-51},left,middle,
            Stack("PracticeDetails","Trial",new[]{46,46,46,46,42,-1,37,43,43,43,55,47},info.ToArray()));
    }

    private ViewComponent TrialCatalog()
    {
        var rows=new List<ViewComponent>();trialCandidates.Clear();
        bool order=trialPage=="Order",next=trialPage=="Continue",buff=trialPage=="Buffs",targets=trialPage=="Targets";
        string title=order?ZoneName(zone)+" · 调整顺序":buff?"选择初始状态":next?"继续试算":targets?"选择目标":"添加练习卡牌";
        if(order)
        {
            var pile=ZoneCards(zone);zoneIndex=Math.Clamp(zoneIndex,0,Math.Max(0,pile.Count-1));
            for(int i=0;i<pile.Count;i++)
            {
                string caption=Inventory().FirstOrDefault(c=>c.LocalId==pile[i])?.Name??"作品已移除";
                rows.Add(GraphAction("T/Order/"+i,(i+1)+"   "+caption,true,zoneIndex==i));
            }
            if(rows.Count==0)rows.Add(Label("EmptyPile","牌区为空，可添加本机的已保存作品。"));
            var selected=zoneIndex<pile.Count?Stored(pile[zoneIndex]):null;
            return Band("Pile","Line",new[]{-6,-4},Stack("PileList","Sheet",new[]{46,44,-1,46,46},
                Head("Order",title),Hint("Direction",zone==1?"最上方是下一张要抽到的卡牌。":"按当前牌区顺序排列。"),GuiControls.List("PileRows",rows),
                Line("SequenceAction",Command("T/Up","向前移",zoneIndex>0),Command("T/Down","向后移",zoneIndex<pile.Count-1),
                    Command("T/RemoveCard","移除",pile.Count>0)),Line("PileActions",Command("T/Back","返回场景"),GuiControls.Primary("T/Cards","添加卡牌"))),
                Stack("PileFocus","Sheet",new[]{46,-1,53},Head("PileCard","已选卡牌"),selected==null?Label("NoCard","没有选中可读取的卡牌。"):ProofOf("OrderedProof",selected),
                Label("Center/PileIndex",pile.Count>0?"第 "+(zoneIndex+1)+" / "+pile.Count+" 张":"空")));
        }
        if(targets)
        {
            var snapshot=Trial!=null?DisplayedTrial:useSnapshot?frozen?.Snapshot:null;
            var units=snapshot?.Units;
            for(int i=0;i<(units?.Count??practice.Actors.Count);i++)
            {
                var a=units?[i];if(a!=null?a.InstanceId==snapshot!.ActorUnitId:i==0)continue;
                string text=a==null?practice.Actors[i].Name:a.Name;
                int hp=a?.Health??practice.Actors[i].Health;
                rows.Add(GraphAction("T/Target/"+i,text+"    生命 "+hp+"    护盾 "+(a?.Shield??practice.Actors[i].Shield),
                    hp>0&&(a==null||a.SelectableByCard==true&&a.Active),useSnapshot?a?.InstanceId==activeTarget:i==practice.Target));
            }
        }
        else if(buff)
        {
            int count=PrepareStatusPage();
            foreach(var (key,item) in displayedStatuses)
            {
                rows.Add(Band("ExerciseStatus/"+key,"QueueRow",new[]{56,-3,-7},StatusIcon(item,"PracticeIcon/"+key),
                    Command("T/Buff/"+key,item.Name),Hint("PracticeDesc/"+key,SourceLabel(item)+"    "+StatusText(item))));
            }
            if(rows.Count==0)rows.Add(Hint("NoCandidates","当前没有可用候选。"));
            return Stack("SelectionPane","Sheet",new[]{50,46,-1,46,52},Head("Candidates",title+"    ·    "+count+" 项"),
                GuiControls.Search("T/Search",statusQuery,"搜索名称、别名、说明或来源"),
                GuiControls.List("PracticeStates/"+statePage,rows),StatusPager("T/",count),
                Line("ReturnToScene",Command("T/Back","返回"),Label("ChoiceNote","选择状态后可调整层数。")));
        }
        else
        {
            if(next&&Trial!=null)
            {
                rows.Add(GuiControls.Section("NextHand","当前手牌"));
                foreach(var h in Trial.Position.Snapshot.Hand)
                {
                    int i=trialCandidates.Count;trialCandidates.Add(h.InstanceId);
                    rows.Add(GraphAction("T/Play/"+i,h.Name+"    ·    "+h.RequiredPower+" 费",h.Usable));
                }
                rows.Add(GuiControls.Section("NextVault","我的已保存作品"));
            }
            foreach(var card in Inventory().Where(a=>(a.Name+" "+a.Title).IndexOf(practiceSearch,StringComparison.OrdinalIgnoreCase)>=0))
            {
                int i=trialCandidates.Count;trialCandidates.Add(card.LocalId);
                rows.Add(GraphAction("T/Work/"+i,card.Title+"    ·    "+card.Name));
            }
        }
        if(rows.Count==0)rows.Add(Hint("NoCandidates","当前没有可用候选。"));
        return Stack("SelectionPane","Sheet",new[]{50,46,-1,52},Head("Candidates",title),targets?Hint("TargetHint","目标需要处于可选状态。"):
            GuiControls.Search("T/Search",practiceSearch,"搜索已保存作品"),GuiControls.List("CandidateRows",rows),
            Line("ReturnToScene",Command("T/Back","返回"),next?Command("T/Targets","调整目标"):Label("ChoiceNote","仅影响当前试算。")));
    }
}
