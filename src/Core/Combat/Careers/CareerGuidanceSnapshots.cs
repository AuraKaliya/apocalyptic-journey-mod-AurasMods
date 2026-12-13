using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using Aura.Foundation.Storage;
using CardHandOutcome=Aura.Core.Api.Combat.Cards.HandOutcome;

namespace Aura.Core.Combat.Careers;

// The original local player's guidance card for one career battle. The snapshot and every copy created from it
// belong to the active career instance and that battle only: a later battle never reuses them, the next completed
// choice replaces the stored snapshot, and the battle release forgets copies which never reached a real zone.
internal sealed partial class CareerRuleService
{
    private sealed class GuidanceCopy
    {
        internal string Instance="";
        internal string Definition="";
        internal string[] SampledTags=Array.Empty<string>();
        // Only tags whose career overlay source this service registered. Sampled tags are staged on creation.
        internal readonly HashSet<string> StagedTags=new(StringComparer.Ordinal);
        internal string? CostId;
        internal bool CostApplied,Granting,Granted,Unresolved,Failed,Reported,Forgotten;
    }

    private sealed class GuidanceState
    {
        internal readonly ScopeRef Battle;
        internal CareerCardSnapshot? Current;
        internal readonly Dictionary<string,GuidanceCopy> Copies=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Dropped=new(StringComparer.Ordinal);
        internal GuidanceState(ScopeRef battle){Battle=battle;}
    }

    private readonly Dictionary<Active,GuidanceState> guidanceStates=new Dictionary<Active,GuidanceState>();

    private GuidanceState GuidanceFor(Active owner,ScopeRef battle)
    {
        if(guidanceStates.TryGetValue(owner,out var state))
        {
            if(state.Battle.Equals(battle))return state;
            guidanceStates.Remove(owner);
        }
        state=new GuidanceState(battle);
        guidanceStates.Add(owner,state);
        return state;
    }

    // The public cost declaration keeps the created copy's battle identity. A physical id which cannot be used as
    // a local declaration id falls back to its stable hash so the same copy always reads and releases one rule.
    private static string GuidanceCostId(string instance)
    {
        const string prefix="Guidance.";
        return instance.Length<=180&&instance.IndexOf('/')<0&&!instance.Any(char.IsControl)?prefix+instance:prefix+AtomicFileStore.Key(instance);
    }

    private void ForgetGuidanceCopy(GuidanceCopy copy)
    {
        if(copy.Forgotten)return;
        copy.Forgotten=true;
        try{if(cards.Source is NativeCombatCards native)native.Forget(copy.Instance);}
        catch(Exception error){Diag.For(log,"career.guidance-copy-release-failed")?.Write(("instance",copy.Instance),("reason",error.GetBaseException()));}
    }

    private void ReleaseGuidance(ScopeRef scope)
    {
        foreach(var pair in guidanceStates.Where(entry=>entry.Value.Battle.Equals(scope)).ToArray())
        {
            guidanceStates.Remove(pair.Key);
            foreach(var copy in pair.Value.Copies.Values)if(!copy.Granted)ForgetGuidanceCopy(copy);
        }
    }

    private void CloseGuidance()
    {
        foreach(var state in guidanceStates.Values)
            foreach(var copy in state.Copies.Values)if(!copy.Granted)ForgetGuidanceCopy(copy);
        guidanceStates.Clear();
    }

    private void ForgetDroppedGuidanceCopy(GuidanceState state,GuidanceCopy copy)
    {
        state.Copies.Remove(copy.Instance);
        state.Dropped.Add(copy.Instance);
        ForgetGuidanceCopy(copy);
    }

    private static CareerCardGrant MapGuidanceGrant(string definition,HandEntryLine? line)
    {
        // The actual destination decides success. A queued or unknown line is reported once as Unknown and never
        // replayed; only a definitive line may report a failure.
        if(line==null)return new CareerCardGrant(definition,null,CareerCardGrantState.Unknown,CardZone.Generated,"原取得请求缺少实牌去向回执。");
        var state=line.Outcome switch
        {
            CardHandOutcome.Entered or CardHandOutcome.Replaced when line.Destination==CardZone.Hand=>CareerCardGrantState.Entered,
            CardHandOutcome.Routed when line.Destination is CardZone.DrawPile or CardZone.Discard=>CareerCardGrantState.ReturnedToPile,
            CardHandOutcome.NotGenerated or CardHandOutcome.Rejected or CardHandOutcome.Cancelled or CardHandOutcome.Removed or
                CardHandOutcome.Kept=>CareerCardGrantState.Failed,
            _=>CareerCardGrantState.Unknown
        };
        var instance=state==CareerCardGrantState.Failed?null:line.InstanceId;
        return new CareerCardGrant(definition,instance,state,line.Destination,line.Reason);
    }

    private sealed partial class Turn : ICareerGuidanceTurn
    {
        private GuidanceState ReadGuidanceState()
        {
            CheckRead();
            return host.GuidanceFor(active,Battle);
        }

        private GuidanceState WriteGuidanceState()
        {
            Check();
            return host.GuidanceFor(active,Battle);
        }

        public bool TryCaptureCard(string instance,out CareerCardSnapshot? snapshot)
        {
            snapshot=null;
            CheckRead();
            if(ActorFrame!=null){snapshot=ActorFrame.Sample(instance);return snapshot!=null;}
            if(string.IsNullOrEmpty(instance))return false;
            var battle=Battle;
            // A snapshot samples exactly one live original physical card of this player and this battle. The same
            // instance must not be visible twice and a generated, resolving, queued or removed identity is refused.
            try
            {
                var matches=Cards().Where(card=>string.Equals(card.InstanceId,instance,StringComparison.Ordinal)).ToArray();
                if(matches.Length!=1)return false;
                var view=matches[0];
                if(view.Zone is not (CardZone.Hand or CardZone.DrawPile or CardZone.Discard))return false;
                if(!ValidId(view.NativeId)||host.cards.Source is not NativeCombatCards native)return false;
                if(native.OriginalPhysicalCard(instance) is not DataConfig physical)return false;
                if(!physical.data.TryGetValue("Id",out var definition)||!string.Equals(definition,view.NativeId,StringComparison.Ordinal))return false;
                var captured=native.Capture(instance);
                if(captured==null||!string.Equals(captured.SourceInstance,instance,StringComparison.Ordinal)||
                    !string.Equals(captured.Definition,view.NativeId,StringComparison.Ordinal))return false;
                if(!captured.Battle.HasValue||!captured.Battle.Value.Equals(battle))return false;
                snapshot=new CareerCardSnapshot(captured.Definition,captured.SourceInstance,captured.Tags){State=captured};
                return true;
            }
            catch(Exception error)
            {
                // An unreadable battle card zone is a predictable refusal: the caller keeps its previous guidance
                // instead of turning a stale snapshot into a committed choice.
                Diag.For(host.log,"career.guidance-capture-failed")?.Write(("instance",instance),("reason",error.GetBaseException()));
                snapshot=null;
                return false;
            }
        }

        public CareerCardSnapshot? CurrentGuidance
        {
            get
            {
                if(ActorFrame!=null){CheckRead();return ActorFrame.Stored();}
                var state=ReadGuidanceState();
                return state.Current;
            }
        }

        public void StoreGuidance(CareerCardSnapshot? snapshot)
        {
            if(ActorFrame!=null){Check();ActorFrame.Store(snapshot);return;}
            var state=WriteGuidanceState();
            if(snapshot!=null)
            {
                if(snapshot.State is not NativeCardState captured||!captured.Battle.HasValue||!captured.Battle.Value.Equals(state.Battle)||
                    !string.Equals(captured.Definition,snapshot.Definition,StringComparison.Ordinal))
                    throw new InvalidOperationException("指引快照不属于本人本场战斗。");
            }
            // Null records a confirmed empty pool. The next completed choice replaces either value.
            state.Current=snapshot;
        }

        public bool TryCreateCopy(CareerCardSnapshot snapshot,out string instance)
        {
            if(ActorFrame!=null){Check();instance=ActorFrame.Create(snapshot)??"";return instance.Length>0;}
            instance="";
            Check();
            if(snapshot==null)throw new ArgumentNullException(nameof(snapshot));
            var battle=Battle;
            var state=host.GuidanceFor(active,battle);
            if(snapshot.State is not NativeCardState captured||!captured.Battle.HasValue||!captured.Battle.Value.Equals(battle)||
                !string.Equals(captured.Definition,snapshot.Definition,StringComparison.Ordinal)||host.cards.Source is not NativeCombatCards native)
                return false;
            string? created;
            try{created=native.Materialize(captured);}
            catch(Exception error){Diag.For(host.log,"career.guidance-copy-failed")?.Write(("definition",snapshot.Definition),("reason",error.GetBaseException()));return false;}
            if(string.IsNullOrEmpty(created))return false;
            string prepared=created!;
            if(state.Copies.ContainsKey(prepared)){native.Forget(prepared);return false;}
            var copy=new GuidanceCopy{Instance=prepared,Definition=snapshot.Definition,SampledTags=snapshot.Tags.ToArray()};
            // The copy keeps every tag which was effective at sampling. The native layer copied the definition and
            // its variables, so this overlay only guarantees the same tags while the copy is outside any zone.
            try
            {
                foreach(var tag in copy.SampledTags)
                {
                    if(!ValidId(tag))continue;
                    host.StagePhysicalTag(battle,prepared,tag,active.Rule.Provider);
                    copy.StagedTags.Add(tag);
                }
            }
            catch(Exception error)
            {
                host.ForgetGuidanceCopy(copy);
                Diag.For(host.log,"career.guidance-copy-failed")?.Write(("definition",snapshot.Definition),("reason",error.GetBaseException()));
                return false;
            }
            state.Copies.Add(prepared,copy);
            instance=prepared;
            return true;
        }

        public void SetCopyCost(string instance,int cost)
        {
            if(ActorFrame!=null){Check();ActorFrame.Cost(instance,cost);return;}
            var state=WriteGuidanceState();
            if(cost<0)throw new ArgumentOutOfRangeException(nameof(cost));
            if(string.IsNullOrEmpty(instance)||!state.Copies.TryGetValue(instance,out var copy))throw new InvalidOperationException("未知的指引副本。");
            RequireEditableCopy(copy,"修改费用");
            var localId=GuidanceCostId(instance);
            ModifyCost(new CostModifierSpec(localId,CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,instance,fixedValue:cost));
            copy.CostId=localId;
            copy.CostApplied=true;
        }

        public IReadOnlyList<string> CopyTags(string instance)
        {
            if(ActorFrame!=null){CheckRead();return ActorFrame.Marks(instance);}
            var state=ReadGuidanceState();
            if(string.IsNullOrEmpty(instance)||!state.Copies.TryGetValue(instance,out var copy))throw new InvalidOperationException("未知的指引副本。");
            var tags=new HashSet<string>(copy.SampledTags,StringComparer.Ordinal);
            tags.UnionWith(copy.StagedTags);
            if(host.cards.Source is NativeCombatCards native)
            {
                try{foreach(var tag in NativeCardSnapshotTags.EffectiveTags(native,instance))if(!string.IsNullOrEmpty(tag))tags.Add(tag);}
                catch(Exception error){Diag.For(host.log,"career.guidance-copy-tags-unavailable")?.Write(("instance",instance),("reason",error.GetBaseException()));}
            }
            return Array.AsReadOnly(tags.OrderBy(tag=>tag,StringComparer.Ordinal).ToArray());
        }

        public void AddCopyTag(string instance,string tag)
        {
            if(ActorFrame!=null){Check();ActorFrame.Tag(instance,tag);return;}
            var state=WriteGuidanceState();
            if(!ValidId(tag))throw new ArgumentException("需要有效的实牌标签。",nameof(tag));
            if(string.IsNullOrEmpty(instance)||!state.Copies.TryGetValue(instance,out var copy))throw new InvalidOperationException("未知的指引副本。");
            RequireEditableCopy(copy,"添加标签");
            if(copy.StagedTags.Contains(tag))return;
            // A tag which is already effective keeps its original source and is not registered a second time.
            if(host.cards.Source is NativeCombatCards native)
            {
                try{if(NativeCardSnapshotTags.EffectiveTags(native,instance).Contains(tag,StringComparer.Ordinal))return;}
                catch(Exception error){Diag.For(host.log,"career.guidance-copy-tags-unavailable")?.Write(("instance",instance),("reason",error.GetBaseException()));}
            }
            host.StagePhysicalTag(state.Battle,instance,tag,active.Rule.Provider);
            (host.cards.Source as NativeCombatCards)?.AppendPreparedTag(state.Battle,instance,tag);
            copy.StagedTags.Add(tag);
        }

        public void GrantCopy(string instance,Action<ICareerBoardTurn,CareerCardGrant> settled)
        {
            if(ActorFrame!=null){Check();settled(this,ActorFrame.Obtain(instance,true));return;}
            Check();
            if(settled==null)throw new ArgumentNullException(nameof(settled));
            var state=host.GuidanceFor(active,Battle);
            if(string.IsNullOrEmpty(instance)||!state.Copies.TryGetValue(instance,out var copy))throw new InvalidOperationException("未知的指引副本。");
            if(copy.Granting||copy.Granted||copy.Unresolved||copy.Failed||copy.Reported||copy.Forgotten)
                throw new InvalidOperationException("该指引副本已经办理过取得。");
            copy.Granting=true;
            void Interrupted()
            {
                if(copy.Reported)return;
                copy.Reported=true;copy.Granting=false;copy.Unresolved=true;
                Diag.For(host.log,"career.guidance-grant")?.Write(("instance",instance),("state","Unknown"),("reason","OriginalContextEnded"));
            }
            try{GeneratePreparedToHand(instance,copy.Definition,(turn,line)=>CompleteGuidanceGrant(copy,settled,turn,line),Interrupted);}
            catch{if(!copy.Reported)copy.Granting=false;throw;}
        }

        public void GrantDefinition(string definition,Action<ICareerBoardTurn,CareerCardGrant> settled)
        {
            if(ActorFrame!=null){Check();settled(this,ActorFrame.Obtain(definition,false));return;}
            Check();
            if(!ValidId(definition)||settled==null)throw new ArgumentException("需要原玩家的卡牌定义和回执处理器。");
            bool reported=false;
            GenerateToHand(definition,null,(turn,line)=>
            {
                if(reported)return;
                reported=true;
                var grant=MapGuidanceGrant(definition,line);
                Diag.For(host.log,"career.guidance-grant")?.Write(("definition",definition),("instance",grant.InstanceId),
                    ("state",grant.State),("destination",grant.Destination),("reason",grant.Reason));
                if(grant.State==CareerCardGrantState.Unknown&&turn is Turn callback)callback.MarkUnknown();
            settled(turn,grant);
            });
        }

        public void DropCopy(string instance)
        {
            if(ActorFrame!=null){Check();ActorFrame.Forget(instance);return;}
            Check();
            var state=host.GuidanceFor(active,Battle);
            if(!string.IsNullOrEmpty(instance)&&state.Dropped.Contains(instance))return;
            if(string.IsNullOrEmpty(instance)||!state.Copies.TryGetValue(instance,out var copy))throw new InvalidOperationException("未知的指引副本。");
            if(copy.Granting||copy.Granted||copy.Unresolved)
                throw new InvalidOperationException("已经办理取得或结果未知的指引副本不能再丢弃。");
            if(copy.CostApplied&&copy.CostId!=null)
            {
                // A dangling battle cost rule no longer matches any card. Keep the copy cleanup independent from
                // the ledger round trip so a failed removal cannot leave a materialized instance behind.
                try{ForgetCost(copy.CostId);}
                catch(Exception error){Diag.For(host.log,"career.guidance-copy-cost-release-failed")?.Write(("instance",instance),("reason",error.GetBaseException()));}
            }
            host.ForgetDroppedGuidanceCopy(state,copy);
        }

        private static void RequireEditableCopy(GuidanceCopy copy,string action)
        {
            if(copy.Granting||copy.Granted||copy.Unresolved||copy.Failed||copy.Forgotten)
                throw new InvalidOperationException("指引副本已进入取得或释放流程，不能再"+action+"。");
        }

        private void CompleteGuidanceGrant(GuidanceCopy copy,Action<ICareerBoardTurn,CareerCardGrant> settled,ICareerBoardTurn turn,HandEntryLine? line)
        {
            if(copy.Reported)return;
            copy.Reported=true;
            copy.Granting=false;
            var grant=MapGuidanceGrant(copy.Definition,line);
            switch(grant.State)
            {
                case CareerCardGrantState.Entered:
                case CareerCardGrantState.ReturnedToPile:copy.Granted=true;break;
                case CareerCardGrantState.Failed:copy.Failed=true;break;
                default:copy.Unresolved=true;break;
            }
            Diag.For(host.log,"career.guidance-grant")?.Write(("definition",copy.Definition),("instance",copy.Instance),
                ("state",grant.State),("destination",grant.Destination),("reason",grant.Reason));
            if(grant.State==CareerCardGrantState.Unknown&&turn is Turn callback)callback.MarkUnknown();
            settled(turn,grant);
        }
    }
}
