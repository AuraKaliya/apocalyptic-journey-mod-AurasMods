using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService
{
    private sealed class Connection
    {
        internal Investigation? Research;
        internal AgentChannel? Channel;
        internal Task<AgentChannel.Answer>? Pending;
        internal string Stamp="",Model="";
        internal bool Comment,Deep,Guidance;
        internal long Started,FirstText;
        internal int RequestId;
        internal DecisionJournal? Recording;
        internal long PlanVersion;
        internal readonly AgentChannel.UsageLedger Usage=new();
        internal string Question="";
        internal void Reset(bool changed=false)
        {
            if(Pending!=null)Recording?.Record(changed?"stale":"cancel",PlanVersion,new{},request:RequestId);
            Recording=null;Channel?.Close(changed);Channel=null;Guidance=false;Research=null;Pending=null;Stamp=Model=Question="";Comment=false;
        }
    }
    private sealed partial class Encounter:IDisposable
    {
        internal readonly ScopeRef Battle;
        internal TacticalPlan Temporary=new(){Name="本场临时"},AutoTemporary=new(){Name="本场临时"};
        internal readonly Connection Advice=new(),Auto=new();
        internal readonly Dictionary<string,(string target,string title,long expires)> Signals=new();
        internal int ManualCount,AutoCount,RoundCount;
        internal string Round="",Projection="",LastState="";
        internal long IntentVersion;
        internal TacticalPlanner? AdvicePlan;
        internal readonly Queue<string> Observations=new();
        internal bool Deep,LocalOnce;
        internal readonly Queue<(string id,string definition,string target,int cost)> Plan=new();
        internal Encounter(ScopeRef battle){Battle=battle;}
        internal void InvalidateAdvice()
        {StopPilot("计划设置已变化，已交还操作。");EndDeck();IntentVersion++;DropRoute();Strategy="";Observations.Clear();Advice.Reset();LastState=Alert=NoticeStamp="";AdvicePlan=null;}
        internal void InvalidateProjection()
        {
            // A cancelled, possibly billed request must not be sent again on the next host tick.
            LocalOnce|=Auto.Pending!=null;Auto.Reset();Plan.Clear();Projection="";
        }
        public void Dispose(){EndDeck();InvalidateAdvice();InvalidateProjection();Trace?.Dispose();}
    }
    internal Func<ScopeRef,int> CurrentRound=_=>0;
    internal void ObserveSignal(ScopeRef battle,string sender,string target,string title)
    {
        if(Settings()?.Advisor!=true&&projection?.Projection!=true||title.Length>64)return;
        Scene(battle).Signals[sender]=(target,title,System.Diagnostics.Stopwatch.GetTimestamp()+4L*System.Diagnostics.Stopwatch.Frequency);
    }
    private static void IncludeSignals(Encounter e,TacticalFrame f)
    {
        var units=f.State.Units.Where(u=>u.Active).ToArray();
        string Label(VisibleUnit u)=>u==f.Actor?"自己":BattleBrief.Unit(f,u.InstanceId);
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        var signals=new List<string>();
        foreach(var pair in e.Signals)
        {
            if(pair.Value.expires<=now)continue;
            var from=units.FirstOrDefault(u=>u.InstanceId==pair.Key&&u.Side!=VisibleSide.Enemy);
            var to=units.FirstOrDefault(u=>u.InstanceId==pair.Value.target);
            if(from!=null&&to!=null)signals.Add(Label(from)+" · "+pair.Value.title+" → "+Label(to));
        }
        f.Signals=signals.ToArray();
    }
    internal bool Active(string owner)
    {
        if(tools?.HasLocalPlayer!=true||owner!=tools.LocalPlayer.Id||!Knowledge.HasProjection)return false;
        Settings();return projection?.Projection==true;
    }
    private static string Stamp(TacticalFrame frame,int bookRevision)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new
    {
        frame.State.Revision.Value,frame.State.ActorUnitId,frame.Career,frame.Clock,Skills=frame.Skills.Select(p=>new{p.Key,p.Value.Name,p.Value.Text,p.Value.Gate,p.Value.PlayerIds,p.Value.Power,p.Value.BaseDamage,p.Value.Recovery,p.Value.Draw,p.Value.SearchDraw,p.Value.Targeted}),frame.State.DrawCount,frame.Round,bookRevision,
        Zones=frame.Brief.Positions.OrderBy(x=>x.Key,StringComparer.Ordinal),frame.Brief.RelicIds,
        frame.Brief.Pages,frame.Threats,frame.Brief.Busy,frame.State.Power,frame.State.CanPlay,frame.State.Units,frame.State.Hand,frame.DeckSize,frame.Relics,frame.Tags,frame.Numbers,frame.Enchanted,frame.Signals,frame.Affected,frame.LastOutcome
    }));
    private void Enrich(TacticalFrame f)
    {
        var rules=(BattleRules)f.State.Boundary;
        foreach(var card in f.State.Hand)
        {
            var fact=Knowledge.Lookup(card.DefinitionId);
            if(fact!=null)f.Facts[card.DefinitionId]=fact;
        }
        foreach(var skill in Knowledge.Skills(f.Career))f.Facts[skill.Definition]=skill;
        string Name(string id,DataType type)=>Knowledge.Lookup(id)?.Title??
            (simulations.HasNativeSource?GameConfigManager.Instance.AllowedRow(type,id)?.Localize("Name"):null)??"";
        if(f.Career.Length>0&&f.CareerName.Length==0)f.CareerName=Name(f.Career,DataType.Career);
        foreach(var id in f.State.Units.SelectMany(u=>u.Buffs).Select(b=>b.Id).Distinct())f.Labels[id]=Name(id,DataType.Buff);
        foreach(var id in f.Clock.Keys.Concat(new[]{f.Previous}).Where(x=>x.Length>0))f.Labels[id]=Name(id,DataType.Card);
        foreach(var entry in f.Skills)f.Labels[entry.Key]=entry.Value.Name;
        f.Entries.Clear();
        foreach(var card in f.State.Hand)f.Objects.Add("Card:"+card.DefinitionId);
        if(f.Career!="")f.Objects.Add("Career:"+f.Career);
        ReadVisibleKnowledge(f);
        foreach(var card in f.State.Hand)
        {
            var rule=rules.Cards[card.InstanceId];
            var picker=NativeHandEffect(rule.Script);
            if(picker!=TacticalEffect.None&&rule.Repeats==1)
            {
                f.Pickers[card.InstanceId]=picker;
                if(MaySkipHandPick(rule.Script))f.Skippable.Add(card.InstanceId);
            }
            if(card.Target==SimulationTarget.Selected&&simulations.HasNativeSource&&
               (!f.Purpose.TryGetValue(card.InstanceId,out var existing)||existing==AutoTargetUse.Ordered))
            {
                var purpose=TacticalPlanner.SelectedPurpose(rule.Forecast?.Effects??rule.Effects,Careers.CareerRuleService.Polarity);
                if(purpose!=AutoTargetUse.Ordered)f.Purpose[card.InstanceId]=purpose;
            }
            if(rule.Gap==null&&rule.Effects.Length>0)
            {
                bool Included(VisibleUnit unit,SimEffect e)=>e.Group switch
                {
                    SimGroup.All=>true,SimGroup.Enemies=>unit.Side==VisibleSide.Enemy,SimGroup.Allies=>unit.Side!=VisibleSide.Enemy,
                    SimGroup.Others=>unit!=f.Actor,SimGroup.OtherAllies=>unit.Side!=VisibleSide.Enemy&&unit!=f.Actor,
                    _=>e.Target==SimulationTarget.RandomEnemy&&unit.Side==VisibleSide.Enemy
                };
                var active=f.State.Units.Where(u=>u.Active&&rule.Effects.Any(e=>Included(u,e))).Select(u=>u.InstanceId).ToArray();
                if(active.Length>0)f.Affected[card.InstanceId]=active;
                continue;
            }
            var extra=rule.Affected;
            if(!f.Facts.ContainsKey(card.DefinitionId)&&rule.Script.Trim()=="CS.Aura.Core.Combat.Careers.CareerScriptBridge.Use(self);")
                extra|=ExtraTargets.All;
            if(f.Facts.TryGetValue(card.DefinitionId,out var support)&&support.Effects.HasFlag(TacticalEffect.MayBurnAllies))
                extra|=ExtraTargets.Friends;
            if(f.Facts.TryGetValue(card.DefinitionId,out var fact)&&fact.Effects.HasFlag(TacticalEffect.AllEnemies)||
               card.Target==SimulationTarget.RandomEnemy&&extra==ExtraTargets.None)extra|=ExtraTargets.Enemies;
            if(extra!=ExtraTargets.None)
            {
                var seen=f.Affected.TryGetValue(card.InstanceId,out var prior)?prior:Array.Empty<string>();
                f.Affected[card.InstanceId]=seen.Union(f.State.Units.Where(u=>u.Active&&
                    (extra&(u.Side==VisibleSide.Enemy?ExtraTargets.Enemies:ExtraTargets.Friends))!=0).Select(u=>u.InstanceId)).ToArray();
            }
        }
    }
    private TacticalPlanner Planner(TacticalFrame f,TacticalPlan plan,TacticalPlan temporary,IEnumerable<AutoCandidate> actions,int depth)
    {
        var rules=plan.Rules.Concat(temporary.Rules).Where(r=>r.Career.Length==0||f.IsCareer(r.Career)).ToArray();
        foreach(var a in actions)
        {
            if(!f.Facts.TryGetValue(a.Definition,out var info))continue;
            if(info.Effects.HasFlag(TacticalEffect.IgniteAllies))
                f.Affected[a.Id]=f.State.Units.Where(u=>u.Active).Select(u=>u.InstanceId).ToArray();
            else if(info.Effects.HasFlag(TacticalEffect.AllySupport))
                f.Affected[a.Id]=f.State.Units.Where(u=>u.Active&&u.Side!=VisibleSide.Enemy).Select(u=>u.InstanceId).ToArray();
            else if(a.Kind==AutoActionKind.UseSkill&&info.Effects.HasFlag(TacticalEffect.AllEnemies))
                f.Affected[a.Id]=f.State.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy).Select(u=>u.InstanceId).ToArray();
        }
        var p=new TacticalPlanner(f,rules);p.Plan(actions,depth);return p;
    }
    private Result<TacticalPlanner> Self(ISimulationApi api,Encounter e,bool deep)
    {
        long started=NowMs();
        CardZoneSnapshot? zones=null;
        var snapshot=SimulationService.CaptureWithZones(api,e.Battle,scopes.LocalPlayer,z=>zones=z);
        if(!snapshot.IsSuccess)return Result<TacticalPlanner>.Failure(snapshot.Error);
        var f=new TacticalFrame{State=snapshot.Value,Round=CurrentRound(e.Battle)};
        e.Notes.Identify(f);
        if(simulations.HasNativeSource){ReadPersonal(f,zones);AttachPickers(e);}
        ReadSkillBar?.Invoke(f);
        IncludeSignals(e,f);
        string stamp=Stamp(f,Knowledge.Revision)+"/"+e.IntentVersion+"/"+e.Notes.Sequence;
        if(e.LastState==stamp&&e.AdvicePlan!=null&&e.Deep==deep)
            return Result<TacticalPlanner>.Success(e.AdvicePlan);
        if(e.LastState!=stamp)
        {
            if(e.Advice.Pending!=null)e.Stale("战局已变化，上一份分析已取消。");
            else e.Advice.Research=null;
        }
        Enrich(f);
        var actions=f.State.Hand.Where(c=>c.Usable).Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.PlayCard,c.DefinitionId,c.ChargedPower)).ToList();
        SkillActions(f,actions);
        if(!f.UnknownEligibility)actions.Add(new AutoCandidate("end",AutoActionKind.EndTurn,""));
        if(e.Applied!=null&&!e.Applied.Applies(f))e.Applied=null;
        f.Preference=e.Applied;
        var planner=Planner(f,options!.Plans[options.AdvicePlan],e.Temporary,actions,deep?3:1);
        if(e.LastState!=stamp)
        {
            e.Notes.Freeze(f);
            stamp=stamp.Substring(0,stamp.LastIndexOf('/')+1)+e.Notes.Sequence;
            e.RefreshRoute(planner);
            e.FirstPlanMs=NowMs()-started;
            string reading=Short(Summary(f),900);
            if(e.Observations.LastOrDefault()!=reading)e.Observations.Enqueue(reading);
            while(e.Observations.Count>6)e.Observations.Dequeue();
        }
        else e.Notes.Freeze(f);
        e.Deep=deep;e.LastState=stamp;e.AdvicePlan=planner;
        return Result<TacticalPlanner>.Success(planner);
    }
    private void ReadPersonal(TacticalFrame f,CardZoneSnapshot? zones)
    {
        var role=RoleTable.Instance;
        if(role==null||role.Id!=f.State.ActorUnitId)return;
        f.Career=role.Career?.data?.GetValueOrDefault("Id","")??"";
        f.DeckSize=role.cardList?.Count??-1;
        ReadBoard(f,role,zones);
        if(role.relicList!=null)foreach(var item in role.relicList)
        {
            if(item?.data==null)continue;
            string name=item.data.Localize("Name");
            if(string.IsNullOrWhiteSpace(name))continue;
            string description=item.data.ContainsKey("Description")?VisibleKnowledge.Plain(item.data.Localize("Description"),_=>"状态",null):"";
            var values=VisibleKnowledge.Numbers(k=>item.Vars.GetValueOrDefault(k,""));
            var visible=string.Join("、",values.Where(n=>!string.IsNullOrEmpty(n)));
            if(visible.Length!=0)name+="（牌面 "+visible+"）";
            var text="遗物 · "+name+"\n"+(description.Length==0?"当前已装备，具体效果待核对。":description);
            f.Brief.RelicIds.Add(item.data.GetValueOrDefault("Id",""));
            f.Relics.Add(text);TrackEntry(f,text,DataType.Relic,item.data.GetValueOrDefault("Id",""));
        }
        var hand=Witch.UI.Window.FightUI.cardItemList.Where(c=>c!=null&&c.dataConfig!=null).ToArray();
        for(int i=0;i<hand.Length&&i<f.State.Hand.Count;i++)
            if(CardIdentity?.Invoke(hand[i])==f.State.Hand[i].InstanceId&&hand[i].dataConfig.data["Id"]==f.State.Hand[i].DefinitionId)
            {
                string id=f.State.Hand[i].InstanceId;
                f.Tags[id]=hand[i].Tags.ToArray();
                if(f.Tags[id].Contains("Froze"))f.Unselectable.Add(id);
                if(hand[i].enchScriptExecutor!=null)f.Enchanted.Add(id);
                f.Numbers[id]=VisibleKnowledge.Numbers(key=>hand[i].dataConfig.Vars.GetValueOrDefault(key,""));
            }
    }
    private string[] Notes(TacticalFrame f,bool automatic=false,KnowledgeDirectory? granted=null)
    {
        var books=granted?.Books??Shelf().Where(v=>v.Allows(automatic?null:options)).ToArray();
        var approved=new HashSet<string>(books.Where(v=>v.Data.Id=="Rules").Select(v=>v.Provider));
        bool game=approved.Contains("Game");
        var entries=new List<string>{"游戏基础 · 战斗\n行动者以实牌、实付费用和当前目标为准。未观察到的随机结果、死亡和复活不能保证。"};
        if(!game)entries.Clear();
        entries.AddRange(f.Entries.Concat(f.Relics).Where(row=>
            f.Providers.TryGetValue(row,out var owner)&&approved.Contains(owner)));
        if(game&&f.State.Hand.Any(c=>c.ChargedPower!=c.RequiredPower))
            entries.Add("游戏基础 · 费用门槛\n先检查当前魔能是否同时满足门槛与实扣，再扣除实付费用，最后结算回能。");
        if(game&&f.State.Hand.Any(c=>c.Target==SimulationTarget.RandomEnemy))
            entries.Add("游戏基础 · 随机选择\n同一次选取后的连续攻击沿用该目标。再次随机选取时可能换人。试算展示的是假设分支。");
        string notes=automatic?projection!.Notes:"";
        if(notes.Trim().Length>0)entries.Add("个人经验 · 仅供参考\n"+notes);
        return entries.ToArray();
    }
    private Result<TacticalReport> Inspect(ISimulationApi api,ScopeRef battle,bool deep)
    {
        var e=Scene(battle);
        var result=observed!=null&&observed.Frame.State.Battle.Equals(battle)&&e.Deep==deep&&ReferenceEquals(e.AdvicePlan,observed)
            ?Result<TacticalPlanner>.Success(observed):Self(api,e,deep);
        if(!result.IsSuccess)return Result<TacticalReport>.Failure(result.Error);
        var p=result.Value;var cfg=options!;
        var first=e.Ready?e.Route.FirstOrDefault()?.Move:null;
        var lines=e.Thread.Copy(e.LastState,e.PlanVersion);
        var usage=e.Advice.Usage.Read();
        string hint=!p.Frame.State.CanPlay?"当前不可行动。":!e.Ready?"等待本次行动结算。":
            first==null?p.NoChoice:p.Advice(first);
        if(first!=null&&p.Frame.UnknownEligibility)hint+="\n部分行动的使用条件待核实。";
        if(first!=null&&e.Route.Length>1)
            hint+="\n接着  "+string.Join("  →  ",e.Route.Skip(1).Take(2).Select(x=>x.Move.Name))+(e.Route.Length>3?"  …":"");
        return Result<TacticalReport>.Success(new TacticalReport
        {
            Conversation=lines,References=References(p.Frame),StateKey=e.LastState,
            IntentOffer=e.Offered?.Caption??"",AppliedIntent=e.Applied?.Describe(p.Frame)??"",
            Piloting=e.Piloting,PilotStatus=e.PilotStatus,TraceStatus=e.Diagnostics,Risk=p.Risk(),Strategy=e.LocalStrategy(p),RouteOrigin=e.Origin,PlanVersion=e.PlanVersion,
            Comparison=e.Ready?e.Comparison:null,Comparing=e.Comparing,
            Candidates=e.Ready&&e.Route.Length!=0?p.ListOptions(e.Route,e.Clue,e.OptionOwner,e.Suggested):Array.Empty<TacticalOption>(),
            ChangeReason=e.Ready?e.ChangeReason:"",
            Route=e.Ready?e.Route.Select(x=>x.Display(p)).ToArray():Array.Empty<TacticalStep>(),
            Recent=p.Frame.Brief.Get("changes").Take(8).ToArray(),
            Performance=(e.Ready?$"采样与首步 {e.FirstPlanMs} ms · ":"")+(e.SearchMs<0?"":$"续算至可用 {e.SearchMs} ms · ")+
                (e.Timing==""?"":e.Timing+" · ")+"沿用计划 "+e.Reused+" 次",
            PartialText=e.Advice.Pending!=null&&e.Advice.Research?.Partial is {Length:>0} chunk?PartialAnswer(chunk):"",
            Objective=journal!.Objective,Journey=journal.Facts,Muted=e.Muted,
            Alert=!e.Muted&&cfg.Chatter!=TacticalChatter.Passive&&e.PromptStamp==e.LastState&&NowMs()<e.AlertUntil?e.Alert:"",
            Hint=hint,
            Alternatives=e.Ready?p.Alternatives(e.Route.FirstOrDefault()).Concat(p.Blocked).Select(m=>p.Describe(m)).ToArray():Array.Empty<string>(),
            Forecasts=deep&&e.Ready?new[]{p.ForecastRoute(e.Route,out _,out _)}:Array.Empty<string>(),
            Knowledge=Notes(p.Frame),Messages=lines.Select(l=>(l.Outdated?"局面已变 · ":"")+(l.Player?"你 · ":"战术顾问 · ")+l.Text+(l.Readings.Count==0?"":"\n"+string.Join("　",l.Readings.Select(x=>$"{x.Name} {x.Before} → {x.After}")))).ToArray(),
            Preview=Summary(p.Frame)+"\n"+string.Join("\n",new[]{"deck","draw","discard","intents","changes"}.SelectMany(p.Frame.Brief.Get))+"\n"+journal!.Facts+
                "\n本次目标 · "+journal.Objective+"\n个人经验 · "+(cfg.Preference+"\n"+cfg.Notes).Trim(),
            Usage=$"回合分析 {e.Calls}/{cfg.BattleLimit} · 本场咨询 {e.ManualCount}/{cfg.ManualLimit} · 主动提醒 {e.Prompts}/{cfg.PromptLimit} · 已回报 {usage.Used} 词元 · 出站 {usage.Sent} 次 · 用量未确认 {usage.Unknown} 次",
            Activity=e.Advice.Pending!=null?e.Advice.Research?.Activity??"":"",
            Pending=e.Advice.Pending!=null,Automatic=e.Advice.Pending!=null&&(e.Advice.Comment||e.Advice.Guidance)
        });
    }
    internal static string Summary(TacticalFrame f)
    {
        var rows=new List<string>{"本人"+(f.CareerName.Length>0?" · "+f.CareerName:"")+(f.Round>0?" · 第 "+f.Round+" 回合":"")+" · 魔能 "+f.State.Power};
        foreach(var unit in f.State.Units.Where(u=>u.Active))
        {
            string label=unit==f.Actor?"自己":BattleBrief.Unit(f,unit.InstanceId);
            string buffs=string.Join("、",unit.Buffs.Select(b=>(f.Label(b.Id) is {Length:>0} name?name:"状态")+" × "+b.Stacks));
            rows.Add($"{label} · 生命 {unit.Health}/{unit.MaxHealth} · 护盾 {unit.Shield} "+buffs);
        }
        if(f.DeckSize>=0)rows.Add("当前牌组 "+f.DeckSize+" 张");
        rows.Add($"抽牌堆 {f.State.DrawCount} · 弃牌堆 {f.State.DiscardCount}");
        foreach(var item in f.Relics)rows.Add(item.Split('\n')[0]);
        foreach(var signal in f.Signals)rows.Add("近期战术表情 · "+signal);
        foreach(var c in f.State.Hand)rows.Add(c.Name+" · "+(c.RequiredPower==c.ChargedPower?"费用 "+c.ChargedPower:
            "门槛 "+c.RequiredPower+"，实扣 "+c.ChargedPower)+(c.Usable?"":c.UnavailableReason!=null?" · 资格待核实":" · 暂不可用"));
        foreach(var s in f.Clock.Where(x=>f.Label(x.Key).Length>0))rows.Add("技能 · "+f.Label(s.Key)+" · "+(f.Skills.TryGetValue(s.Key,out var slot)&&slot.Gate!=""?slot.Gate:s.Value<=0?"就绪":"冷却 "+s.Value));
        return string.Join("\n",rows);
    }
    private (string Input,string[] Knowledge,string[] Trials) Payload(Encounter e,TacticalPlanner planner,bool auto,string question,string[]? history,KnowledgeDirectory directory)
    {
        var f=planner.Frame;var state=f.State;var knowledge=Notes(f,auto,directory);
        // No stable unit IDs, player names, private histories of other actors or game objects leave this boundary.
        var bodies=state.Units.Where(u=>u.Active).ToArray();
        string Alias(VisibleUnit? u)=>u==null?"":u==f.Actor?"自己":BattleBrief.Unit(f,u.InstanceId);
        string? Detail(string group,string name)=>knowledge.FirstOrDefault(k=>k.StartsWith(group+" · "+name+" · ",StringComparison.Ordinal))?.Split('\n').Last();
        var overview=f.Brief;
        var brief=new
        {
            本场近期问答仅供参考=history,
            冒险概况=auto?null:new {冒险目标=journal!.Objective,本场打法=e.Applied?.Describe(f),
                冒险事实=journal.Facts,牌组张数=f.DeckSize<0?(int?)null:f.DeckSize},
            视角=auto?"投影":"本人",职业=f.CareerName,回合=f.Round,魔能=state.Power,
            近期公开战术表情仅供参考=f.Signals,
            单位=bodies.Select((u,i)=>new {引用="U"+(i+1),对象=Alias(u),生命=u.Health,上限=u.MaxHealth,护盾=u.Shield,状态=u.Buffs.Select(b=>new{名称=f.Label(b.Id),层数=b.Stacks,效果=Detail("状态",f.Label(b.Id))})}),
            手牌=state.Hand.Select((c,i)=>new{序号=i+1,牌名=c.Name,门槛=c.RequiredPower,实扣=c.ChargedPower,可用=c.UnavailableReason!=null?(bool?)null:c.Usable}),
            抽牌堆张数=state.DrawCount,弃牌堆张数=state.DiscardCount,
            本场资料=auto?null:new {
                可见意图=overview.Get("intents"),遗物=f.Relics.Select(x=>x.Split('\n')[0]),
                牌组概览=overview.Get("deck").Take(18),牌组条目=overview.Get("deck").Length,
                抽牌堆概览=overview.Get("draw").Take(10),弃牌堆概览=overview.Get("discard").Take(10),
                近期事实=overview.Get("changes").Take(5),统计=overview.Get("statistics"),
                当前路线=planner.DescribePath(e.Ready?e.Route:Array.Empty<RouteStep>()),摘要可能截断=true
            },
            技能=f.Clock.Where(x=>f.Label(x.Key).Length>0).Select(x=>new{Title=f.Label(x.Key),冷却=x.Value,
                状态=f.Skills.TryGetValue(x.Key,out var skill)&&skill.Gate!=""?skill.Gate:
                    planner.Choices.Any(a=>a.Action.Kind==AutoActionKind.UseSkill&&a.Action.Definition==x.Key)?"可选":"当前不可选",
                目标=skill?.Targeted==true?"需选择合法目标":"按技能说明",
                说明=Detail("技能",f.Label(x.Key))}),
            候选=planner.Choices.Select((m,n)=>new {编号=n,引用=planner.Alias(m),类别=m.Action.Kind.ToString(),行动=m.ActionTitle,
                手牌序号=m.Action.Kind==AutoActionKind.PlayCard?(int?)f.Slot(m.Action.Id):null,
                目标=Alias(m.Target),费用=m.Action.Kind==AutoActionKind.UseSkill&&f.Skills.TryGetValue(m.Action.Definition,out var slot)?slot.Power:m.Action.Cost,评价=m.Score,判断=m.AgentReasons,试算缺口=m.Gap.Length>0}),
            限制=planner.Blocked.Select(m=>m.Blocked).Distinct(),规则索引=knowledge.Select((x,n)=>new {编号=n,摘要=x.Split('\n')[0]}).Take(48),
            知识库=directory.Catalog().Take(16),知识库总数=directory.Books.Length,当前关联=directory.Highlights(),
            可试算分支数=planner.Forecasts.Count,提问=question
        };
        return (JsonConvert.SerializeObject(brief),knowledge,planner.PrivateTrials.ToArray());
    }
    private Result<Unit> Start(Encounter e,Connection link,TacticalPlanner p,int index,string question,bool automatic,string stamp,bool comment=false,bool guidance=false)
    {
        TacticalSetup config=automatic?projection!:options!;
        if(index<0||index>=config.Models.Count)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先为此功能选择模型。");
        var path=package();if(path==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"本机 Agent 不可用。");
        if(!automatic&&!comment)e.FreezeForConsultation(p);
        var model=config.Models[index];
        string prompt=automatic?Safety+"\n只输出 JSON 数组，按顺序列出候选编号，首项为下一步，至多 6 项。":Prompt(options!,comment);
        var directory=new KnowledgeDirectory(Shelf().Where(v=>v.Allows(automatic?null:options)).ToArray(),p.Frame.Objects);
        string identity=AtomicFileStore.Key(JsonConvert.SerializeObject(new {model,prompt,editions=directory.Books.Select(b=>b.Edition),generation=automatic?Knowledge.Revision:libraryGeneration,source=automatic?TacticalSources.All:options!.Sources}));
        if(link.Model!=identity||comment||link.Comment)link.Reset();
        link.Model=identity;
        // Only a bounded same-service dialogue may cross requests. Never resend a past state or model strategy.
        var history=!automatic&&!comment&&!guidance?e.Thread.Resume(identity):null;
        var body=Payload(e,p,automatic,question,history,directory);
        link.Research=new Investigation(directory,p,body.Knowledge,body.Trials,Summary(p.Frame),
            automatic?Array.Empty<string>():e.Observations.ToArray(),automatic?"":journal!.Objective+" "+journal.Facts,
            comment?12:automatic?24:128,!automatic&&!comment,e.Ready?e.Route:Array.Empty<RouteStep>());
        var message=new {Profile=model,Session=automatic?"projection":comment?"comment":guidance?"guidance":"advice",Keep=false,ObserveRequests=true,
            Speed=automatic?"default":!guidance&&!comment&&e.Deep?"deep":"quick",
            Instructions=prompt,body.Input,Investigate=true};
        link.Channel??=new AgentChannel(path,model.KeyVariable);
        link.Stamp=stamp;link.Comment=comment;link.Question=question;link.Deep=e.Deep;link.Guidance=guidance;
        var inquiry=link.Research;
        var recording=link.Recording=automatic?null:e.Trace;
        int request=link.RequestId=automatic?0:++e.Requests;
        long plan=e.PlanVersion;
        recording?.Record("inquiry",plan,new{message.Session,message.Speed,model.Tools,model.Tokens,model.InputTokens,
            promptVersion=AtomicFileStore.Key(prompt),sources=directory.Books.Select(b=>b.Edition).ToArray(),inputChars=body.Input.Length},
            new{model.Model,prompt,input=body.Input},request);
        int call=0;
        string Read(string tool,JObject args)
        {
            string value=inquiry.Read(tool,args);
            recording?.Record("tool",plan,new{call=++call,tool,chars=value.Length,inquiry.FinalOnly},new{args,value},request);
            return value;
        }
        link.Started=NowMs();link.FirstText=0;link.PlanVersion=e.PlanVersion;
        link.Pending=link.Channel.Run(JsonConvert.SerializeObject(message),automatic?Math.Min(model.Seconds,projection!.AutoSeconds):model.Seconds+1,Read,
            part=>{if(ReferenceEquals(link.Research,inquiry))System.Threading.Interlocked.CompareExchange(ref link.FirstText,NowMs()-link.Started,0);inquiry.Delta(part);},
            ()=>inquiry.FinalOnly,link.Usage);
        return Result<Unit>.Success(Unit.Value);
    }

    private Result<Unit> Ask(ISimulationApi api,ScopeRef battle,string text,bool deep,string stateKey)
    {
        var e=Scene(battle);
        if(!options!.Advisor||string.IsNullOrWhiteSpace(text)||text.Length>1200)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请启用顾问并输入 1 至 1200 字的问题。");
        if(e.Advice.Pending!=null&&!e.Advice.Comment&&!e.Advice.Guidance||e.ManualCount>=options.ManualLimit)return Result<Unit>.Failure(CoreErrorCode.Conflict,"正在分析或已达到本场咨询上限。");
        var result=Self(api,e,deep);if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        if(stateKey!=""&&stateKey!=e.LastState)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"局面已变，请核对引用后再发。");
        if(e.Settling)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请等本次行动结算后再咨询。");
        int model=deep?options.DeepModel:options.AdviceModel;
        if(model<0||model>=options.Models.Count)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先为此功能选择模型。");
        if(e.Advice.Pending!=null)e.CancelAdvice();
        var ok=Start(e,e.Advice,result.Value,model,text,false,e.LastState);
        if(ok.IsSuccess)
        {
            e.Asked(text);e.ManualCount++;
            // A direct text answer, a failed response, or a model without tools still consumes the manual attempt.
            if(e.Ready)e.RememberGuidance(result.Value.Frame);
        }
        return ok;
    }
    private static long NowMs()=>(long)(System.Diagnostics.Stopwatch.GetTimestamp()*(1000.0/System.Diagnostics.Stopwatch.Frequency));
    // Reuse only within the synchronous read-only notification. Mutations always recapture.
    private TacticalPlanner? observed;
    private sealed partial class Encounter
    {
        internal TacticalPlanner? Notified;
        internal TacticalLine? LastLine;
        internal TacticalComparison? LastComparison;
        internal string LastPilot="",LastTrace="";
        internal long LastVersion,LastDuration;
        internal int LastUsage;
        internal bool LastMute,LastAlert,LastComparing,LastReady,WasPending;
        internal bool Changed(TacticalPlanner? plan,bool pending)
        {
            var line=Thread.Entries.LastOrDefault().Line;
            bool alert=AlertUntil>NowMs(),ready=Ready;
            var usage=Advice.Usage.Revision;
            bool send=plan==null||pending||WasPending||usage!=LastUsage||plan!=Notified||LastVersion!=PlanVersion||LastLine!=line||
                LastMute!=Muted||LastAlert!=alert||LastComparing!=Comparing||LastComparison!=Comparison||
                LastDuration!=SearchMs||LastReady!=ready||LastPilot!=PilotStatus||LastTrace!=Diagnostics;
            LastPilot=PilotStatus;LastTrace=Diagnostics;
            LastUsage=usage;Notified=plan;LastVersion=PlanVersion;LastLine=line;LastMute=Muted;LastAlert=alert;
            LastComparing=Comparing;LastComparison=Comparison;LastDuration=SearchMs;LastReady=ready;WasPending=pending;
            return send;
        }
    }
    private long nextTick;
    internal void Tick()
    {
        FinishProbe();
        var e=current;if(e==null)return;
        if(!scopes.ProfileReady||profile!=scopes.LocalPlayer.Id||tools?.IsActive!=true){Reset();return;}
        if(e.Deck!=null)RefreshDeck(e);
        if(e.Piloting)
        {
            try{Pilot(e);}
            catch(Exception ex)
            {
                e.StopPilot("代理中断，请核对战场。");
                e.Trace?.Record("pilot-error",e.PlanVersion,new{error=ex.GetType().Name});
            }
            if(!ReferenceEquals(e,current))return;
        }
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        // A completed local search or validated tool proposal should not wait for the next sampling interval.
        if(now<nextTick&&e.Advice.Pending?.IsCompleted!=true&&
            (!e.UpgradeReady||simulations.HasNativeSource&&!Aura.Core.Presentation.UnityViewHost.AllowsGuidance()))return;
        nextTick=now+System.Diagnostics.Stopwatch.Frequency/(e.Advice.Pending!=null||e.Searching?15:7);
        TacticalPlanner? sampled=null;
        var link=e.Advice;
        if(link.Pending is {IsCompleted:false}||link.Pending==null&&options?.Advisor==true&&e.AdvicePlan!=null)
        {
            var refresh=Self(local!,e,e.Deep);
            if(refresh.IsSuccess)sampled=refresh.Value;
            else {e.DropRoute();e.LastState="";if(link.Pending!=null)e.Stale("战况不可用，已停止分析。");}
        }
        if(link.Pending is {IsCompleted:true} task)
        {
            var answer=task.GetAwaiter().GetResult();link.Pending=null;
            link.Recording?.Record("response",link.PlanVersion,new{answer.Calls,answer.Requests,answer.Used,
                success=answer.Error.Length==0,elapsedMs=NowMs()-link.Started,firstMs=link.FirstText==0?-1:link.FirstText,
                proposal=link.Research?.Proposal!=null},new{answer.Text,answer.Error},link.RequestId);
            e.Timing=(link.FirstText==0?"":$"首段 {link.FirstText} ms · ")+$"完成 {NowMs()-link.Started} ms · 请求 {answer.Requests} 次 · 查阅 {answer.Calls} 次";
            var state=Self(local!,e,e.Deep);
            if(state.IsSuccess)sampled=state.Value;
            link.Recording?.Record("review",link.PlanVersion,new{accepted=state.IsSuccess&&e.LastState==link.Stamp&&
                (link.Comment||e.PlanVersion==link.PlanVersion)&&answer.Error.Length==0,liveVersion=e.PlanVersion},request:link.RequestId);
            if(!state.IsSuccess||e.LastState!=link.Stamp)e.Stale("局面已变化，已丢弃旧回复。");
            else if(!link.Comment&&e.PlanVersion!=link.PlanVersion)e.Stale("计划已更新，上一份分析已失效。");
            else if(answer.Error.Length>0)
            {
                if(!link.Comment&&answer.Error.Contains("上下文"))e.Thread.DropContext();
                e.Add(answer.Error);link.Reset();
                if(e.LastState=="")
                {
                    var fallback=Self(local!,e,e.Deep);
                    sampled=fallback.IsSuccess?fallback.Value:null;
                }
            }
            else
            {
                string detail="";BattlePreference? preference=null;
                var text=FormatAnswer(answer.Text,link.Deep,link.Comment||link.Guidance,state.Value.Frame,out detail,out preference,out bool usable);
                link.Recording?.Record("format",link.PlanVersion,new{usable,visible=text.Length,expanded=detail.Length},request:link.RequestId);
                if(!link.Comment&&e.Ready){e.PlanRequest=link.RequestId;e.Offered=link.Guidance?null:preference;}
                if(!link.Comment&&usable&&link.Research?.Proposal is {} proposal)
                    e.CompleteStrategy(state.Value,proposal);
                if(!link.Comment&&detail!="")detail="\n"+detail;
                e.Answer(text,(link.Comment?"主动提醒 · 模型补充":"模型分析 · 出牌以本地计划为准")+detail+(link.Research?.Evidence??""),link.Comment||link.Guidance?"":link.Question,link.Deep,fromModel:true,version:link.Comment?0:link.PlanVersion);
                if(!link.Comment&&!link.Guidance)e.Thread.Remember(link.Model,link.Question,text);
                link.Research=null;
                if(link.Comment){e.PromptStamp=e.LastState;e.Alert=PlainReply(text,90);e.AlertUntil=NowMs()+8000;link.Reset();}
            }
        }
        if(sampled!=null)
        {
            if(!simulations.HasNativeSource||Aura.Core.Presentation.UnityViewHost.AllowsGuidance())
            {e.Improve(sampled);Guide(e,sampled,NowMs());}
        }
        if(options?.Advisor==true&&!e.Muted&&options.Chatter!=TacticalChatter.Passive&&e.AdvicePlan!=null)
        {
            if(sampled==null){var read=Self(local!,e,e.Deep);if(read.IsSuccess)sampled=read.Value;}
            if(sampled!=null)Notify(e,sampled,NowMs());
        }
        if(sampled!=null)SyncMarks(e);else e.ClearMarks();
        if(!e.Changed(sampled,link.Pending!=null))return;
        observed=sampled;
        try{changed?.Invoke();}
        finally{observed=null;}
    }
}
