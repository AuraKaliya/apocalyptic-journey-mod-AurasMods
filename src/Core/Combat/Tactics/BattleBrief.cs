using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Effects;
using Aura.Core.Hosting;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Tactics;

// Only value snapshots cross the worker boundary. Instance IDs are used for matching, never for display.
internal sealed class BattleBrief
{
    internal readonly Dictionary<string,string[]> Pages=new(StringComparer.Ordinal);
    internal readonly List<string> RelicIds=new();
    internal readonly Dictionary<string,string> Aliases=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string> Positions=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string> Names=new(StringComparer.Ordinal);
    internal string[] Get(string section)=>Pages.TryGetValue(section,out var found)?found:Array.Empty<string>();
    internal BattleEntry[] Events=Array.Empty<BattleEntry>();
    internal bool Busy;
    internal string Read(string section,int page)
    {
        if(!Pages.TryGetValue(section,out var data))return "";
        return data.Length==0?"未观察到该项，不能据此确认不存在。":KnowledgeDirectory.Page(data,page);
    }
    internal static IEnumerable<(string instance,string label)> Statuses(TacticalFrame f)=>
        f.State.Units.Where(u=>u.Active).SelectMany(u=>u.Buffs.Select(b=>
            (u.InstanceId+"/"+b.Id,Unit(f,u.InstanceId)+" · "+(f.Label(b.Id) is {Length:>0} name?name:"未识别状态")+" × "+b.Stacks)));
    internal static string Unit(TacticalFrame f,string? id)
    {
        if(id==f.State.ActorUnitId)return "本人";
        if(id!=null&&f.Brief.Aliases.TryGetValue(id,out var alias))return alias;
        var active=f.State.Units.Where(x=>x.Active).ToArray();
        int i=Array.FindIndex(active,x=>x.InstanceId==id);
        return i<0?"已离场或未知":(active[i].Side==VisibleSide.Enemy?"敌方":"友方")+(i+1);
    }
}

internal sealed class BattleEntry
{
    internal readonly string Instance,Title,Text;
    internal readonly bool Effect;
    internal BattleEntry(string instance,string title,string text,bool effect)
    {Instance=instance;Title=title;Text=text;Effect=effect;}
}

// Encounter-local observation, independent of persistent recording and of the projection seat.
internal sealed class BattleNotes
{
    private readonly Queue<BattleEntry> rows=new();
    private readonly Dictionary<string,(string zone,string name)> previous=new();
    private readonly Dictionary<string,string> aliases=new(StringComparer.Ordinal);
    internal void Identify(TacticalFrame f)
    {
        foreach(var u in f.State.Units)
        {
            if(!aliases.TryGetValue(u.InstanceId,out var alias))
                aliases[u.InstanceId]=alias=u.InstanceId==f.State.ActorUnitId?"本人":
                    (u.Side==VisibleSide.Enemy?"敌方":"友方")+(aliases.Count+1);
            f.Brief.Aliases[u.InstanceId]=alias;
        }
    }
    private int sequence,round=-1,paid,debit,draw;
    private long lost,healed;
    private string last="";
    internal int Sequence=>sequence;
    internal bool Pending=>inFlight.Count>0;
    internal void Retire(string playId){inFlight.Remove(playId);delayed.Remove(playId);}
    private readonly HashSet<string> delayed=new(StringComparer.Ordinal);
    private readonly HashSet<string> inFlight=new(StringComparer.Ordinal);
    internal void Append(string text,string id="",string title="",bool effect=false)
    {
        rows.Enqueue(new BattleEntry(id,title,$"#{++sequence} · 第 {Math.Max(0,round)} 回合 · "+TacticalService.Short(text,300),effect));
        if(rows.Count>512)rows.Dequeue();
    }
    internal void Enter(string id,string name){draw++;Append("入手【"+name+"】",id,name);}
    internal bool Play(CardPlayReceipt receipt,string name,string target)
    {
        if(receipt.Settlement==CardSettlement.Pending)
        {
            bool deferred=receipt.Status==CardPlayStatus.Delayed;
            if(!(deferred?delayed:inFlight).Add(receipt.PlayId))return false;
            paid++;debit+=receipt.ActualDebit;
            Append($"打出【{name}】{target} · 实扣 {receipt.ActualDebit} 魔能"+(deferred?" · 延迟生效":""),receipt.InstanceId,name);
        }
        else
        {
            if(!inFlight.Remove(receipt.PlayId)&&!delayed.Remove(receipt.PlayId))return false;
            Append($"【{name}】"+(receipt.Settlement==CardSettlement.Settled?$"结算完成 · {receipt.EffectSteps.Count} 段":"结果未核实"),receipt.InstanceId,name);
        }
        return true;
    }
    internal void Outcome(CombatSettlement s,TacticalFrame f,string status="")
    {
        if(s.Target.InstanceId==f.State.ActorUnitId){lost+=s.HealthLost;healed+=s.EffectiveHeal;}
        string kind=s.Kind switch
        {
            CombatEffectKind.Damage=>"伤害",CombatEffectKind.Heal=>"治疗",CombatEffectKind.AddBuff=>"施加状态",
            CombatEffectKind.RemoveBuff=>"移除状态",CombatEffectKind.UnitRetired=>"离场",CombatEffectKind.Resurrected=>"复活",_=>"状态变化"
        };
        if(s.Kind is CombatEffectKind.AddBuff or CombatEffectKind.RemoveBuff)kind+="【"+(status==""?"未识别状态":status)+"】";
        kind+=s.Outcome switch
        {
            CombatOutcome.Immune=>"（免疫）",CombatOutcome.Resisted=>"（抵抗）",CombatOutcome.ReviveHeal=>"（复活）",
            CombatOutcome.Unapplied=>"（未生效）",CombatOutcome.Uncertain=>"（未确认）",_=>""
        };
        var actor=s.Source?.Executor?.InstanceId;
        string from=actor==null?"":BattleBrief.Unit(f,actor)+" → ";
        Append($"{from}{BattleBrief.Unit(f,s.Target.InstanceId)} · {kind} · 生命 {s.HealthBefore}→{s.HealthAfter}，护盾 {s.ShieldBefore}→{s.ShieldAfter}"+
            (s.BuffDelta==0?"":$"，层数 {s.BuffBefore}→{s.BuffAfter}"),effect:true);
    }
    internal void Freeze(TacticalFrame f)
    {
        var b=f.Brief;
        if(round!=f.Round){round=f.Round;Append("开始观察本回合");}
        if(b.Positions.Count!=0)
        {
            foreach(var p in b.Positions)
            {
                string name=b.Names[p.Key];
                if(previous.TryGetValue(p.Key,out var old)&&old.zone!=p.Value)
                    Append($"【{name}】{old.zone} → {p.Value}",p.Key,name);
                previous[p.Key]=(p.Value,name);
            }
            foreach(string id in previous.Keys.Except(b.Positions.Keys).ToArray())previous.Remove(id);
        }
        string now=$"本人生命 {f.Actor.Health} · 护盾 {f.Actor.Shield} · 魔能 {f.State.Power} · 手牌 {f.State.Hand.Count}";
        if(last!=now){last=now;Append(now);}
        b.Events=rows.Reverse().ToArray();
        b.Pages["history"]=new[]{sequence>rows.Count?"仅保留最近 512 条，早期记录已截断。":"从本场开始观察时起记录，缺失时段和未观察效果未知。"}
            .Concat(b.Events.Select(r=>r.Text)).ToArray();
        b.Pages["effects"]=b.Events.Where(r=>r.Effect).Select(r=>r.Text).ToArray();
        b.Pages["changes"]=b.Events.Take(12).Select(r=>r.Text).ToArray();
        b.Pages["statistics"]=new[]{$"观察期间本人打出 {paid} 次，实扣 {debit} 魔能，入手 {draw} 次，已见失血 {lost}，有效治疗 {healed}。"};
    }
}

internal sealed partial class TacticalService
{
    private Encounter? Watching(ScopeRef battle)=>current is {} e&&e.Battle.Equals(battle)&&options?.Advisor==true&&
        tools?.HasLocalPlayer==true&&tools.LocalPlayer.Id==profile?e:null;
    private string CardName(string definition)=>simulations.HasNativeSource?
        GameConfigManager.Instance.AllowedRow(DataType.Card,definition)?.Localize("Name")??"未知牌":"未知牌";
    internal void ObserveDraw(ScopeRef battle,OwnerRef owner,string card,string definition,string action)
    {
        if(owner.Id!=profile||Watching(battle) is not {} e)return;
        e.Trace?.Record("hand",e.PlanVersion,new{},new{name=CardName(definition)});
        e.ClearMarks();e.Notes.Enter(card,CardName(definition));nextTick=0;
    }
    internal void ObserveOutcome(CombatSettlement step,CombatHostUnit unit)
    {
        if(Watching(step.Target.Battle) is not {AdvicePlan:{} p} e)return;
        string status="";
        if(step.Kind is CombatEffectKind.AddBuff or CombatEffectKind.RemoveBuff)
        {
            status=p.Frame.Label(step.ActualType);
            if(status==""&&simulations.HasNativeSource)
                status=GameConfigManager.Instance.AllowedRow(DataType.Buff,step.ActualType)?.Localize("Name")??"";
        }
        e.Trace?.Record("effect",e.PlanVersion,new{effect=step.Kind.ToString(),result=step.Outcome.ToString()},new{status,target=BattleBrief.Unit(p.Frame,step.Target.InstanceId),
            step.HealthBefore,step.HealthAfter,step.ShieldBefore,step.ShieldAfter,step.BuffDelta});
        e.ClearMarks();e.Notes.Outcome(step,p.Frame,status);nextTick=0;
    }
    internal void ObservePlay(ScopeRef battle,OwnerRef owner,CardPlayReceipt receipt,string definition,string? target)
    {
        if(owner.Id!=profile||current is not {} e||!e.Battle.Equals(battle))return;
        if(Watching(battle)==null)
        {
            // Do not observe new actions or record their effects while disabled.
            if(receipt.Settlement!=CardSettlement.Pending)e.Notes.Retire(receipt.PlayId);
            return;
        }
        var f=e.AdvicePlan?.Frame;
        string name=f?.State.Hand.FirstOrDefault(x=>x.InstanceId==receipt.InstanceId)?.Name??CardName(definition);
        if(!e.Notes.Play(receipt,name,target==null||f==null?"":" → "+BattleBrief.Unit(f,target)))return;
        e.PilotReceipt(receipt,definition,target);
        e.Trace?.Record("action",e.PlanVersion,new{phase=receipt.Settlement.ToString(),status=receipt.Status.ToString(),
            play=Aura.Foundation.Storage.AtomicFileStore.Key(receipt.PlayId),receipt.ActualDebit},
            new{name,slot=f?.Slot(receipt.InstanceId),target=target==null||f==null?"":BattleBrief.Unit(f,target)});
        e.ClearMarks();e.TrackPlay(receipt,definition,target);
        nextTick=0;
    }
    private void ReadBoard(TacticalFrame f,RoleTable role,CardZoneSnapshot? zones)
    {
        var b=f.Brief;
        string[] Group(IEnumerable<string> cards)=>cards.GroupBy(n=>n,StringComparer.Ordinal).OrderBy(g=>g.Key,StringComparer.Ordinal)
            .Select(g=>g.Key+" × "+g.Count()).ToArray();
        b.Pages["deck"]=Group(role.cardList?.Select(x=>x?.data?.Localize("Name")??"未知牌")??Enumerable.Empty<string>())
            .Select(n=>"冒险装备 · "+n).ToArray();
        if(zones!=null&&zones.Battle.Equals(f.State.Battle)&&zones.Owner.Equals(f.State.Player)&&
            zones.Hand.Select(h=>h.InstanceId).SequenceEqual(f.State.Hand.Select(h=>h.InstanceId)))
        {
            var z=zones;
            foreach(var c in z.Cards)
            {
                b.Positions[c.InstanceId]=c.Zone switch
                {
                    CardZone.DrawPile=>"抽牌堆",CardZone.Hand=>"手牌",CardZone.Discard=>"弃牌堆",CardZone.Removed=>"已移除",
                    CardZone.Resolving=>"结算中",CardZone.QueuedHand=>"等待入手",CardZone.Preemptive=>"先制",_=>"过渡区"
                };
                b.Names[c.InstanceId]=CardName(c.NativeId);
            }
            b.Busy=z.Cards.Any(c=>c.Zone is CardZone.Resolving or CardZone.QueuedHand);
            string[] List(IEnumerable<CombatCardView> cards)=>Group(cards.Select(c=>b.Names[c.InstanceId]));
            b.Pages["deck"]=b.Get("deck").Concat(List(z.BattleDeck).Select(n=>(z.BattleDeckComplete?"本场":"本场部分")+" · "+n)).ToArray();
            b.Pages["draw"]=List(z.DrawPile);
            b.Pages["discard"]=List(z.DiscardPile);
            b.Pages["piles"]=Group(b.Positions.Select(k=>k.Value+" · "+b.Names[k.Key]));
            // Never serialize the native pile order. Only a complete, matching, displayed list can disclose positions.
            var menu=UIManager.Instance?.GetUI<DeckUI>("DeckUI");
            var panel=menu!=null&&menu.isActiveAndEnabled?menu.transform.Find("Window Manager/Windows/抽牌堆/Content/List View Custom/Scroll Area/List"):null;
            if(panel!=null&&panel.gameObject.activeInHierarchy&&FightCardManager.Instance is {} piles)
            {
                var shown=panel.GetComponentsInChildren<DisplayCard>().Select(x=>x.dataConfig).ToArray();
                if(shown.Length!=0&&shown.Length==piles.cardList.Count&&shown.Select((v,i)=>ReferenceEquals(v,piles.cardList[i])).All(v=>v))
                    b.Pages["draw"]=shown.Select((v,i)=>"公开列表第 "+(i+1)+" 位 · "+v.data.Localize("Name")).ToArray();
            }
        }
        else b.Pages["piles"]=new[]{"牌区暂未同步，仅能确认抽牌堆和弃牌堆张数。"};
        var intents=new List<string>();
        foreach(var enemy in f.State.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy))
        {
            if(FightManager.Instance.statuses.TryGetValue(enemy.InstanceId,out var raw)&&raw is StatusManager status&&
                status.actionContent!=null&&status.actionContent.activeInHierarchy&&status.actionObj!=null&&status.actionText!=null)
            {
                for(int i=0;i<Math.Min(status.actionObj.Length,status.actionText.Length);i++)
                {
                    var node=status.actionObj[i];var label=status.actionText[i];
                    if(node==null||!node.activeInHierarchy||label==null||string.IsNullOrWhiteSpace(label.text))continue;
                    string description=VisibleKnowledge.Plain(label.title+" "+label.text,_=>"状态");
                    string target="";
                    if(status.fatherObject is Enemy body&&body.ActionCards!=null&&i<body.ActionCards.Count&&
                        body.ActionCards[i]?.dataConfig?.scriptExecutor?.Object?.FirstOrDefault() is {} aim&&
                        node.transform.Find("LineUI")?.GetComponent<FightLine>() is {show:true,isActiveAndEnabled:true})
                    {
                        target=" → "+BattleBrief.Unit(f,aim.InstanceId);
                        // OtherObj.UpdateText paints DesVal1 on the active icon. A hidden target line grants no attribution.
                        var config=body.ActionCards[i].dataConfig;
                        if(aim.InstanceId==f.State.ActorUnitId&&config.data.GetValueOrDefault("Action","")=="Attack"&&
                            config.data.GetValueOrDefault("UseScript","").Contains("Damage(")&&
                            node.transform.Find("Icon/val")?.GetComponent<TMPro.TMP_Text>() is {isActiveAndEnabled:true} icon&&
                            !string.IsNullOrWhiteSpace(icon.text)&&config.Vars.TryGetValue("DesVal1",out var shown))
                        {
                            int damage=TacticalPlanner.ShownDamage(VisibleKnowledge.Plain(shown,_=>""));
                            if(damage>0)f.Threats[enemy.InstanceId]=(int)Math.Min(int.MaxValue,
                                (long)f.Threats.GetValueOrDefault(enemy.InstanceId)+damage);
                        }
                    }
                    intents.Add(BattleBrief.Unit(f,enemy.InstanceId)+" · "+Short(description,160)+target);
                }
            }
        }
        b.Pages["intents"]=intents.ToArray();
    }
}
