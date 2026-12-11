using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Stage03.Tests;

internal static partial class MorningFlowChecks
{
    private static void CardGrantChecks(Type role,Action<ICareerTurn> respond)
    {
        var compose=(Action<ICareerBoardTurn>)role.GetMethod("Compose",BindingFlags.Static|BindingFlags.NonPublic)!
            .CreateDelegate(typeof(Action<ICareerBoardTurn>));
        var t=new CardGrantTurn(respond);
        compose(t);
        Require(t.Buff(Bless)==1&&t.Requests.Count==0,"empty composition pool did not grant its substitute");
        t.Catalog.Add(Definition("*hidden","隐曲",tag:"Curse"));
        t.Catalog.Add(Definition("a-song","小曲"));
        compose(t);
        Require(t.Requests.Single()==("a-song","启明星")&&t.Buff(Bless)==1,"composition must prepare exactly one marked original and wait");
        t.Settle(HandOutcome.Routed,CardZone.DrawPile);
        Require(t.Buff(Bless)==1,"native full hand retained the generated song but also paid the substitute");
        compose(t);t.Settle(HandOutcome.NotGenerated,CardZone.Generated);
        compose(t);t.Settle(HandOutcome.NeedsReconciliation,CardZone.Generated);
        compose(t);t.Settle(HandOutcome.Routed,CardZone.Discard);
        Require(t.Buff(Bless)==2&&t.Requests.Count==4,"uncertain composition was repeated or a retained original paid the substitute");

        t.Catalog.Add(Definition("native-curse","诅咒",tag:"Curse"));
        t.Send(CareerMoment.Card,"Terrias_terrias_morning_star_elegy");
        Require(t.Health==50&&t.Buff(Light)==0&&t.Requests.Count==5,"queued elegy awarded stars or requested a later card too soon");
        t.Settle(HandOutcome.Entered,CardZone.Hand);
        Require(t.Buff(Light)==2&&t.Requests.Count==6,"first entered curse did not advance elegy once");
        t.Settle(HandOutcome.Routed,CardZone.DrawPile);
        Require(t.Buff(Light)==4&&t.Requests.Count==7,"full hand routed curse did not advance elegy once");
        t.Settle(HandOutcome.Rejected,CardZone.Generated);
        Require(t.Buff(Light)==4&&!t.Waiting&&t.Requests.Skip(4).All(r=>r.Item1=="native-curse"),"elegy drew a hidden row or retried a rejected curse");

        var fallback=new CardGrantTurn(respond);
        // A native definition still resolves even if the current table has no visible Curse-tagged row.
        fallback.Catalog.Add(Definition("*hidden","隐",tag:"Curse"));
        fallback.Catalog.Add(Definition("cursecard_2","诅咒"));
        fallback.Send(CareerMoment.Card,"Terrias_terrias_morning_star_elegy");
        Require(fallback.Requests.Single().Item1=="cursecard_2","elegy did not resolve an available built-in fallback");
        fallback.Settle(HandOutcome.NeedsReconciliation,CardZone.Generated);
        Require(fallback.Requests.Count==1&&fallback.Buff(Light)==0,"elegy advanced an ambiguous original");

        var reverse=new CardGrantTurn(respond);
        reverse.AddCurse("ice","cursecard_2",1,1,true);
        reverse.Send(CareerMoment.CardPrepared,"Terrias_terrias_reverse_formula");
        Require(reverse.Usable==false,"frozen-only hand can still prepare reversal");
        reverse.AddCurse("last","unlisted-curse",4,0);
        reverse.AddCurse("unburned","cursecard_11",3,4);
        reverse.AddCurse("first","cursecard_2",2,3);
        reverse.Send(CareerMoment.CardPrepared,"Terrias_terrias_reverse_formula");
        Require(reverse.Usable==true,"an unfrozen runtime-tagged curse was missing from prepared options");
        reverse.Send(CareerMoment.Card,"Terrias_terrias_reverse_formula");
        Require(reverse.Attempted.SequenceEqual(new[]{"first","unburned","last"}),"reversal followed click order, used a frozen original, or skipped a selected card");
        Require(reverse.Buff(Light)==7&&reverse.WritesTo(Light)==1&&reverse.Buff("buff_VowPower")==1,
            "reversal ignored runtime tier, paid an unsuccessful burn, or split the aggregate starlight reward");
        var legacy=new CardGrantTurn(respond);
        legacy.AddCurse("legacy","SunExp_cursecard_*cursecard_2",0,2);
        legacy.AddCurse("foreign","Other_cursecard_cursecard_2",1,2);
        legacy.Send(CareerMoment.Card,"Terrias_terrias_reverse_formula");
        Require(legacy.Buff(Light)==6&&legacy.Buff("buff_VowPower")==2,"legacy and third-party curse identities were mixed");
    }

    private static CareerCardDefinition Definition(string id,string name,string? tag=null)=>
        new(id,name,1,tag==null?Array.Empty<string>():new[]{tag},new[]{name},true);

    private sealed class CardGrantTurn : Turn,ICareerHandEntryTurn
    {
        internal readonly List<CareerCardDefinition> Catalog=new();
        internal readonly List<(string,string?)> Requests=new();
        internal readonly List<string> Attempted=new();
        private readonly Dictionary<string,int> rarity=new();
        private Action<ICareerBoardTurn,HandEntryLine>? done;
        private int health=100;
        internal bool Waiting=>done!=null;
        internal bool? Usable;
        internal CardGrantTurn(Action<ICareerTurn> respond):base(respond){Piles.Clear();}
        public override int Health=>health;
        public override int MaxHealth=>100;
        public override void ChangeHealth(int amount)=>health+=amount;
        public override IReadOnlyList<CombatCardView> Cards()=>Piles;
        public override IReadOnlyList<CareerCardDefinition> Definitions(string? tag)=>Catalog.Where(d=>tag==null||d.Tags.Contains(tag)).ToArray();
        public override CareerCardDefinition? CardInfo(string id)=>Catalog.FirstOrDefault(d=>d.Id==id);
        public override string DrawRandom(string pool,IReadOnlyList<RandomCandidate> candidates)=>candidates.First().Id;
        public override void SetUsable(bool usable)=>Usable=usable;
        public void GenerateToHand(string definition,string? tag,Action<ICareerBoardTurn,HandEntryLine> settled)
        {
            Require(!Waiting,"a second original was submitted during the first hand entry");
            Requests.Add((definition,tag));
            done=settled;
        }
        internal void Settle(HandOutcome outcome,CardZone destination)
        {
            var finish=done??throw new InvalidOperationException("Expected pending generation");
            done=null;
            string? physical=destination==CardZone.Generated?null:"generated-"+Requests.Count;
            var line=(HandEntryLine)Activator.CreateInstance(typeof(HandEntryLine),BindingFlags.Instance|BindingFlags.NonPublic,
                null,new object?[]{physical,Requests.Last().Item1,CardZone.Generated,destination,outcome,"",null},null)!;
            finish(this,line);
        }
        internal void AddCurse(string instance,string id,int position,int tier,bool frozen=false)
        {
            Piles.Add(new CombatCardView(instance,id,Player,CardZone.Hand,position,frozen?new[]{"Curse","Froze"}:new[]{"Curse"}));
            rarity[instance]=tier;
        }
        public override void ChooseCards(CardSelectionRequest request,Func<CombatCardView,bool> eligible,
            Action<ICareerBoardTurn,CardSelectionResult> complete,bool requireOriginalTarget=false,
            Func<IReadOnlyList<CombatCardView>,IEnumerable<string>>? automatic=null)
        {
            var shown=Piles.Where(eligible).ToArray();
            var selected=shown.OrderByDescending(card=>card.Position).ToArray();
            var result=(CardSelectionResult)Activator.CreateInstance(typeof(CardSelectionResult),BindingFlags.Instance|BindingFlags.NonPublic,
                null,new object[]{false,selected,shown,shown},null)!;
            complete(this,result);
        }
        public bool TryBurnHandCard(string instance,string definition,Func<CombatCardView,bool> eligible,out int tier)
        {
            Require(Buff(Light)==0&&Buff("buff_VowPower")==0,"reversal paid before the remaining burns");
            var card=Piles.Single(c=>c.InstanceId==instance);
            Require(eligible(card)&&card.NativeId==definition,"reversal lost the accepted physical identity");
            tier=rarity[instance];Attempted.Add(instance);
            return instance!="unburned"&&Piles.Remove(card);
        }
    }
}
