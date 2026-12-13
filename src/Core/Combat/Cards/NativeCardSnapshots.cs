#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;

namespace Aura.Core.Combat.Cards
{
    /// <summary>Complete selection-time state of one native battle card. The definition row and variables are frozen,
    /// the compiled script delegates stay available, the enchantment is copied and the effective tags were sampled.
    /// The state is owned by Core, belongs to one battle scope and never turns back into the original instance.</summary>
    internal sealed class NativeCardState
    {
        internal readonly string Definition;
        internal readonly string SourceInstance;
        internal string Origin="";
        internal readonly string[] Tags;
        internal readonly DataConfig State;
        internal readonly DataConfig? Enchant;
        internal readonly ScopeRef? Battle;
        internal NativeCardState(string definition,string sourceInstance,string[] tags,DataConfig state,DataConfig? enchant,ScopeRef? battle)
        {
            Definition=definition;
            SourceInstance=sourceInstance;
            Tags=tags??Array.Empty<string>();
            State=state;
            Enchant=enchant;
            Battle=battle;
        }
    }

    internal sealed partial class NativeCombatCards
    {
        private sealed class PreparedCard
        {
            internal DataConfig Data=null!;
            internal string Definition="",Origin="";
            internal string[] Tags=Array.Empty<string>();
            internal ScopeRef Battle;
            internal DataConfig? Enchant;
            internal string? EnchantKey;
        }
        private static readonly char[] TagSeparators={'|',',','，',' ',';','；'};
        private readonly Dictionary<string,PreparedCard> prepared=new Dictionary<string,PreparedCard>(StringComparer.Ordinal);

        // Samples one live physical battle card. Nothing on the original card or the battle zones is written:
        // only observation state (known identities and pile slots) is refreshed through the ordinary board read.
        internal NativeCardState? Capture(string physical)
        {
            if(string.IsNullOrWhiteSpace(physical))return null;
            try
            {
                var battle=world.Current;
                if(!battle.HasValue || !IsLocalBattle(world.Player))return null;
                var deck=FightCardManager.Instance;
                if(deck==null || UI==null)return null;
                var board=Read(world.Player);
                var row=board.Find(physical);
                if(row==null)return null;
                if(row.Zone is not (CardZone.Hand or CardZone.DrawPile or CardZone.Discard or CardZone.Preemptive))return null;
                if(!known.TryGetValue(physical,out var data) || data==null)return null;
                var definition=Definition(data);
                if(string.IsNullOrEmpty(definition))return null;
                var tags=EffectiveTagSet(physical,data,ControlById(physical)).OrderBy(tag=>tag,StringComparer.Ordinal).ToArray();
                var frozen=FrozenCopy(data);
                if(frozen==null)return null;
                DataConfig? enchant=null;
                if(!string.IsNullOrEmpty(data.InstanceID) && RoleTable.Instance?.enchasedDict is {} enchants &&
                    enchants.TryGetValue(data.InstanceID,out var live) && live!=null)
                {
                    enchant=FrozenCopy(live);
                    if(enchant==null)return null;
                }
                var state=new NativeCardState(definition,physical,tags,frozen,enchant,battle)
                {Origin=prepared.TryGetValue(physical,out var parent)?parent.Origin:physical};
                Diag.For(world.Log,"combat.card-snapshot-captured")?.Write(("instance",physical),("definition",definition),
                    ("tags",tags.Length),("enchant",enchant!=null),("battle",battle.Value.InstanceId));
                return state;
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-capture-failed")?.Write(("instance",physical),("reason",error.GetBaseException()));
                return null;
            }
        }

        // Materializes one independent battle card from a frozen state: a new DataConfig, a new battle instance
        // identity and, when sampled, a temporary native enchantment registration for that identity. The original
        // may already be gone; the same state can be materialized repeatedly and every copy owns its own data,
        // variables and script executor. The returned physical id has not entered any zone yet.
        internal string? Materialize(NativeCardState state)
        {
            if(state==null)return null;
            try
            {
                var battle=world.Current;
                if(!battle.HasValue || !state.Battle.HasValue || !battle.Value.Equals(state.Battle.Value))return null;
                if(!IsLocalBattle(world.Player))return null;
                world.EnsurePreparedScope();
                PurgePreparedExcept(battle.Value);
                var copy=FrozenCopy(state.State);
                if(copy==null)return null;
                if(string.IsNullOrEmpty(copy.InstanceID))copy.Vars["InstanceID"]=Guid.NewGuid().ToString("N");
                DataConfig? enchant=null;string enchantKey=copy.InstanceID;
                if(state.Enchant!=null)
                {
                    var role=RoleTable.Instance;
                    if(role?.enchasedDict==null)return null;
                    enchant=FrozenCopy(state.Enchant);
                    if(enchant==null)return null;
                    try{Aura.Core.NativeEnchantmentBindings.Attach(role,enchantKey,enchant!);}
                    catch(Exception error)
                    {
                        Diag.For(world.Log,"combat.card-enchant-attach-failed")?.Write(("instance",enchantKey),("reason",error.GetBaseException()));
                        return null;
                    }
                }
                // Only this new DataConfig belongs to us. Preserve the effective snapshot for native pile readers.
                RegisterNativeTags(copy,state.Tags);
                string physical;
                try{physical=Identity(copy);}
                catch(Exception error)
                {
                    RemoveNativeTags(copy);
                    ReleaseEnchant(enchantKey,enchant);
                    Diag.For(world.Log,"combat.card-materialize-failed")?.Write(("definition",state.Definition),("reason",error.GetBaseException()));
                    return null;
                }
                prepared[physical]=new PreparedCard{Data=copy,Origin=state.Origin,Definition=state.Definition,Tags=state.Tags.ToArray(),Battle=state.Battle.Value,Enchant=enchant,EnchantKey=enchant==null?null:enchantKey};
                Diag.For(world.Log,"combat.card-snapshot-materialized")?.Write(("source",state.SourceInstance),("definition",state.Definition),
                    ("instance",physical),("enchant",enchant!=null),("battle",state.Battle.Value.InstanceId));
                return physical;
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-materialize-failed")?.Write(("definition",state.Definition),("reason",error.GetBaseException()));
                return null;
            }
        }

        // Effective tags of one physical battle card. A materialized copy which has not entered any zone yet still
        // reports the sampled tags plus the career overlay staged for it, so callers can decide which tags to add.
        // The public-to-Core name stays an extension method: NativeCombatCards already carries a Harmony-patched
        // static EffectiveTags overload and any same-name member would make Harmony's by-name lookup ambiguous.
        internal IReadOnlyList<string> EffectiveTagsOf(string physical)
        {
            if(string.IsNullOrWhiteSpace(physical))return Array.Empty<string>();
            try
            {
                if(!known.TryGetValue(physical,out var data) || data==null)return Array.Empty<string>();
                return EffectiveTagSet(physical,data,ControlById(physical)).OrderBy(tag=>tag,StringComparer.Ordinal).ToArray();
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-tags-failed")?.Write(("instance",physical),("reason",error.GetBaseException()));
                return Array.Empty<string>();
            }
        }

        // Releases a materialized copy which never reached a zone. A copy that already entered the battle keeps its
        // data, its native identity and its enchantment until the battle ends; calling this repeatedly is harmless.
        internal void Forget(string physical)
        {
            if(string.IsNullOrWhiteSpace(physical))return;
            try
            {
                if(!prepared.TryGetValue(physical,out var card))return;
                if(IsRebound(physical,card) || StillBound(card.Data))return;
                prepared.Remove(physical);
                ReleasePreparedCard(physical,card);
                Diag.For(world.Log,"combat.card-snapshot-forgotten")?.Write(("instance",physical),("definition",card.Definition));
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-forget-failed")?.Write(("instance",physical),("reason",error.GetBaseException()));
            }
        }

        // A generated template and its descendants retain the same role binding but have distinct physical identities.
        internal bool IsIssuedOrCopied(ScopeRef battle,string origin,DataConfig issued,string physical,DataConfig data)
        {
            if(origin==physical)return IsIssuedOriginal(issued,physical,data);
            return prepared.TryGetValue(physical,out var card)&&card.Battle.Equals(battle)&&card.Origin==origin&&
                card.Definition==Definition(issued)&&known.TryGetValue(physical,out var live)&&ReferenceEquals(live,data);
        }
        internal void AppendPreparedTag(ScopeRef battle,string physical,string tag)
        {
            if(!prepared.TryGetValue(physical,out var card)||!card.Battle.Equals(battle))return;
            var deck=FightCardManager.Instance;
            if(deck!=null&&deck.CardTags.TryGetValue(card.Data,out var tags))tags.Add(tag);
        }
        internal bool PreparedAvailable(string physical,string definition,ScopeRef battle)
        {
            if(!prepared.TryGetValue(physical,out var card))return false;
            if(!card.Battle.Equals(battle))return false;
            if(!string.Equals(card.Definition,definition,StringComparison.Ordinal))return false;
            if(IsRebound(physical,card))return false;
            if(identities.TryGetValue(card.Data,out var id) && !string.Equals(id,physical,StringComparison.Ordinal))return false;
            try{return !StillBound(card.Data);}
            catch{return false;}
        }

        // Battle release: every temporary enchantment registration and every internal snapshot entry of that scope is
        // dropped. Other battles never share this state because a materialized card is bound to one battle scope.
        internal void ReleasePrepared(ScopeRef scope)
        {
            if(scope.Kind!=ScopeKind.Battle)return;
            try
            {
                foreach(var pair in prepared.Where(entry=>entry.Value.Battle.Equals(scope)).ToArray())
                {
                    prepared.Remove(pair.Key);
                    ReleasePreparedCard(pair.Key,pair.Value);
                }
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-prepared-release-failed")?.Write(("scope",scope.InstanceId),("reason",error.GetBaseException()));
            }
        }

        // A battle which is still current cannot own a snapshot of another scope. Such leftovers mean a release was
        // missed; they are dropped before the next materialization instead of leaking an enchantment registration.
        private void PurgePreparedExcept(ScopeRef live)
        {
            if(prepared.Count==0)return;
            foreach(var pair in prepared.ToArray())
            {
                if(pair.Value.Battle.Equals(live))continue;
                prepared.Remove(pair.Key);
                ReleasePreparedCard(pair.Key,pair.Value);
            }
        }

        private void ReleasePreparedCard(string physical,PreparedCard card)
        {
            ReleaseEnchant(card.EnchantKey,card.Enchant);
            RemoveNativeTags(card.Data);
            if(identities.TryGetValue(card.Data,out var id) && string.Equals(id,physical,StringComparison.Ordinal))identities.Remove(card.Data);
            if(known.TryGetValue(physical,out var actual) && ReferenceEquals(actual,card.Data))known.Remove(physical);
        }

        private bool IsRebound(string physical,PreparedCard card) =>
            known.TryGetValue(physical,out var live) && !ReferenceEquals(live,card.Data);

        private void ReleaseEnchant(string? key,DataConfig? expected)
        {
            if(string.IsNullOrEmpty(key) || expected==null)return;
            try
            {
                var role=RoleTable.Instance;
                if(role?.enchasedDict==null)return;
                if(!role.enchasedDict.TryGetValue(key!,out var actual) || !ReferenceEquals(actual,expected))return;
                // A persistent adventure card keeps its own mapping; a battle copy never appears in these lists.
                if(role.cardList!=null && role.cardList.Any(card=>card!=null && string.Equals(card.InstanceID,key,StringComparison.Ordinal)))return;
                if(role.UnCardList!=null && role.UnCardList.Any(card=>card!=null && string.Equals(card.InstanceID,key,StringComparison.Ordinal)))return;
                role.enchasedDict.Remove(key!);
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-enchant-release-failed")?.Write(("instance",key),("reason",error.GetBaseException()));
            }
        }

        private HashSet<string> EffectiveTagSet(string physical,DataConfig data,CardItem? item)
        {
            HashSet<string> tags;
            var deck=FightCardManager.Instance;
            if(deck!=null && deck.CardTags.TryGetValue(data,out var native) && native!=null)
                tags=new HashSet<string>(native,StringComparer.Ordinal);
            else tags=NativeTags(data);
            if(item!=null)tags.UnionWith(item.Tags);
            if(world.CareerPhysicalTags!=null)
            {
                var career=world.CareerPhysicalTags(physical);
                if(career!=null)tags.UnionWith(career);
            }
            // Mirror the ordinary board read for a physical card without a control: projected and contributed tags
            // are part of its effective set there as well.
            if(item==null && world.ProjectModeTags!=null)
            {
                var projected=world.ProjectModeTags(physical,tags);
                if(projected!=null)tags=new HashSet<string>(projected,StringComparer.Ordinal);
            }
            if(item==null && hasProperties)tags=new HashSet<string>(MergeTags(physical,tags),StringComparer.Ordinal);
            if(prepared.TryGetValue(physical,out var card))tags.UnionWith(card.Tags);
            return tags;
        }

        // The definition's own tag source (Vars Tag and SpecialTag), the same split the native card manager uses
        // when it first registers a card. Frozen variables make this stable for a materialized copy.
        private static HashSet<string> NativeTags(DataConfig data)
        {
            var tags=new HashSet<string>(StringComparer.Ordinal);
            AddTagText(tags,data.Vars.TryGetValue("Tag",out var raw)?raw:null);
            AddTagText(tags,data.Vars.TryGetValue("SpecialTag",out var special)?special:null);
            return tags;
        }

        private static void AddTagText(HashSet<string> tags,string? raw)
        {
            if(string.IsNullOrEmpty(raw))return;
            foreach(var part in raw!.Replace(" ","").Split(TagSeparators,StringSplitOptions.RemoveEmptyEntries))
                if(!string.IsNullOrEmpty(part))tags.Add(part);
        }

        private void RegisterNativeTags(DataConfig copy,IEnumerable<string> sampled)
        {
            try
            {
                var deck=FightCardManager.Instance;
                if(deck?.CardTags!=null)deck.CardTags[copy]=new HashSet<string>(sampled,StringComparer.Ordinal);
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"combat.card-tags-failed")?.Write(("reason",error.GetBaseException()));
            }
        }

        private static void RemoveNativeTags(DataConfig data)
        {
            try
            {
                var deck=FightCardManager.Instance;
                if(deck?.CardTags!=null)deck.CardTags.Remove(data);
            }
            catch(Exception) { /* A diagnostic-only cleanup cannot change a game result. */ }
        }

        // A frozen native data row: definition data and variables are independent copies and the compiled script
        // delegates of the source executor are carried over by the native clone (DataConfig.Clone copies ScriptDict).
        private static DataConfig? FrozenCopy(DataConfig source)
        {
            if(source==null)return null;
            var copy=(DataConfig)source.Clone();
            copy.data=new Dictionary<string,string>(copy.data,StringComparer.Ordinal);
            return copy;
        }
    }

    internal static class NativeCardSnapshotTags
    {
        internal static IReadOnlyList<string> EffectiveTags(this NativeCombatCards native,string physical)=>
            native.EffectiveTagsOf(physical);
    }

    internal sealed partial class CombatCardService
    {
        private bool preparedScopeBound;

        // The snapshot lifetime is one battle. Subscribing lazily keeps every other card path untouched and makes
        // the cleanup independent of file ownership: it releases only what this file registered.
        internal void EnsurePreparedScope()
        {
            if(preparedScopeBound)return;
            preparedScopeBound=true;
            scopes.Released+=PreparedScopeReleased;
        }

        private void PreparedScopeReleased(ScopeRef scope)
        {
            try{native?.ReleasePrepared(scope);}
            catch(Exception error){Diag.For(Log,"combat.card-prepared-release-failed")?.Write(("scope",scope.InstanceId),("reason",error.GetBaseException()));}
        }

        // The managed hand entry of a materialized card. It keeps the complete transaction shape of the generated
        // path (staging permission, revision, entry rules, overflow declarations, frames, submitted receipt and
        // return continuation) but binds the prepared physical instance instead of generating one from a definition.
        internal Result<StepId> RequestPreparedHandEntry(SessionAccess access,IStagingContext stage,OwnerRef owner,Revision expected,
            string physical,string definition,OverflowPolicy policy)
        {
            if(stage==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing parent transaction.");
            if(string.IsNullOrWhiteSpace(physical) || string.IsNullOrWhiteSpace(definition))
                return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"A prepared entry needs its physical card and definition.");
            if(Source is not NativeCombatCards nativeHost)
                return Result<StepId>.Failure(CoreErrorCode.SourceUnavailable,"The native battle card host is unavailable.");
            EnsurePreparedScope();
            var permission=operations.ValidateStaging(access,stage);
            if(!permission.IsSuccess)return Result<StepId>.Failure(permission.Error);
            var request=new HandEntryRequest(HandEntryKind.Generate,nativeId:definition,source:CardZone.Generated);
            var frozen=Query(access,stage.Scope,owner,(b,board)=>
            {
                if(b.Revision!=expected.Value)return Result<OverflowPolicy>.Failure(CoreErrorCode.StaleRevision,"入手前牌区修订已变化。");
                var check=EntryValid(request,policy,board,nativeHost);
                if(!check.IsSuccess)return Result<OverflowPolicy>.Failure(check.Error);
                return nativeHost.PreparedAvailable(physical,definition,b.Scope)?Effective(b,board,stage.Operation,request,policy):
                    Result<OverflowPolicy>.Failure(CoreErrorCode.SourceUnavailable,"预建实牌不存在、不属于本场战斗或已经进入牌区。");
            });
            if(!frozen.IsSuccess)return Result<StepId>.Failure(frozen.Error);
            return Stage(access,stage,owner,expected,"prepared/"+physical,(b,board)=>
            {
                var check=EntryValid(request,frozen.Value,board,nativeHost);
                if(!check.IsSuccess)return check;
                return nativeHost.PreparedAvailable(physical,definition,b.Scope)?CostLedger.Ok():
                    CostLedger.Fail(CoreErrorCode.SourceUnavailable,"预建实牌已失效或已进入牌区。");
            },(b,board)=>
            {
                b.EntryFrames[stage.Operation]=Freeze(b,CombatCardPoints.HandEntryResolved);
                void Consume()
                {
                    // Notification handlers can change capacity or even end the original battle.
                    var live=Context(access,stage.Scope,owner);
                    if(!live.IsSuccess || live.Value!=b)throw new InvalidOperationException("入手期间原战斗已失效。");
                    var now=Read(b);
                    for(int i=0;i<request.Count;i++)
                    {
                        void Record(HandEntryLine result)
                        {
                            // A nested callback may have completed an earlier row during this write.
                            IReadOnlyList<HandEntryLine> prior=i==0?Array.Empty<HandEntryLine>():b.Entries[stage.Operation].Lines;
                            b.Entries[stage.Operation]=new HandEntryReceipt(stage.Operation,prior.Append(result));
                        }
                        HandEntryLine line;
                        try
                        {
                            var active=Context(access,stage.Scope,owner);
                            if(!active.IsSuccess || active.Value!=b)throw new InvalidOperationException("原战斗已失效。");
                            line=ExecuteLine(b,i==0?now:Read(b),stage.Operation,i,One(request),frozen.Value,supplied:physical,issuer:access);
                        }
                        catch(Exception error)
                        {
                            var origin=CardZone.Generated;
                            line=new HandEntryLine(physical,definition,origin,origin,HandOutcome.NeedsReconciliation,error.GetBaseException().Message);
                            Record(line);
                            throw;
                        }
                        Record(line);
                    }
                }
                if(!b.EntryCauses.TryGetValue(stage.Operation,out var cause))
                    b.EntryCauses.Add(stage.Operation,cause=new RuleLink(stage.Operation,RuleLink.Current));
                using var chain=cause.Enter();
                Consume();
            },()=>{if(battles.TryGetValue(stage.Scope,out var live))SubmittedEntry(live,stage.Operation);},false);
        }
    }
}
