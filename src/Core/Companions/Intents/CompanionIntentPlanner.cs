using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class FrozenIntent
    {
        public string Token="",Id="",Key="",Previous="",Card="",Catalog="",Donor="",Adapter="",Source="",Room="";
        public long Members;
        public int Batch,Slot,Cost,ReadyTurn,Priority,Threat,Preview,Decay,TargetLife;
        public bool Wait;
        public ElementPlan? Element;
        public string[] SetSpend=Array.Empty<string>();
        public string PassiveTerm="",AbilityType="";
        public bool Discounted,PassiveBonus;
        public string[] Requires=Array.Empty<string>();
        public IntentPortion[] Effects=Array.Empty<IntentPortion>();
    }
    private sealed class IntentPortion
    {
        public string Kind="",Buff="",BuffSource="",Policy="";
        public int Value,Hits,Layers,Display;
        public string[] Targets=Array.Empty<string>(),Generations=Array.Empty<string>(),Owners=Array.Empty<string>();
    }
    private sealed class IntentChoices
    {
        internal List<(IntentCard Card,FrozenIntent Plan)> Attack=new(),Defense=new();
    }
    private static readonly System.Reflection.FieldInfo IntentRevision=AccessTools.Field(typeof(FightManager),"nextActionIntentRevision");
    private string OriginalTargetStamp(Actor actor,StatusManager target)
    {
        if(target.fatherObject is OtherObj)return TargetToken(actor.Unit.Battle,target);
        return IntentPlayerStamp(actor.Unit.Battle,target);
    }
    private static int PercentLife(StatusManager target)=>(int)Math.Max(0,Math.Min(100,100L*target.CurHp/Math.Max(1,target.MaxHp)));
    private StatusManager[] IntentVictims(Actor actor,string policy,string buff)
    {
        if(actor.Model?.Status is not StatusManager self||!Alive(self))return Array.Empty<StatusManager>();
        if(policy=="self")return new[]{self};
        bool enemy=policy.StartsWith("enemy.",StringComparison.Ordinal);
        var all=FightManager.Instance.statuses.Values.Where(Alive).Distinct().Where(u=>EffectiveSide(u)==(enemy?Opposite(actor.Data.Side):actor.Data.Side))
            .OrderBy(v=>v.InstanceId,StringComparer.Ordinal);
        var units=all.ToArray();if(policy.EndsWith(".all",StringComparison.Ordinal))return units;
        IEnumerable<StatusManager> ordered=policy switch{
            "enemy.lowest_hp"=>units.OrderBy(t=>t.CurHp),
            "enemy.lowest_buff_then_lowest_hp"=>units.OrderBy(t=>t.GetBuff(buff)?.buffConfig.Level??0).ThenBy(t=>t.CurHp),
            "friendly.most_wounded"=>units.Where(t=>t.CurHp<t.MaxHp).OrderBy(PercentLife).ThenBy(t=>t.InstanceId==actor.Data.Owner?0:1),
            "friendly.lowest_block_then_hp"=>units.OrderBy(t=>t.Defend).ThenBy(PercentLife),
            "friendly.owner_or_self_defense"=>new[]{self},
            _=>Array.Empty<StatusManager>()};
        return ordered.Take(1).ToArray();
    }
    private int ResolveIntentValue(Actor actor,DeclaredIntent intent,IntentInstruction step,StatusManager[] targets)
    {
        if(step.Kind=="buff.apply")return step.Layers;
        double scaled=actor.Data.Initiative*step.Speed;
        if(actor.Model is Partner p&&plannerDecks.TryGetValue(p,out var deck))scaled=SchoolSpeed(deck,scaled);
        double speed=Math.Round(scaled,MidpointRounding.AwayFromZero);
        double raw=step.Flat+actor.Data.Attack*step.Attack+actor.Data.Defense*step.Armor+actor.Data.IntentEnergy*step.Magic+speed;
        return (int)Math.Max(1,Math.Min(int.MaxValue,Math.Round(raw,MidpointRounding.AwayFromZero)));
    }
    private static bool DirectIntent(string kind)=>kind.StartsWith("damage.",StringComparison.Ordinal)||kind.StartsWith("block.",StringComparison.Ordinal)||kind=="heal.single"||kind=="heal.all"||kind=="magic.recover";
    private FrozenIntent? ResolveCandidate(Actor actor,IntentDeck deck,IntentCard c,Lazy<ElementPlan?> elements)
    {
        var src=c.Definition;
        int cost=SchoolPrice(deck,src);
        if(src.Wait||src.Reserved||deck.Magic<cost||deck.Ready.TryGetValue(src.Id,out int ready)&&ready>deck.Turn)return null;
        var portions=new List<IntentPortion>();StatusManager? first=null;
        foreach(var e in src.Effects)
        {
            var targets=IntentVictims(actor,e.Policy,e.Buff);
            if(targets.Length==0)return null;
            var stamps=targets.Select(t=>OriginalTargetStamp(actor,t)).ToArray();if(stamps.Any(string.IsNullOrEmpty))return null;
            var owners=targets.Select(NativeIntentOwner).ToArray();if(owners.Any(string.IsNullOrEmpty))return null;
            if(src.Eligibility=="life-echo-needed"&&targets.Count(t=>t.CurHp<t.MaxHp)<2&&!targets.Any(t=>PercentLife(t)<=25))return null;
            string status=e.Kind=="buff.apply"?CarrySource(DataType.Buff,e.Buff):"";
            first??=targets[0];
            portions.Add(new IntentPortion{Kind=e.Kind,Buff=e.Buff,BuffSource=status,Policy=e.Policy,Hits=e.Hits,Layers=e.Layers,Display=e.Display,Value=ResolveIntentValue(actor,src,e,targets),
                Targets=targets.Select(s=>s.InstanceId).ToArray(),Generations=stamps,Owners=owners});
        }
        if(first==null||src.Eligibility=="missing-magic-at-least-2"&&deck.Maximum-deck.Magic<2||
            src.Eligibility=="no-pending-numeric-bonus"&&deck.PreparedCharges>0||
            src.Eligibility=="full-magic-and-no-overflow"&&(deck.Magic!=deck.Maximum||deck.PreparedCharges>0))return null;
        ApplySchoolModifiers(actor,deck,src,portions,out bool passiveBonus);
        var gear=FreezeSetPlan(actor,deck,src,portions,cost);
        int enemyPressure=5*FightManager.Instance.statuses.Values.Where(Alive).Distinct().Count(t=>EffectiveSide(t)!=actor.Data.Side);
        int missing=Math.Max(0,12-first.Defend),hp=PercentLife(first);
        int threat=Math.Min(100,(int)Math.Round(Math.Min(160,deck.Threat+deck.PreviewThreat)*100d/160,MidpointRounding.AwayFromZero));
        int priority=src.Priority+(src.Type switch{
            "Attack"=>16+enemyPressure-(PercentLife((StatusManager)actor.Model!.Status)<=35?threat/5:0),
            "Defense"=>8+missing+threat/4,"Support"=>6+missing/2,"Recovery"=>12+Math.Max(0,60-hp)+threat/5,"Interference"=>9+enemyPressure/2,_=>5});
        long output=(long)portions[0].Value*Math.Max(1,portions[0].Hits);
        if(src.Bonus=="execute_low_hp"){if(first.CurHp<=output)priority+=40;else if(hp<=30)priority+=15;}
        if(src.Bonus=="low_hp_or_no_block"){if(hp<=35)priority+=35;if(first.Defend<=0)priority+=10;}
        var firstEffect=portions[0];
        if(firstEffect.Kind=="buff.apply"&&IntentBodies(actor,firstEffect).All(t=>(t.GetBuff(firstEffect.Buff)?.buffConfig.Level??0)>=firstEffect.Layers))priority-=25;
        return new FrozenIntent{Id=src.Id,Card=src.Card,Catalog=src.Origin.Id,Source=src.Origin.Definition.Source.Sha256,Donor=c.DonorSource,Adapter=c.AdapterSource,
            AbilityType=src.Type,PassiveTerm=deck.School.Term,Discounted=cost!=src.Cost,PassiveBonus=passiveBonus,
            Element=portions.Any(e=>e.Kind.StartsWith("damage.",StringComparison.Ordinal))?elements.Value:null,
            Cost=gear.Cost,SetSpend=gear.Consume.OrderBy(k=>k,StringComparer.Ordinal).ToArray(),ReadyTurn=checked(deck.Turn+src.Cooldown+1),Effects=portions.ToArray(),Priority=Math.Max(1,priority),TargetLife=hp,
            Threat=(int)Math.Min(60,src.UseThreat+output/10),Preview=(int)Math.Min(40,src.PreviewThreat+output/20),Decay=Math.Max(1,Math.Min(30,src.Decay))};
    }
    private IntentChoices PrepareIntentCandidates(Actor actor,IntentDeck deck,Lazy<ElementPlan?> elements)
    {
        var result=new IntentChoices();
        void Gather(IEnumerable<string> ids,List<(IntentCard,FrozenIntent)> into)
        {
            foreach(string id in ids.Distinct(StringComparer.Ordinal).OrderBy(i=>i,StringComparer.Ordinal))
            {
                if(!deck.ById.TryGetValue(id,out var card))continue;
                try{var eligible=ResolveCandidate(actor,deck,card,elements);if(eligible!=null)into.Add((card,eligible));}
                catch(Exception e){Diag.For(log, "companion.intent-candidate-unavailable")?.Write(("unit", actor.Data.Token), ("intent", id), ("reason", e.GetBaseException()));}
            }
        }
        IEnumerable<string> trained=actor.Data.TrainedActions;
        if(trained.Any())
        {
            Gather(trained.Where(i=>deck.ById.TryGetValue(i,out var c)&&c.Definition.Type is "Attack" or "Interference"),result.Attack);
            Gather(trained.Where(i=>deck.ById.TryGetValue(i,out var c)&&c.Definition.Type is not ("Attack" or "Interference")),result.Defense);
        }
        else {Gather(deck.Profile.PveAttack,result.Attack);Gather(deck.Profile.PveDefense,result.Defense);}
        if(result.Attack.Count==0)Gather(deck.Profile.FallbackAttack,result.Attack);
        if(result.Defense.Count==0)Gather(deck.Profile.FallbackDefense,result.Defense);
        return result;
    }
    private static FrozenIntent? ChooseIntentRoll(IntentChoices choices,CompanionIntentProfile p)
    {
        int wounded=choices.Defense.Where(c=>c.Card.Definition.Type=="Recovery").Select(c=>c.Plan.TargetLife).DefaultIfEmpty(100).Min();
        int urgent=wounded<=20?60:wounded<=35?30:0;
        bool attack=choices.Defense.Count==0||choices.Attack.Count!=0&&UnityEngine.Random.Range(0,p.AttackWeight+p.DefenseWeight+urgent)<p.AttackWeight;
        var options=attack?choices.Attack:choices.Defense;if(options.Count==0)return null;
        if(options.Count==1)return options[0].Plan;
        var ordered=options.OrderByDescending(v=>v.Plan.Priority).ThenBy(v=>v.Plan.Id,StringComparer.Ordinal).ToList();
        int draw=UnityEngine.Random.Range(0,ordered.Sum(c=>c.Plan.Priority));
        foreach(var c in ordered){if(draw<c.Plan.Priority)return c.Plan;draw-=c.Plan.Priority;}
        return ordered[ordered.Count-1].Plan;
    }
    internal List<ObjectCard> ChooseIntent(Partner unit,ObjectAction native,int count)
    {
        var deck=plannerDecks[unit];var actor=ActorFor(unit);if(actor==null)return new List<ObjectCard>();
        if(!scopes.IsAuthority||FightManager.Instance==null||FightManager.Instance.IsFake||FightUI.IsReset)return new List<ObjectCard>(unit.ActionCards);
        int batch=(int)IntentRevision.GetValue(FightManager.Instance);
        if(!NativeCompanions.IsPlanningIntent(FightManager.Instance)||batch<=0)
        {
            var shown=unit.ActionCards.Where(deck.Physical.ContainsKey).ToList();NativeCompanions.ShowDeclaredAction(native,shown);return shown;
        }
        if(count<=0||batch<=0){NativeCompanions.ShowDeclaredAction(native,Array.Empty<ObjectCard>());return new List<ObjectCard>();}
        if(!actor.Data.PlannedIntents.Any(p=>p.Batch==batch))
        {
            if(deck.CatalogVersion!=intentCatalogRevision)
            {
                if(!InstallIntentDeck(unit,true)){NativeCompanions.ShowDeclaredAction(native,Array.Empty<ObjectCard>());return new List<ObjectCard>();}
                deck=plannerDecks[unit];native=deck.Deck;
            }
            deck.Turn++;if(deck.Turn>1)deck.Threat=Math.Max(0,deck.Threat-deck.Decay);
            StartSchoolTurn(deck);var actualSchool=deck.School;deck.School=actualSchool.Copy();
            deck.PreviewThreat=0;int original=deck.Magic,charges=deck.PreparedCharges,percent=deck.PreparedPercent;
            BeginSetPlanning(actor,deck);
            var counters=actor.Data.SetCounters;actor.Data.SetCounters=new SortedDictionary<string,int>(counters,StringComparer.Ordinal);
            var priorSetActions=new List<string>();var ready=deck.Ready.ToArray();var plans=new List<FrozenIntent>();long originalBudget=original;
            var creditSources=new List<string>();var preparedSources=new List<string>();
            var elements=new Lazy<ElementPlan?>(()=>FreezeElementPlan(actor));
            try
            {
                for(int i=0;i<Math.Min(4,count);i++)
                {
                    var plan=ChooseIntentRoll(PrepareIntentCandidates(actor,deck,elements),deck.Profile);
                    if(plan==null&&deck.ById.TryGetValue("system.wait",out var wait))plan=new FrozenIntent{Id=wait.Definition.Id,Card=wait.Definition.Card,Wait=true,
                        Source=wait.Definition.Origin.Definition.Source.Sha256,Catalog=wait.Definition.Origin.Id,Donor=wait.DonorSource,Adapter=wait.AdapterSource};
                    if(plan==null)break;
                    plan.Token=deck.Token;plan.Batch=batch;plan.Slot=i;plan.Room=room;plan.Members=roomGeneration;plan.PassiveTerm=deck.School.Term;
                    plan.Key=Hash(deck.Token,Invariant(batch),Invariant(i),plan.Id,plan.Source,plan.Donor,plan.Adapter);
                    if(plan.Element!=null)plan.Key=Hash(plan.Key,plan.Element.Program,plan.Element.Element,
                        string.Join("/",plan.Element.Bodies.Select(b=>Hash(b.Id,b.Stamp,b.Writer,b.Side))),
                        string.Join("/",plan.Element.Sources.OrderBy(v=>v.Key,StringComparer.Ordinal).Select(v=>Hash(v.Key,v.Value))));
                    var prerequisites=new List<string>();
                    if(deck.Passive!=null&&plans.Count>0)prerequisites.Add(plans[plans.Count-1].Key);
                    if(plan.Cost>originalBudget||plan.Wait&&creditSources.Count!=0)prerequisites.AddRange(creditSources);
                    if(plan.Effects.Any(e=>DirectIntent(e.Kind))||plan.Wait)prerequisites.AddRange(preparedSources);
                    plan.Previous=plans.Count>0?plans[plans.Count-1].Key:"";
                    if(actor.Data.SetActions.Length!=0)prerequisites.AddRange(priorSetActions);
                    plan.Requires=prerequisites.Distinct(StringComparer.Ordinal).ToArray();plans.Add(plan);
                    originalBudget-=plan.Cost;deck.Magic-=plan.Cost;
                    int schoolGain=AdvanceSchool(deck,plan);
                    if(schoolGain>0){deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+schoolGain);creditSources.Add(plan.Key);}
                    if(!plan.Wait)deck.Ready[plan.Id]=plan.ReadyTurn;
                    if(actor.Data.SetActions.Length!=0)
                    {
                        var priorState=actor.Data.SetCounters.ToArray();
                        int extra=plan.Wait?SetWait(actor.Data):SetExecuted(actor.Data,deck.ById[plan.Id].Definition.Type,plan.SetSpend);
                        if(extra>0){deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+extra);creditSources.Add(plan.Key);}
                        if(!priorState.SequenceEqual(actor.Data.SetCounters))priorSetActions.Add(plan.Key);
                    }
                    if(deck.PreparedCharges>0&&plan.Effects.Any(e=>DirectIntent(e.Kind)))
                    {preparedSources.Add(plan.Key);if(--deck.PreparedCharges==0)deck.PreparedPercent=0;}
                    if(plan.Wait||plan.Effects.Any(e=>e.Kind=="magic.recover"))
                    {
                        long gain=plan.Wait?1:plan.Effects.Where(e=>e.Kind=="magic.recover").Sum(e=>(long)e.Value);
                        deck.Magic=(int)Math.Min(deck.Maximum,deck.Magic+gain);creditSources.Add(plan.Key);
                    }
                    foreach(var e in plan.Effects.Where(e=>e.Kind=="numeric.prepare"))
                    {deck.PreparedPercent=Math.Max(deck.PreparedPercent,Math.Min(75,e.Value));deck.PreparedCharges=Math.Max(deck.PreparedCharges,e.Layers);preparedSources.Add(plan.Key);}
                }
            }
            finally
            {
                deck.School=actualSchool;actor.Data.SetCounters=counters;deck.Magic=original;deck.PreparedCharges=charges;deck.PreparedPercent=percent;deck.Ready.Clear();
                foreach(var prior in ready)deck.Ready[prior.Key]=prior.Value;
            }
            deck.PreviewThreat=plans.FirstOrDefault()?.Preview??0;SetIntentCooldowns(deck);
            actor.Data.IntentState=CurrentIntentState(actor);actor.Data.PlannedIntents=plans.ToArray();RetainDeliveryOrigins(actor);actor.Data.Sequence++;dirty=true;network?.ProjectionsChanged();
        }
        var selected=actor.Data.PlannedIntents.Where(p=>p.Batch==batch&&deck.ById.ContainsKey(p.Id)).Select(p=>deck.ById[p.Id].Physical).ToList();
        NativeCompanions.ShowDeclaredAction(native,selected);
        foreach(var physical in selected)physical.SetStatus();
        return selected;
    }
}
