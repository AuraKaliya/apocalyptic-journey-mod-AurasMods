#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Cards
{
    internal sealed class CardRecord
    {
        internal string Id="", Definition="", AdventureId="", NativeInstance="";
        internal CardZone Zone;
        internal int Position, Baseline, Extra;
        internal string[] Tags=Array.Empty<string>();
        internal bool Usable=true, NeedsTarget, InBattleDeck;
        internal string[] Targets=Array.Empty<string>();
        internal CardRecord Capture()
        {
            var copy=(CardRecord)MemberwiseClone();
            if(Targets.Length>0)copy.Targets=(string[])Targets.Clone();
            if(Tags.Length>0)copy.Tags=(string[])Tags.Clone();
            return copy;
        }
        internal int NativeThreshold => Math.Max(0,Baseline+Extra);
        internal int NativeDebit => Math.Max(0,Math.Min(Baseline,4)+Extra);
    }

    internal sealed class CardBoard
    {
        internal string Save="", Turn="";
        internal int Capacity, Energy;
        internal bool Playable;
        internal List<CardRecord> Cards=new List<CardRecord>();
        internal readonly List<CardRecord> BetweenZones=new();
        internal bool RosterComplete=true;
        internal int Vacancies => Math.Max(0,Capacity-Cards.Count(c=>c.Zone==CardZone.Hand || c.Zone==CardZone.QueuedHand));
        internal CardRecord? Find(string? instance) => Cards.FirstOrDefault(c=>c.Id==instance);
        // Board revisions are local, not persisted identifiers. Compare the same
        // observable values directly and retain a detached copy only on change.
        internal bool Matches(CardBoard previous)
        {
            if(Save!=previous.Save||Turn!=previous.Turn||Capacity!=previous.Capacity||Energy!=previous.Energy||
                Playable!=previous.Playable||RosterComplete!=previous.RosterComplete)return false;
            return Equal(Cards,previous.Cards)&&Equal(BetweenZones,previous.BetweenZones);
        }
        private static bool Equal(List<CardRecord> left,List<CardRecord> right)
        {
            if(left.Count!=right.Count)return false;
            for(int i=0;i<left.Count;i++)
            {
                var a=left[i];var b=right[i];
                if(a.Id!=b.Id||a.Zone!=b.Zone||a.InBattleDeck!=b.InBattleDeck||a.Definition!=b.Definition||
                    a.Position!=b.Position||a.Baseline!=b.Baseline||a.Extra!=b.Extra||a.Usable!=b.Usable||
                    !a.Targets.AsSpan().SequenceEqual(b.Targets)||!a.Tags.AsSpan().SequenceEqual(b.Tags))return false;
            }
            return true;
        }
        internal CardBoard CaptureRevision()
        {
            var copy=new CardBoard{Save=Save,Turn=Turn,Capacity=Capacity,Energy=Energy,Playable=Playable,RosterComplete=RosterComplete};
            foreach(var card in Cards)copy.Cards.Add(card.Capture());
            foreach(var card in BetweenZones)copy.BetweenZones.Add(card.Capture());
            return copy;
        }
    }

    internal sealed class CostLedger
    {
        private sealed class Declaration
        {
            internal string Provider="", Turn="";
            internal CostModifierSpec Spec=null!;
            internal long Revision;
            internal string[]? Pinned;
            internal string Key=>Provider+"/"+Spec.LocalId;
            internal bool Matches(CardRecord card,string? intent)
            {
                if (Spec.PlayIntentId!=null && Spec.PlayIntentId!=intent) return false;
                if (Pinned!=null && !Pinned.Contains(Spec.Lifetime==CostLifetime.Run?card.AdventureId:card.Id,StringComparer.Ordinal)) return false;
                switch (Spec.Selector)
                {
                    case CostSelector.AdventureInstance: return card.AdventureId==Spec.Match;
                    case CostSelector.BattleInstance: return card.Id==Spec.Match;
                    case CostSelector.Definition: return card.Definition==Spec.Match;
                    case CostSelector.Tag: return card.Tags.Contains(Spec.Match,StringComparer.Ordinal);
                    default: return true;
                }
            }
        }
        private readonly Dictionary<string,Declaration> active=new Dictionary<string,Declaration>(StringComparer.Ordinal);
        private readonly Dictionary<string,Declaration[]> lastValid=new Dictionary<string,Declaration[]>(StringComparer.Ordinal);
        private readonly Dictionary<string,CostConsumption> reservations=new Dictionary<string,CostConsumption>(StringComparer.Ordinal);
        private readonly List<CostConsumption> history=new List<CostConsumption>();
        private readonly HashSet<string> runSpends=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string,Dictionary<string,long>> inherited=new Dictionary<string,Dictionary<string,long>>(StringComparer.Ordinal);
        private static string EvidenceKey(string play,string provider,string local)=>play+"/"+provider+"/"+local;
        private readonly string root,owner;
        private string save="";
        internal long Epoch {get;private set;}
        internal CostLedger(string root,string owner) { this.root=root;this.owner=owner; }
        private string FileFor(string identity)=>Path.Combine(root,"Combat","CardCosts",AtomicFileStore.Key(owner+"\n"+identity)+".json");

        internal void Observe(CardBoard board)
        {
            if (board.Save!=save)
            {
                string nextSave=board.Save;string path=FileFor(nextSave);
                var loaded=new Dictionary<string,Declaration>(StringComparer.Ordinal);
                var loadedHistory=new List<CostConsumption>();
                long nextEpoch=checked(Epoch+1);
                if (nextSave.Length!=0 && File.Exists(path))
                {
                    var file=JObject.Parse(File.ReadAllText(path));
                    if ((int?)file["schema"]!=1 || (string?)file["owner"]!=owner || (string?)file["save"]!=nextSave || !(file["rows"] is JArray))
                        throw new InvalidDataException("Unrecognized run cost archive "+path);
                    foreach (JObject row in (JArray)file["rows"]!)
                    {
                        var s=row["spec"]!.ToObject<CostModifierSpec>()!;
                        // Fixed is published under its property name, while the public constructor takes fixedValue.
                        s=new CostModifierSpec(s.LocalId,s.Lifetime,s.Target,s.Selector,s.Match,s.Add,s.Multiplier,
                            (int?)row["spec"]!["Fixed"],s.Priority,s.Lower,s.Upper,s.PlayIntentId,s.NextAcceptedPlay,s.CurrentMatchesOnly);
                        if (!Valid(s).IsSuccess || s.Lifetime!=CostLifetime.Run) throw new InvalidDataException("Invalid run cost declaration.");
                        var d=new Declaration{Provider=(string)row["provider"]!,Spec=s,Revision=(long)row["revision"]!,
                            Pinned=row["pinned"]?.Type==JTokenType.Array?row["pinned"]!.ToObject<string[]>():null};
                        if(string.IsNullOrWhiteSpace(d.Provider)||d.Revision<1)throw new InvalidDataException("Invalid provider or revision in run cost archive.");
                        loaded.Add(d.Key,d);nextEpoch=Math.Max(nextEpoch,d.Revision);
                    }
                    if(file["consumption"]!=null && !(file["consumption"] is JArray))throw new InvalidDataException("Invalid run cost payment evidence.");
                    foreach(JObject payment in file["consumption"] as JArray??new JArray())
                    {
                        var receipt=new CostConsumption((string)payment["provider"]!,(string)payment["id"]!,(long)payment["revision"]!,
                            (string)payment["card"]!,(string)payment["play"]!,(bool)payment["pending"]!);
                        if(string.IsNullOrWhiteSpace(receipt.Provider)||string.IsNullOrWhiteSpace(receipt.LocalId)||string.IsNullOrWhiteSpace(receipt.PlayId)||
                            string.IsNullOrWhiteSpace(receipt.BattleCardId)||receipt.Declaration.Value<1)throw new InvalidDataException("Invalid original run payment identity.");
                        loadedHistory.Add(receipt);nextEpoch=Math.Max(nextEpoch,receipt.Declaration.Value);
                    }
                }
                active.Clear();foreach(var pair in loaded)active.Add(pair.Key,pair.Value);
                reservations.Clear();history.Clear();runSpends.Clear();
                foreach(var payment in loadedHistory)
                {
                    var key=payment.Provider+"/"+payment.LocalId;
                    if(payment.NeedsReconciliation)reservations.Add(key,payment);else history.Add(payment);
                    runSpends.Add(EvidenceKey(payment.PlayId,payment.Provider,payment.LocalId));
                }
                lastValid.Clear();inherited.Clear();save=nextSave;Epoch=nextEpoch;
            }
            foreach (var d in active.Values.Where(x=>x.Spec.Lifetime==CostLifetime.Turn && x.Turn!=board.Turn).ToArray())
            { active.Remove(d.Key);Epoch++; }
        }
        private void Persist()
        {
            var rows=active.Values.Where(x=>x.Spec.Lifetime==CostLifetime.Run).OrderBy(d=>d.Key,StringComparer.Ordinal)
                .Select(d=>new {provider=d.Provider,spec=d.Spec,revision=d.Revision,pinned=d.Pinned});
            var consumption=history.Concat(reservations.Values).Where(x=>runSpends.Contains(EvidenceKey(x.PlayId,x.Provider,x.LocalId))).Select(x=>new {
                provider=x.Provider,id=x.LocalId,revision=x.Declaration.Value,card=x.BattleCardId,play=x.PlayId,pending=x.NeedsReconciliation});
            string file=FileFor(save);
            AtomicFileStore.Write(file,System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new {schema=1,owner,save,rows,consumption})));
        }
        internal IReadOnlyList<CardCostContribution> List() => active.Values.OrderBy(d=>d.Key,StringComparer.Ordinal)
            .Select(d=>new CardCostContribution(d.Provider,d.Spec,d.Revision)).ToArray();
        internal IReadOnlyList<CostConsumption> Consumption()=>history.Concat(reservations.Values).ToArray();
        internal static bool SameQuoteSources(CardCostQuote first,CardCostQuote second)
        {
            static IEnumerable<string> Sources(CardCostQuote quote)=>quote.Contributions.OrderBy(c=>c.Provider,StringComparer.Ordinal)
                .ThenBy(c=>c.Spec.LocalId,StringComparer.Ordinal).Select(c=>JsonConvert.SerializeObject(new{c.Provider,Revision=c.Revision.Value,c.Spec}));
            return Sources(first).SequenceEqual(Sources(second),StringComparer.Ordinal)&&first.Conflicts.SequenceEqual(second.Conflicts,StringComparer.Ordinal);
        }
        internal static Result<Unit> Valid(CostModifierSpec? spec)
        {
            if (spec==null || string.IsNullOrWhiteSpace(spec.LocalId) || spec.LocalId.Contains("/") || spec.Multiplier<0 ||
                !Enum.IsDefined(typeof(CostLifetime),spec.Lifetime) || !Enum.IsDefined(typeof(CostSelector),spec.Selector) ||
                !Enum.IsDefined(typeof(CostTarget),spec.Target) || spec.Selector!=CostSelector.All && string.IsNullOrEmpty(spec.Match) ||
                spec.Lower.HasValue && spec.Upper.HasValue && spec.Lower>spec.Upper ||
                spec.Lifetime==CostLifetime.Play && (string.IsNullOrEmpty(spec.PlayIntentId)==!spec.NextAcceptedPlay) ||
                spec.Lifetime!=CostLifetime.Play && spec.PlayIntentId!=null ||
                spec.Lifetime==CostLifetime.Run && spec.Selector==CostSelector.BattleInstance)
                return Fail(CoreErrorCode.InvalidInput,"Invalid cost identity, selector, duration or bounds.");
            return Ok();
        }
        internal Result<Unit> Check(string provider,string id,CostModifierSpec? spec,Revision? expected)
        {
            if (spec!=null) {var valid=Valid(spec); if (!valid.IsSuccess) return valid;}
            bool found=active.TryGetValue(provider+"/"+id,out var current);
            if(reservations.ContainsKey(provider+"/"+id))return Fail(CoreErrorCode.Conflict,"A physical play is holding this declaration.");
            if (expected.HasValue)
                return found && current!.Revision==expected.Value.Value?Ok():Fail(CoreErrorCode.StaleRevision,"The cost declaration changed or disappeared.");
            if (found && JsonConvert.SerializeObject(current!.Spec)!=JsonConvert.SerializeObject(spec))
                return Fail(CoreErrorCode.Conflict,"Cost identity has a different declaration; use explicit update.");
            return Ok();
        }
        internal void Change(string provider,string id,CostModifierSpec? spec,Revision? expected,CardBoard board)
        {
            string key=provider+"/"+id;
            active.TryGetValue(key,out var prior);
            if (spec!=null && prior!=null && JsonConvert.SerializeObject(prior.Spec)==JsonConvert.SerializeObject(spec)) return;
            if (spec==null) active.Remove(key);
            else
            {
                var d=new Declaration{Provider=provider,Spec=spec,Revision=++Epoch,Turn=board.Turn};
                if (spec.CurrentMatchesOnly) d.Pinned=board.Cards.Where(c=>d.Matches(c,spec.PlayIntentId))
                    .Select(c=>spec.Lifetime==CostLifetime.Run?c.AdventureId:c.Id).Where(s=>!string.IsNullOrEmpty(s)).Distinct().ToArray();
                active[key]=d;
            }
            if (spec==null) Epoch++;
            try { if (prior?.Spec.Lifetime==CostLifetime.Run || spec?.Lifetime==CostLifetime.Run) Persist(); }
            catch { if (prior==null) active.Remove(key);else active[key]=prior;Epoch++;throw; }
        }
        internal bool Reserve(CardCostQuote quote,string play)
        {
            var uses=quote.Contributions.Where(c=>c.Revision.Value>0 && (c.Spec.Lifetime==CostLifetime.Play || c.Spec.NextAcceptedPlay)).ToArray();
            if(uses.Any(c=>reservations.ContainsKey(c.Provider+"/"+c.Spec.LocalId) ||
                !active.TryGetValue(c.Provider+"/"+c.Spec.LocalId,out var live) || live.Revision!=c.Revision.Value))return false;
            foreach(var used in uses)reservations.Add(used.Provider+"/"+used.Spec.LocalId,
                new CostConsumption(used.Provider,used.Spec.LocalId,used.Revision.Value,quote.InstanceId,play,true));
            if(uses.Any(c=>c.Spec.Lifetime==CostLifetime.Run))
            {
                foreach(var used in uses.Where(x=>x.Spec.Lifetime==CostLifetime.Run))runSpends.Add(EvidenceKey(play,used.Provider,used.Spec.LocalId));
                try{Persist();}catch{foreach(var u in uses){reservations.Remove(u.Provider+"/"+u.Spec.LocalId);runSpends.Remove(EvidenceKey(play,u.Provider,u.Spec.LocalId));}throw;}
            }
            if(uses.Length!=0)Epoch++;return true;
        }
        internal void Denied(CardCostQuote quote,string play)
        {
            bool changed=false;
            foreach(var used in quote.Contributions)
            {
                string key=used.Provider+"/"+used.Spec.LocalId;
                if(reservations.TryGetValue(key,out var item) && item.PlayId==play){reservations.Remove(key);changed=true;}
                if(used.Spec.Lifetime==CostLifetime.Play && used.Spec.PlayIntentId!=null && used.Spec.PlayIntentId==quote.IntentId &&
                    active.TryGetValue(key,out var activeItem) && activeItem.Revision==used.Revision.Value){active.Remove(key);changed=true;}
            }
            if(changed)
            {
                Epoch++;bool wrote=false;
                foreach(var used in quote.Contributions)wrote|=runSpends.Remove(EvidenceKey(play,used.Provider,used.Spec.LocalId));
                if(wrote)Persist();
            }
        }
        internal void Accepted(CardCostQuote quote,string play)
        {
            foreach (var used in quote.Contributions.Where(c=>c.Spec.Lifetime==CostLifetime.Play||c.Spec.NextAcceptedPlay))
                if (active.TryGetValue(used.Provider+"/"+used.Spec.LocalId,out var item) && item.Revision==used.Revision.Value)
                {
                    active.Remove(item.Key);reservations.Remove(item.Key);
                    history.Add(new CostConsumption(used.Provider,used.Spec.LocalId,used.Revision.Value,quote.InstanceId,play,false));
                    Epoch++;
                }
            if(quote.Contributions.Any(d=>runSpends.Contains(EvidenceKey(play,d.Provider,d.Spec.LocalId))))Persist();
        }
        internal void CloseBattle()
        {
            foreach(var d in active.Values.Where(x=>x.Spec.Lifetime!=CostLifetime.Run).ToArray()){active.Remove(d.Key);reservations.Remove(d.Key);}
            history.RemoveAll(x=>!runSpends.Contains(EvidenceKey(x.PlayId,x.Provider,x.LocalId)));
            lastValid.Clear();inherited.Clear();Epoch++;
        }
        internal Result<Dictionary<string,long>> FreezeInheritance(string provider,CardRecord original,IReadOnlyList<string> names)
        {
            var selected=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(string name in names)
            {
                if(string.IsNullOrWhiteSpace(name)||!active.TryGetValue(provider+"/"+name,out var d) || reservations.ContainsKey(d.Key) ||
                    d.Spec.Selector!=CostSelector.BattleInstance&&d.Spec.Selector!=CostSelector.AdventureInstance ||
                    !Matches(d,original,d.Spec.PlayIntentId))return Result<Dictionary<string,long>>.Failure(CoreErrorCode.NotAuthorized,"Unknown, foreign, or inapplicable copy inheritance: "+name);
                selected.Add(d.Key,d.Revision);
            }
            return Result<Dictionary<string,long>>.Success(selected);
        }
        internal void Inherit(string id,Dictionary<string,long>? frozen)
        {if(frozen!=null&&frozen.Count!=0){inherited[id]=new Dictionary<string,long>(frozen,StringComparer.Ordinal);Epoch++;}}
        private bool Matches(Declaration d,CardRecord card,string? intent)=>d.Matches(card,intent) ||
            (d.Spec.PlayIntentId==null||d.Spec.PlayIntentId==intent) && inherited.TryGetValue(card.Id,out var copy) && copy.TryGetValue(d.Key,out var rev) && rev==d.Revision;

        // Copy ongoing changes by definition separately from fixed costs of physical cards.
        // Never copy reservations for the original player's next action.
        internal static bool IsBattleDefinitionAdd(CostModifierSpec spec)=>
            spec.Lifetime==CostLifetime.Battle&&spec.Selector==CostSelector.Definition&&!string.IsNullOrEmpty(spec.Match)&&
            spec.Target==CostTarget.Both&&spec.Multiplier==1&&spec.Fixed==null&&spec.Lower==null&&spec.Upper==null&&
            !spec.CurrentMatchesOnly&&!spec.NextAcceptedPlay&&spec.PlayIntentId==null;
        internal IEnumerable<(string Provider,CostModifierSpec Rule)> BattleDefinitionAdds()=>
            active.Values.Where(d=>IsBattleDefinitionAdd(d.Spec)).Select(d=>(d.Provider,d.Spec));
        internal int? SnapshotFixedCost(CardRecord card)
        {
            var rules=active.Values.Where(d=>d.Spec.Selector==CostSelector.BattleInstance&&d.Spec.Lifetime==CostLifetime.Battle&&
                d.Spec.Target==CostTarget.Both&&d.Spec.Fixed.HasValue&&!d.Spec.NextAcceptedPlay&&d.Spec.PlayIntentId==null&&
                !reservations.ContainsKey(d.Key)&&Matches(d,card,null)).ToArray();
            if(rules.Length==0)return null;
            if(Evaluate(0,rules,out int cost))return cost;
            throw new InvalidOperationException("实牌固定费用冲突，无法确定队友快照。");
        }
        internal Func<CardRecord,CardCostQuote,IReadOnlyList<CardCostContribution>>? CareerPrices;
        internal CardCostQuote Quote(ScopeRef battle,OwnerRef player,CardBoard board,CardRecord card,string? intent,Revision revision,IEnumerable<CardCostContribution>? temporary=null)
        {
            var incoming=temporary?.ToArray()??Array.Empty<CardCostContribution>();
            var baseQuote=Calculate(battle,player,board,card,intent,revision,temporary==null?null:incoming);
            var prices=CareerPrices?.Invoke(card,baseQuote);
            return prices==null||prices.Count==0?baseQuote:Calculate(battle,player,board,card,intent,revision,incoming.Concat(prices));
        }
        private CardCostQuote Calculate(ScopeRef battle,OwnerRef player,CardBoard board,CardRecord card,string? intent,Revision revision,IEnumerable<CardCostContribution>? temporary)
        {
            var ephemeral=(temporary??Array.Empty<CardCostContribution>()).Select(c=>new Declaration{Provider=c.Provider,Spec=c.Spec,Revision=0});
            var matches=active.Values.Where(d=>!reservations.ContainsKey(d.Key) && Matches(d,card,intent)).Concat(ephemeral.Where(d=>d.Matches(card,intent)))
                .OrderBy(d=>d.Key,StringComparer.Ordinal).ToArray();
            var conflicts=new List<string>();
            var applied=new Dictionary<string,Declaration>(StringComparer.Ordinal);
            int Column(CostTarget column,int baseline)
            {
                var selected=matches.Where(d=>d.Spec.Target==CostTarget.Both || d.Spec.Target==column).ToArray();
                string key=card.Id+"/"+column;
                if (!Evaluate(baseline,selected,out int value))
                {
                    conflicts.Add(column+":"+string.Join(",",selected.Select(d=>d.Key)));
                    selected=lastValid.TryGetValue(key,out var prior)?prior.Where(d=>!reservations.ContainsKey(d.Key) && active.TryGetValue(d.Key,out var live) &&
                        (d.Spec.Lifetime!=CostLifetime.Play || d.Revision==live.Revision) && Matches(d,card,intent) && Matches(live,card,intent)).ToArray():Array.Empty<Declaration>();
                    if (!Evaluate(baseline,selected,out value)) {selected=Array.Empty<Declaration>();value=baseline;}
                }
                else if(temporary==null)lastValid[key]=selected;
                foreach (var d in selected) applied[d.Key]=d;
                return value;
            }
            int threshold=Column(CostTarget.Threshold,card.NativeThreshold),debit=Column(CostTarget.Debit,card.NativeDebit);
            var align=matches.Where(d=>d.Spec.Target==CostTarget.AlignToDebit || d.Spec.Target==CostTarget.AlignToThreshold).ToArray();
            string alignKey=card.Id+"/align";
            if(align.Select(d=>d.Spec.Target).Distinct().Count()>1)
            {conflicts.Add("Align:"+string.Join(",",align.Select(d=>d.Key)));align=lastValid.TryGetValue(alignKey,out var prior)?prior.Where(d=>
                !reservations.ContainsKey(d.Key) && active.TryGetValue(d.Key,out var live) && (d.Spec.Lifetime!=CostLifetime.Play || d.Revision==live.Revision) &&
                Matches(d,card,intent) && Matches(live,card,intent)).ToArray():Array.Empty<Declaration>();}
            else if(temporary==null)lastValid[alignKey]=align;
            if(align.Length!=0)
            {
                foreach(var d in align) applied[d.Key]=d;
                if(align[0].Spec.Target==CostTarget.AlignToDebit)threshold=debit;else debit=threshold;
            }
            return new CardCostQuote(battle,player,card.Id,intent,revision,card.NativeThreshold,card.NativeDebit,threshold,debit,
                board.Energy,applied.Values.OrderBy(d=>d.Key,StringComparer.Ordinal).Select(d=>new CardCostContribution(d.Provider,d.Spec,d.Revision)),conflicts);
        }
        private static bool Evaluate(int baseline,Declaration[] ds,out int value)
        {
            value=baseline;
            try
            {
                decimal x=baseline+ds.Sum(d=>(decimal)d.Spec.Add);
                foreach(var d in ds)x*=d.Spec.Multiplier;
                x=decimal.Truncate(x);
                var fixedItems=ds.Where(d=>d.Spec.Fixed.HasValue).ToArray();
                if(fixedItems.Length>0)
                {
                    int top=fixedItems.Max(d=>d.Spec.Priority);
                    var winners=fixedItems.Where(d=>d.Spec.Priority==top).Select(d=>d.Spec.Fixed!.Value).Distinct().ToArray();
                    if(winners.Length!=1)return false;
                    x=winners[0];
                }
                int low=Math.Max(0,ds.Select(d=>d.Spec.Lower??0).DefaultIfEmpty(0).Max());
                int high=ds.Select(d=>d.Spec.Upper??int.MaxValue).DefaultIfEmpty(int.MaxValue).Min();
                if(low>high)return false;
                value=(int)Math.Min(high,Math.Max(low,x));return true;
            }
            catch(OverflowException){return false;}
        }
        internal static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        internal static Result<Unit> Fail(CoreErrorCode code,string text)=>Result<Unit>.Failure(code,text);
    }
}
