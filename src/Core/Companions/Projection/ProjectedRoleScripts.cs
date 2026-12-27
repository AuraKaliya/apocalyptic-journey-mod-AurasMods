using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static bool OwnedActorRow(IDictionary<string,string> row)
    {
        const string bridge="CS.Aura.Core.Combat.Careers.CareerScriptBridge.";
        if(row.GetValueOrDefault("UseScript","")?.Trim()!=bridge+"Use(self);")return false;
        var native=new Dictionary<string,string>(row){["UseScript"]=""};
        string init=native.GetValueOrDefault("InitScript","");
        const string prepare=bridge+"Prepare(self);";
        if(init.TrimEnd().EndsWith(prepare,StringComparison.Ordinal))
            native["InitScript"]=init.TrimEnd().Substring(0,init.TrimEnd().Length-prepare.Length);
        return ActorRow(native);
    }

    private static IReadOnlyList<CombatCardView> ProjectedCards(RoleDeck deck,IStatusManager actor)
    {
        var result=new List<CombatCardView>();
        var owner=new Aura.Core.Api.Hosting.OwnerRef(Aura.Core.Api.Hosting.OwnerKind.Player,actor.InstanceId);
        void Add(IEnumerable<RoleDeckCard> cards,CardZone zone)
        {
            int index=0;
            foreach(var c in cards.Where(x=>!x.Unavailable&&!x.Held))
                result.Add(new CombatCardView(c.VirtualId,c.Id,owner,zone,zone==CardZone.DrawPile?null:index++,c.Tags)
                    {InBattleDeck=deck.Members.Contains(c.VirtualId),CurrentCost=zone==CardZone.Hand?RolePrice(c,actor):null});
        }
        Add(deck.Hand,CardZone.Hand);Add(deck.Draw,CardZone.DrawPile);Add(deck.Discard,CardZone.Discard);
        return result.AsReadOnly();
    }

    private static IEnumerable<string> PickCards(RoleProgramFrame frame,IReadOnlyList<CombatCardView> cards,int minimum,int maximum)
    {
        // Only the current request owns these cards. Never include a replacement sharing a definition.
        var remaining=cards.ToDictionary(c=>c.InstanceId,c=>c.Zone,StringComparer.Ordinal);
        int picked=0;
        while(picked<maximum&&remaining.Count!=0&&frame.Live())
        {
            var current=ProjectedCards(frame.Deck,frame.Actor).ToDictionary(c=>c.InstanceId,StringComparer.Ordinal);
            var choices=cards.Where(c=>remaining.ContainsKey(c.InstanceId)&&current.TryGetValue(c.InstanceId,out var live)&&live.Zone==c.Zone)
                .Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.CardChoice,c.NativeId,
                    c.Zone==CardZone.Hand&&frame.Quote!=null?frame.Quote(c.InstanceId).Debit:current[c.InstanceId].CurrentCost??0)).ToList();
            if(choices.Count==0)yield break;
            if(picked>=minimum)choices.Add(new AutoCandidate("finish",AutoActionKind.FinishSelection,""));
            var selected=frame.Decide(choices);
            if(!frame.Live()||selected==null||selected.Kind==AutoActionKind.FinishSelection)yield break;
            if(!remaining.Remove(selected.Id))yield break;
            if(!ProjectedCards(frame.Deck,frame.Actor).Any(c=>c.InstanceId==selected.Id&&c.Zone==current[selected.Id].Zone))continue;
            picked++;yield return selected.Id;
        }
    }

    private static void BindSeat(CareerRuleService.ActorCardFrame frame,RoleProgramFrame original)
    {
        var deck=original.Deck;
        var state=deck.State;
        frame.Effect=()=>new CareerRuleService.SeatEffect{Career=deck.Career,Values=state.Values,Text=state.Text};
        frame.MemoryFor=career=>
        {
            if(career==deck.Career)return frame.Effect();
            // Observing a shared event does not count as first entering a career.
            if(!deck.Forms.Faces.TryGetValue(career,out var face))deck.Forms.Faces.Add(career,face=new SeatFace());
            return new CareerRuleService.SeatEffect{Career=deck.Career,Values=face.Values,Text=face.Text};
        };
        BindSeatGuidance(frame,original);
        frame.Clock=deck.SkillTime;frame.Price=original.Price;
        frame.Quote=original.Quote;frame.Physical=original.Card?.VirtualId;
        frame.SkipEffect=reason=>original.SkippedStep??=reason;
        frame.Strength=state.Strength;
        frame.ModifyPrice=(provider,rule)=>
        {
            if(!original.Live()||!Aura.Core.Combat.Cards.CostLedger.IsBattleDefinitionAdd(rule))
                throw new InvalidOperationException("当前席位的战斗费用规则不可用。");
            deck.Prices.Change(provider,rule.LocalId,rule,null,new Aura.Core.Combat.Cards.CardBoard());
            deck.Revision++;
        };
        frame.ReadEnergy=()=>deck.Energy;
        frame.ReadGold=()=>state.Gold;
        frame.MoneyMultiplier=state.MoneyMultiplier;
        frame.OriginalData=original.Card?.Config;
        frame.ForceDiscard=original.ForceDiscard;
        frame.WriteGold=n=>{state.Gold=n;deck.Revision++;};
        frame.PickOption=(options,allowCancel)=>
        {
            var choices=options.Select((id,n)=>new AutoCandidate("option/"+Invariant(n),AutoActionKind.Option,id)).ToList();
            if(allowCancel)choices.Add(new AutoCandidate("cancel",AutoActionKind.Cancel,""));
            var option=original.Decide(choices);
            return original.Live()&&option?.Kind==AutoActionKind.Option?option.Definition:null;
        };
        frame.Draw=original.Draw;
        frame.Energy=n=>deck.Energy=(int)Math.Clamp((long)deck.Energy+n,0,int.MaxValue);
        frame.Rarity=id=>
        {
            var config=deck.Hand.Single(c=>c.VirtualId==id).Config;
            return config==null?1:CareerRuleService.HandRarity(config);
        };
        frame.Mark=(id,tag)=>
        {
            var held=deck.Hand.Single(c=>c.VirtualId==id);
            held.InstanceTags=held.InstanceTags.Append(tag).Distinct(StringComparer.Ordinal).ToArray();
            RoleTags(held);
        };
        frame.Grant=(id,tag,tags,price,once)=>
        {
            var c=ReadDeckCard(id,"")??new RoleDeckCard{Id=id,Passive=true,Source=InstalledCard(id)};
            c.VirtualId=Hash(deck.Token,"grant",Invariant(++deck.Attempts));
            c.Config=new DataConfig(id,DataType.Card);c.InstanceTags=tags?.ToArray()??(tag==null?Array.Empty<string>():new[]{tag});
            if(once!=null)
            {
                c.OnceTags.UnionWith(c.InstanceTags.Intersect(once));
                c.InstanceTags=c.InstanceTags.Except(once).ToArray();
            }
            c.FixedCost=price;RoleTags(c);
            bool entered=deck.Hand.Count<state.HandLimit;
            if(entered)deck.Hand.Add(c);else deck.Draw.Add(c);
            deck.Revision++;if(entered)original.Entered?.Invoke(c);else original.Obtained(c);
            return new HandEntryLine(c.VirtualId,id,CardZone.Generated,entered?CardZone.Hand:CardZone.DrawPile,
                entered?Aura.Core.Api.Combat.Cards.HandOutcome.Entered:Aura.Core.Api.Combat.Cards.HandOutcome.Routed,"");
        };
        frame.AddMaximumEnergy=n=>
        {
            int prior=deck.MaxEnergy;
            deck.MaxEnergy=(int)Math.Min(int.MaxValue,(long)prior+n);
            deck.Energy=(int)Math.Min(int.MaxValue,(long)deck.Energy+deck.MaxEnergy-prior);
            deck.Revision++;
        };
        frame.OwnBlessing=id=>state.Blessings.Any(b=>b.Definition==id);
        frame.OwnRelic=id=>state.Relics.Any(b=>b.Definition==id);
        frame.GrantBlessing=id=>
        {
            if(frame.OwnBlessing(id)||GameConfigManager.Instance.AllowedRow(DataType.Bless,id)==null)return false;
            state.Blessings.Add(new RoleAsset{Definition=id});return true;
        };
        frame.Roll=candidates=>
        {
            double total=candidates.Sum(c=>(double)c.Weight);
            if(total<=0)throw new InvalidOperationException("没有可选项。");
            double roll=original.Random.NextDouble()*total;
            foreach(var option in candidates){roll-=option.Weight;if(roll<0)return option.Id;}
            return candidates.Last(c=>c.Weight>0).Id;
        };
        frame.Give=(id,zone,tag)=>
        {
            var card=ReadDeckCard(id,"")??new RoleDeckCard{Id=id,Passive=true,Source=InstalledCard(id)};
            card.VirtualId=Hash(deck.Token,"created",Invariant(++deck.Attempts));
            card.Config=new DataConfig(id,DataType.Card);
            if(tag!=null)card.InstanceTags=new[]{tag};
            RoleTags(card);
            if(zone==CardZone.Hand&&deck.Hand.Count<state.HandLimit){deck.Hand.Add(card);original.Entered?.Invoke(card);}
            else if(zone==CardZone.Discard)deck.Discard.Add(card);
            else {deck.Draw.Add(card);if(zone==CardZone.Hand)original.Obtained(card);}
            deck.Revision++;
        };
    }

    private static void SeatMoment(RoleProgramFrame frame,Aura.Core.Api.Combat.Careers.CareerMoment moment,string id,int debit=0,IReadOnlyCollection<string>? tags=null,CareerStackGain? grant=null)
    {
        var deck=frame.Deck;
        var executor=(ScriptExecutor)new DataConfig(deck.Career,DataType.Career).scriptExecutor;
        executor.Self=frame.Actor;
        var turn=new CareerRuleService.ActorCardFrame{
            Battle=frame.Battle,Deployment=deck.Token,Executor=executor,Actor=frame.Actor,Allies=frame.Allies,Enemies=frame.Opponents,
            Target=frame.Selected.FirstOrDefault(),Action=frame.Action,Step=frame.EffectStep,Live=frame.Live,
            Cards=()=>ProjectedCards(deck,frame.Actor),Move=frame.Move,Pick=(pool,min,max)=>PickCards(frame,pool,min,max)};
        BindSeat(turn,frame);
        CareerScriptBridge.Current?.RunSeat(turn,moment,id,debit,tags,grant);
    }

    internal static bool UseActorCard(ScriptExecutor? executor,CareerMoment phase)
    {
        var original=roleProgram;
        if(executor==null||original==null||!ReferenceEquals(original.Executor,executor))return false;
        var card=original.Card;
        if(phase is not (CareerMoment.Card or CareerMoment.CardPrepared)||card==null||original.AcceptedProgram==null||
            !ReferenceEquals(card.Config?.scriptExecutor,executor)||!original.Live())
            throw new InvalidOperationException("当前原牌、执行器或提供者没有登记投影效果。");
        var deck=original.Deck;
        var context=new CareerRuleService.ActorCardFrame {
            Battle=original.Battle,Deployment=deck.Token,Executor=executor,Actor=original.Actor,Allies=original.Allies,Enemies=original.Opponents,
            Target=original.Selected.FirstOrDefault(),Action=original.Action,Step=original.EffectStep,
            Live=()=>ReferenceEquals(roleProgram,original)&&ReferenceEquals(original.Executor,executor)&&original.Live(),
            Cards=()=>ProjectedCards(deck,original.Actor),
            Pick=(pool,min,max)=>PickCards(original,pool,min,max),Clock=deck.SkillTime,Move=original.Move
        };
        BindSeat(context,original);
        original.AcceptedProgram.Run(context,phase);
        return true;
    }
}
