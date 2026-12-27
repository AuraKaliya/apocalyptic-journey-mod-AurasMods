using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;
using static Aura.Core.Api.Combat.TacticalEffect;

namespace Aura.Core.Combat.Tactics;

internal sealed class TacticalFrame
{
    internal BattlePreference? Preference;
    internal readonly Dictionary<string,TacticalEffect> Pickers=new();
    internal readonly HashSet<string> Skippable=new();
    internal string Career="",CareerName="",Previous="";
    internal readonly Dictionary<string,string> Labels=new(StringComparer.Ordinal);
    internal string Label(string id)=>Labels.TryGetValue(id,out var label)?label:Facts.TryGetValue(id,out var fact)?fact.Title:"";
    internal bool IsCareer(string key)=>key==Career||key.Length>0&&key==CareerName;
    internal int Count(VisibleUnit unit,string key)=>unit.Buffs.Where(b=>b.Id==key||Label(b.Id)==key).Select(b=>b.Stacks).DefaultIfEmpty(0).Max();
    internal int Round,DeckSize=-1;
    internal readonly BattleBrief Brief=new();
    internal AutoOutcome? LastOutcome;
    internal BattleSnapshot State=null!;
    internal readonly Dictionary<string,SkillReading> Skills=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,int> Clock=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string[]> Tags=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string[]> Numbers=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,TacticalKnowledge> Facts=new(StringComparer.Ordinal);
    internal readonly List<string> Entries=new(),Relics=new();
    internal readonly Dictionary<string,string> Providers=new(StringComparer.Ordinal);
    internal readonly HashSet<string> Objects=new(StringComparer.Ordinal);
    internal bool UnknownEligibility=>State.Hand.Any(h=>h.UnavailableReason!=null);
    internal readonly Dictionary<string,int> Threats=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string[]> Affected=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string[]> SkillTargets=new(StringComparer.Ordinal);
    internal string[] Signals=Array.Empty<string>();
    internal readonly HashSet<string> Unselectable=new(StringComparer.Ordinal);
    internal readonly HashSet<string> BurnProtected=new(StringComparer.Ordinal);
    internal readonly HashSet<string> Enchanted=new(StringComparer.Ordinal);
    internal int Slot(string id)
    {
        for(int i=0;i<State.Hand.Count;i++)if(State.Hand[i].InstanceId==id)return i+1;
        return 0;
    }
    internal readonly Dictionary<string,AutoTargetUse> Purpose=new(StringComparer.Ordinal);
    internal VisibleUnit Actor=>State.Units.First(x=>x.InstanceId==State.ActorUnitId);
    internal TacticalFrame With(BattleSnapshot state,string previous)
    {
        var copy=(TacticalFrame)MemberwiseClone();
        copy.State=state;copy.Previous=previous;return copy;
    }
    internal static int Level(VisibleUnit unit,string key)=>unit.Buffs.FirstOrDefault(x=>x.Id==key)?.Stacks??0;
    internal static int Percent(VisibleUnit u)=>(int)Math.Min(100,100L*u.Health/Math.Max(1,u.MaxHealth));
}

internal sealed class TacticalMove
{
    internal readonly AutoCandidate Action;
    internal readonly VisibleUnit? Target;
    internal readonly TacticalKnowledge? Fact;
    private readonly CardRule? literal;
    internal readonly TacticalSubject Purpose;
    internal readonly string Name,ActionTitle;
    internal string Blocked="",Preview="",Gap="",PreferredCard="";
    internal IReadOnlyList<SimulationDelta>? Observed,Estimate;
    internal string Caveat="";
    internal int Score;
    internal readonly int DuplicateSlot;
    internal bool PotentialKill,DeathBoundary,NoBenefit;
    internal int Priority;
    internal readonly List<string> RuleNames=new();
    internal readonly List<string> Reasons=new();
    internal TacticalMove(TacticalFrame f,AutoCandidate a,VisibleUnit? target=null,TacticalSubject purpose=TacticalSubject.Any)
    {
        Action=a;Target=target;Purpose=purpose;
        f.Facts.TryGetValue(a.Definition,out Fact);
        if(a.Kind==AutoActionKind.PlayCard&&((BattleRules)f.State.Boundary).Cards.TryGetValue(a.Id,out var rule)&&
           rule.Gap==null&&rule.Effects.Length>0)
        {
            literal=rule;
            Fact??=TacticalPlanner.Literal(f.State.Hand.First(h=>h.InstanceId==a.Id),rule);
        }
        if(a.Kind==AutoActionKind.PlayCard&&f.Pickers.TryGetValue(a.Id,out var picker))
            Fact=new TacticalKnowledge(a.Definition,Fact?.Title??f.State.Hand.First(x=>x.InstanceId==a.Id).Name,
                Fact?.Detail??"需在手牌中选择一张。",(Fact?.Effects??TacticalEffect.None)|picker,Fact?.Amount??0);
        var printed=a.Kind==AutoActionKind.PlayCard?f.State.Hand.FirstOrDefault(c=>c.InstanceId==a.Id)?.Name:null;
        ActionTitle=a.Kind==AutoActionKind.EndTurn?"结束行动":!string.IsNullOrWhiteSpace(printed)?printed!:Fact?.Title??
            f.State.Hand.FirstOrDefault(c=>c.InstanceId==a.Id)?.Name??
            (f.Label(a.Definition) is {Length:>0} label?label:a.Kind==AutoActionKind.UseSkill?"未知职业技能":"当前选项");
        if(a.Kind==AutoActionKind.PlayCard&&f.State.Hand.Count(h=>h.Name==ActionTitle)>1)DuplicateSlot=f.Slot(a.Id);
        Name=DuplicateSlot>0?"手牌 "+DuplicateSlot+" · "+ActionTitle:ActionTitle;
        if(target!=null)Name+=" → "+target.Name;
    }
    internal bool Has(TacticalEffect flag)=>(Fact?.Effects&flag)==flag;
    internal bool Aims(TacticalEffect flag)=>literal==null?Has(flag):literal.Effects.Any(e=>TacticalPlanner.Meaning(e)==flag&&
        e.Group==SimGroup.One&&e.Target==SimulationTarget.Selected);
    internal int? Amount(TacticalEffect flag)
    {
        if(!Has(flag))return null;
        if(literal==null)return Fact!.Amount>0?Fact.Amount:null;
        var hits=literal.Effects.Where(e=>TacticalPlanner.Meaning(e)==flag).ToArray();
        if(hits.Length==0||hits.Any(e=>e.Scale!=SimScale.Flat||e.Target!=hits[0].Target||e.Group!=hits[0].Group))return null;
        return (int)Math.Min(int.MaxValue,hits.Sum(e=>(long)e.Amount)*literal.Repeats);
    }
    internal const int KillBonus=40;
    internal void RemoveKillBonus()
    {
        if(!PotentialKill)return;
        PotentialKill=false;Score-=KillBonus;
    }
    internal IEnumerable<string> Rationale=>PotentialKill?Reasons.Append("基础伤害有机会击败目标"):Reasons;
    internal IEnumerable<string> AgentReasons=>Preview.Length==0?RuleNames.Concat(Rationale):RuleNames.Concat(Rationale).Prepend(Preview);
}

internal static class TacticalEvaluation
{
    // Null is an unknown fact. Negation must not turn missing evidence into permission.
    internal static bool? Test(TacticalCondition c,TacticalFrame f,TacticalMove m)
    {
        if(c.Fact==TacticalFact.Always)return true;
        if(c.Fact==TacticalFact.Not)return !Test(c.Children[0],f,m);
        if(c.Fact is TacticalFact.All or TacticalFact.Any)
        {
            bool all=c.Fact==TacticalFact.All;bool? value=all;
            foreach(var child in c.Children)
            {
                bool? part=Test(child,f,m);
                if(part==!all)return !all;
                if(!part.HasValue)value=null;
            }
            return value;
        }
        var self=f.Actor;var target=m.Target;var state=f.State;
        var friends=state.Units.Where(u=>u.Side==VisibleSide.Ally&&u.Active);
        int Flag(bool yes)=>yes?1:0;
        int? valueOf=c.Fact switch
        {
            TacticalFact.HealthPercent=>TacticalFrame.Percent(self), TacticalFact.Shield=>self.Shield,
            TacticalFact.Power=>state.Power,TacticalFact.Round=>f.Round>0?f.Round:null,TacticalFact.HandSize=>state.Hand.Count,
            TacticalFact.Enemies=>state.Units.Count(u=>u.Side==VisibleSide.Enemy&&u.Active),
            TacticalFact.Allies=>friends.Count(),TacticalFact.LowestAllyPercent=>friends.Select(TacticalFrame.Percent).DefaultIfEmpty(101).Min(),
            TacticalFact.TargetHealth=>target?.Health,TacticalFact.TargetShield=>target?.Shield,
            TacticalFact.TargetPercent=>target==null?null:TacticalFrame.Percent(target),
            TacticalFact.Friendly=>target==null?null:Flag(target.Side!=VisibleSide.Enemy),
            TacticalFact.Cost=>m.Action.Kind==AutoActionKind.UseSkill&&f.Skills.TryGetValue(m.Action.Definition,out var slot)?slot.Power:m.Action.Cost,TacticalFact.Buff=>f.Count(self,c.Key),
            TacticalFact.TargetBuff=>target==null?null:f.Count(target,c.Key),
            TacticalFact.Career=>Flag(f.IsCareer(c.Key)),TacticalFact.HandContains=>state.Hand.Count(h=>h.DefinitionId==c.Key||h.Name==c.Key),
            TacticalFact.SkillCooldown=>f.Clock.Where(k=>k.Key==c.Key||f.Label(k.Key)==c.Key).Select(k=>(int?)k.Value).FirstOrDefault(),
            TacticalFact.Tag=>f.Tags.TryGetValue(m.Action.Id,out var tags)?Flag(tags.Contains(c.Key)):null,
            TacticalFact.Previous=>Flag(f.Previous==c.Key||f.Label(f.Previous)==c.Key),TacticalFact.PreviousSkipped=>Flag(m.Action.LastEffectSkipped),
            TacticalFact.Threat=>target!=null&&f.Threats.TryGetValue(target.InstanceId,out var threat)?threat:null,
            TacticalFact.Damage=>m.Amount(Attack),
            TacticalFact.Healing=>m.Amount(Heal),
            TacticalFact.Block=>m.Amount(Shield),
            _=>null
        };
        if(!valueOf.HasValue)return null;
        return c.Compare switch
        {
            TacticalCompare.Less=>valueOf<c.Value,TacticalCompare.AtMost=>valueOf<=c.Value,
            TacticalCompare.Greater=>valueOf>c.Value,TacticalCompare.AtLeast=>valueOf>=c.Value,
            TacticalCompare.Different=>valueOf!=c.Value,_=>valueOf==c.Value
        };
    }
    private static bool? Matches(TacticalRule r,TacticalFrame f,TacticalMove m)
    {
        var a=m.Action;
        if(r.Career.Length>0&&!f.IsCareer(r.Career))return false;
        if(r.Definition.Length>0&&r.Definition!=a.Definition&&r.Definition!=m.ActionTitle&&r.Definition!=m.Fact?.Title&&
            !f.State.Hand.Any(h=>h.InstanceId==a.Id&&h.Name==r.Definition)&&r.Definition!=m.Target?.Name)return false;
        bool primary=a.Kind is AutoActionKind.PlayCard or AutoActionKind.UseSkill;
        bool? Effect(TacticalEffect flag)=>!primary?false:m.Fact==null?null:m.Has(flag)?true:f.Enchanted.Contains(a.Id)?null:false;
        bool? match=r.Subject switch
        {
            TacticalSubject.Any=>true,TacticalSubject.Card=>a.Kind==AutoActionKind.PlayCard,
            TacticalSubject.Skill=>a.Kind==AutoActionKind.UseSkill,TacticalSubject.EndTurn=>a.Kind==AutoActionKind.EndTurn,
            TacticalSubject.Attack=>Effect(Attack),TacticalSubject.Heal=>Effect(Heal),
            TacticalSubject.Shield=>primary&&m.Has(PossibleShield)?null:Effect(Shield),
            TacticalSubject.IgniteAllies=>Effect(IgniteAllies)|Effect(MayBurnAllies),TacticalSubject.SpendEmber=>Effect(SpendEmber),
            TacticalSubject.Target=>m.Target!=null,TacticalSubject.CardChoice=>a.Kind==AutoActionKind.CardChoice,
            TacticalSubject.Form=>a.Kind==AutoActionKind.FormChoice,TacticalSubject.Option=>a.Kind==AutoActionKind.Option,
            TacticalSubject.Confirm=>a.Kind==AutoActionKind.Confirm,TacticalSubject.Cancel=>a.Kind==AutoActionKind.Cancel,
            _=>r.Subject==m.Purpose
        };
        return match==false?false:match & Test(r.When,f,m);
    }

    internal static TacticalMove Evaluate(TacticalFrame f,TacticalMove m,IReadOnlyList<TacticalRule> rules)
    {
        var a=m.Action;var t=m.Target;
        if(a.Kind==AutoActionKind.CardChoice&&m.Purpose==TacticalSubject.BurnChoice&&f.BurnProtected.Contains(a.Id))
        {m.Blocked="投影无法焚毁凝滞牌";return m;}
        List<TacticalMove>? probes=null;
        if(a.Kind is AutoActionKind.PlayCard or AutoActionKind.UseSkill&&f.Affected.TryGetValue(a.Id,out var affected)&&affected.Length>0)
        {
            probes=new List<TacticalMove>();
            if(t!=null)probes.Add(m);
            foreach(var id in affected)
            {
                if(t?.InstanceId==id)continue;
                var unit=f.State.Units.FirstOrDefault(x=>x.Active&&x.InstanceId==id);
                if(unit==null){m.Blocked="目标已离场";return m;}
                probes.Add(new TacticalMove(f,m.Action,unit));
            }
        }
        int priority=f.Preference?.Score(m)??0;
        if(priority==int.MinValue){m.Blocked="本场已指定留牌";return m;}
        if(priority!=0)m.RuleNames.Add(f.Preference!.Describe(f));
        foreach(var rule in rules)
        {
            bool? match=probes==null?Matches(rule,f,m):false;
            if(probes!=null)
                foreach(var probe in probes){match|=Matches(rule,f,probe);if(match==true)break;}
            if(match==false)continue;
            if(rule.Weight==TacticalWeight.Forbid)
            {
                m.Blocked=(match==true?"受限 · ":"无法核实 · ")+rule.Name;return m;
            }
            if(match==null||rule.Weight==TacticalWeight.Normal)continue;
            priority+=rule.Weight switch {TacticalWeight.PreferStrongly=>65,TacticalWeight.Prefer=>20,TacticalWeight.Avoid=>-20,_=>-65};
            m.RuleNames.Add(rule.Name);
        }
        if(a.Kind==AutoActionKind.PlayCard&&f.Skippable.Contains(a.Id))m.Reasons.Add("可不选牌直接确认，保留手牌");
        else if(a.Kind==AutoActionKind.PlayCard&&(m.Has(BurnOne)||m.Has(DiscardOne)))
        {
            var purpose=m.Has(BurnOne)?TacticalSubject.BurnChoice:TacticalSubject.DiscardChoice;
            var selected=f.State.Hand.Where(card=>card.InstanceId!=a.Id&&!f.Unselectable.Contains(card.InstanceId)).Select(card=>Evaluate(f,new TacticalMove(f,
                new AutoCandidate(card.InstanceId,AutoActionKind.CardChoice,card.DefinitionId,card.ChargedPower),purpose:purpose),rules))
                .Where(item=>item.Blocked.Length==0).OrderByDescending(item=>item.Score+
                    (m.Has(Heal)?Math.Min(10,item.Action.Cost)*4:0)).FirstOrDefault();
            if(selected==null){m.Blocked="无符合限制的后续选牌";return m;}
            m.PreferredCard=selected.Action.Id;
            var card=f.State.Hand.First(h=>h.InstanceId==m.PreferredCard);
            string verb=purpose==TacticalSubject.BurnChoice?"焚毁":"弃掉";
            m.Reasons.Add($"还需{verb}一张牌，建议选当前手牌第 {f.Slot(m.PreferredCard)} 张【{card.Name}】（{card.ChargedPower} 费）");
            if(m.Has(Heal)&&selected.Action.Cost==0){priority-=90;m.Reasons.Add("选中的手牌不会带来治疗");}
        }
        if(a.Kind==AutoActionKind.CardChoice||a.Kind==AutoActionKind.EndTurn||a.Kind==AutoActionKind.Option||
            a.Kind==AutoActionKind.FormChoice||a.Kind==AutoActionKind.FinishSelection||a.Kind==AutoActionKind.Cancel)
        {m.Score=priority+(a.Kind==AutoActionKind.FinishSelection?1:a.Kind==AutoActionKind.Cancel?-1:0);return m;}
        var self=f.Actor;
        if(t!=null&&a.Kind is AutoActionKind.PlayCard or AutoActionKind.UseSkill)
        {
            f.Purpose.TryGetValue(a.Id,out var use);
            if((m.Aims(Heal)||m.Aims(Shield)||!m.Aims(Attack)&&use is AutoTargetUse.Healing or AutoTargetUse.Support)&&t.Side==VisibleSide.Enemy)
                {m.Blocked="无法向敌方提供治疗或护盾";return m;}
            if((use==AutoTargetUse.Offence||m.Has(SelectEnemy))&&t.Side!=VisibleSide.Enemy){m.Blocked="需要选择敌方目标";return m;}
        }
        int score=12-Math.Min(10,a.Cost*2)+(a.Kind==AutoActionKind.UseSkill?4:0);
        if(a.LastEffectSkipped){score-=50;m.Reasons.Add("上次主要效果未生效");}
        if(m.Aims(Attack)&&t!=null)
        {
            if(t.Side!=VisibleSide.Enemy){m.Blocked="攻击会指向友方";return m;}
            int damage=m.Amount(Attack)??0;
            score+=Math.Max(0,15-t.Health)+Math.Min(24,Math.Min(t.Health,damage));
            if(damage>=t.Health+(long)t.Shield)m.PotentialKill=true;
        }
        if(m.Has(AllEnemies))score+=f.State.Units.Count(x=>x.Active&&x.Side==VisibleSide.Enemy)*8;
        if(m.Has(SelfDamageWithoutStatus)&&TacticalFrame.Level(self,m.Fact!.Resource)==0)
        {score-=150;m.Reasons.Add("缺少保护状态，会对自己造成伤害");}
        if(m.Has(Heal))
        {
            var recipient=m.Aims(Heal)?t??self:self;
            score+=(100-TacticalFrame.Percent(recipient))/2;
            if(recipient.Health==recipient.MaxHealth)score-=16;
        }
        if(m.Has(Shield))score+=Math.Max(0,16-self.Shield)+(100-TacticalFrame.Percent(self))/5;
        if(m.Has(IgniteAllies)&&f.State.Units.Any(x=>x.Active&&x.Side==VisibleSide.Ally))
        {score-=80;m.Reasons.Add("会立即引燃队友");}
        if(m.Has(MayBurnAllies)&&f.State.Units.Any(x=>x.Active&&x.Side==VisibleSide.Ally))
        {score-=60;m.Reasons.Add("可能使队友受到灼烧影响");}
        if(m.Has(SpendEmber)&&m.Fact!=null)m.Reasons.Add("消耗全部余烬"+
            (m.Has(IgniteAllies)?"，施加 "+TacticalFrame.Level(self,m.Fact.Resource)/2+" 层灼烧":""));
        if(m.Has(AllySupport))m.Reasons.Add("会改变队友当前手牌");
        if(a.Kind==AutoActionKind.UseSkill)m.Gap="需要原生技能结算";
        if(a.Kind==AutoActionKind.UseSkill&&f.Skills.TryGetValue(a.Definition,out var skill))
        {
            if(skill.SearchDraw)
            {
                score+=f.State.Hand.Any(h=>h.Usable)?4:26;
                m.Reasons.Add("可从抽牌堆选一张牌加入手牌，选定后再判断出牌顺序");
            }
            else if(skill.Recovery>0)
            {
                score+=f.State.Hand.Any(h=>h.Usable&&h.RequiredPower<=f.State.Power)?1:32;
                m.Reasons.Add($"消耗人气，恢复 {skill.Recovery} 点魔能并尝试抽 {skill.Draw} 张牌，结算后再判断");
            }
            else if(m.Fact==null)
            {
                score-=17;
                if(skill.Power is >0)m.Reasons.Add($"消耗 {skill.Power} 点魔能");
                if(skill.Targeted)m.Reasons.Add("需手动选择适用目标");
            }
        }
        else if(m.Fact==null){score-=4;m.Gap="缺少完整效果";}
        m.Priority=priority;
        m.Score=priority+score+(m.PotentialKill?TacticalMove.KillBonus:0);return m;
    }
}
