using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting.Modules;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    /// <summary>
    /// Ordered named effects of one original local career battle. Calls are kept with the context of the native
    /// callback which requested them, run one at a time per effect name, and expire with the battle. A later call
    /// reads the state written by the earlier one only after that one reported its definitive result. Unknown
    /// results are never replayed: the entry keeps waiting and later entries of the same name stay queued.
    /// </summary>
    internal sealed partial class CareerRuleService
    {
        private const string NamedEffectLog = "career.named-effect";
        private const int MaxNamedEffectCalls = 64;

        private sealed class QueuedEffect
        {
            internal string Effect = "";
            internal string Context = "";
            internal CareerMoment Moment;
            internal string Definition = "";
            internal int Debit;
            internal IReadOnlyCollection<string> Tags = Array.Empty<string>();
            internal ScriptExecutor Executor = null!;
            internal SessionAccess Source = null!;
            internal ScopeRef Battle;
            internal Func<bool> Open = null!;
            internal Action<ICareerBoardTurn, Action<CareerEffectState>> Start = null!;
            internal bool Finished,Unknown;
            internal MediaSkill? Skill;
        }

        private sealed class NamedEffectQueue
        {
            internal Active Active = null!;
            internal ScopeRef Battle;
            internal readonly Dictionary<string, List<QueuedEffect>> Waiting = new Dictionary<string, List<QueuedEffect>>(StringComparer.Ordinal);
            internal readonly Dictionary<string, QueuedEffect> Running = new Dictionary<string, QueuedEffect>(StringComparer.Ordinal);
            internal int Count => Waiting.Values.Sum(x => x.Count) + Running.Count;
        }

        private readonly Dictionary<Active, NamedEffectQueue> namedEffectQueues = new Dictionary<Active, NamedEffectQueue>();
        private bool namedEffectReleaseHooked;
        private bool namedEffectPumpScheduled;
        private bool namedEffectPumping;

        private NamedEffectQueue NamedEffectQueueFor(Active active, ScopeRef battle)
        {
            if (!namedEffectQueues.TryGetValue(active, out var queue) || !queue.Battle.Equals(battle))
            {
                if (queue != null) namedEffectQueues.Remove(active);
                if (!namedEffectReleaseHooked)
                {
                    namedEffectReleaseHooked = true;
                    scopes.Released += ReleaseNamedEffects;
                }
                queue = new NamedEffectQueue { Active = active, Battle = battle };
                namedEffectQueues.Add(active, queue);
            }
            return queue;
        }

        private void ReleaseNamedEffects(ScopeRef scope)
        {
            foreach (var key in namedEffectQueues.Where(x => x.Value.Battle.Equals(scope)).Select(x => x.Key).ToArray())
                namedEffectQueues.Remove(key);
        }

        private void DropNamedEffectQueue(NamedEffectQueue queue)
        {
            namedEffectQueues.Remove(queue.Active);
        }

        private bool EnqueueNamedEffect(Turn turn, string effect, string context,
            Action<ICareerBoardTurn, Action<CareerEffectState>> start, MediaSkill? skill=null)
        {
            if (!ValidId(effect) || context == null || context.Length > 220 || context.Any(char.IsControl) || start == null)
                throw new ArgumentException("A named effect needs a valid identity, a bounded context and a start callback.");
            var active = turn.ActiveState;
            var battle = turn.BattleScope;
            var source = turn.SourceAccess;
            var queue = NamedEffectQueueFor(active, battle);
            if (queue.Count >= MaxNamedEffectCalls)
            {
                // A bounded queue overflow must never fail the native callback which requested the effect: the
                // original paid card keeps its own effects. The dropped request is only reported through diagnostics.
                Diag.For(log, NamedEffectLog)?.Write(("effect", effect), ("context", context), ("reason", "queue-full"));
                return false;
            }
            var membership = network.CurrentMembership;
            var originalFight = FightManager.Instance;
            var originalBody = active.Unit;
            var item = new QueuedEffect
            {
                Effect = effect, Context = context,
                Moment = turn.Moment, Definition = turn.Definition, Debit = turn.Debit, Tags = turn.CardTags,
                Executor = active.Executor, Source = source, Battle = battle,
                Open = () => source.IsActive && Live(active) && scopes.IsLive(battle) && cards.Current.Equals(battle) &&
                    network.CurrentMembership.RoomId == membership.RoomId && network.CurrentMembership.Generation == membership.Generation &&
                    originalFight != null && ReferenceEquals(originalFight, FightManager.Instance) && !originalFight.IsFake &&
                    !Witch.UI.Window.FightUI.IsReset && originalFight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape) &&
                    originalBody is StatusManager body && Living(originalFight,body) && ReferenceEquals(body,active.Executor.Self) &&
                    ReferenceEquals(active.Executor.dataConfig, RoleTable.Instance?.Career),
                Start = start, Skill = skill
            };
            if (!queue.Waiting.TryGetValue(effect, out var calls))
                queue.Waiting.Add(effect, calls = new List<QueuedEffect>());
            calls.Add(item);
            // Advance synchronously up to the first wait. Other named calls and the paid
            // card have their own completion and do not inherit this continuation.
            if(namedEffectPumping)ScheduleNamedEffectPump();
            else PumpNamedEffects();
            return true;
        }

        private void ScheduleNamedEffectPump()
        {
            if (namedEffectPumpScheduled) return;
            namedEffectPumpScheduled = true;
            // Run after the native callback which requested the effect has returned. The original card therefore
            // continues its own flow without waiting for guidance choices or hand grants.
            waitingForHand.Add(() =>
            {
                namedEffectPumpScheduled = false;
                PumpNamedEffects();
                return true;
            });
        }

        private void PumpNamedEffects()
        {
            if (namedEffectPumping) return;
            namedEffectPumping = true;
            try
            {
                foreach (var pair in namedEffectQueues.ToArray())
                {
                    var queue = pair.Value;
                    if (!Live(pair.Key) || !scopes.IsLive(queue.Battle) || !cards.Current.Equals(queue.Battle) ||
                        pair.Key.Battle is { } bound && !bound.Equals(queue.Battle))
                    {
                        DropNamedEffectQueue(queue);
                        continue;
                    }
                    PumpNamedEffectQueue(pair.Key, queue);
                }
            }
            finally { namedEffectPumping = false; }
        }

        private void PumpNamedEffectQueue(Active active, NamedEffectQueue queue)
        {
            // A running effect whose original player or battle context ended can never report a result. Release the
            // ordered slot so later calls are not lost forever; its business settlement was already unreachable.
            foreach (var running in queue.Running.ToArray())
            {
                if (running.Value.Open()) continue;
                Diag.For(log, NamedEffectLog)?.Write(("effect", running.Key), ("context", running.Value.Context), ("reason", "expired-while-waiting"));
                FinishNamedEffect(queue, running.Value, CareerEffectState.Failed);
            }
            foreach (var name in queue.Waiting.Keys.ToArray())
            {
                var calls = queue.Waiting[name];
                if (calls.Count == 0) { queue.Waiting.Remove(name); continue; }
                if (queue.Running.ContainsKey(name)) continue;
                while (calls.Count != 0)
                {
                    var item = calls[0];
                    calls.RemoveAt(0);
                    if (calls.Count == 0) queue.Waiting.Remove(name);
                    if (!item.Open())
                    {
                        Diag.For(log, NamedEffectLog)?.Write(("effect", item.Effect), ("context", item.Context), ("reason", "original-context-ended"));
                        continue;
                    }
                    queue.Running[name] = item;
                    RunNamedEffect(queue, item);
                    break;
                }
            }
        }

        private void RunNamedEffect(NamedEffectQueue queue, QueuedEffect item)
        {
            // The queued turn intentionally keeps only the original player, battle and callback facts. The native
            // prelude hold, original effect slot and frozen play identity of the requesting callback belong to that
            // earlier native invocation and must not be reused after it returned.
            var turn = new Turn(this, queue.Active, item.Executor, item.Moment, item.Definition, item.Debit,
                item.Tags, item.Source, item.Open) { NamedCall=item,Queue=queue, OriginalCareer = queue.Active.OwnCareer };
            try
            {
                item.Start(turn, state =>
                {
                    if(System.Threading.Thread.CurrentThread.ManagedThreadId==scopes.ThreadId)
                        FinishNamedEffect(queue,item,state);
                    else
                        choiceRouter.AfterCardsReleased(()=>FinishNamedEffect(queue,item,state));
                });
            }
            catch (Exception error)
            {
                Diag.For(log, NamedEffectLog)?.Write(("effect", item.Effect), ("context", item.Context), ("reason", error.GetBaseException()));
                FinishNamedEffect(queue, item, CareerEffectState.Failed);
            }
            finally { turn.Closed = true; }
        }

        private void FinishNamedEffect(NamedEffectQueue queue, QueuedEffect item, CareerEffectState state)
        {
            if (item.Finished) return;
            item.Finished = true;
            if (!namedEffectQueues.TryGetValue(queue.Active, out var current) || current != queue) return;
            if (!queue.Running.TryGetValue(item.Effect, out var running) || running != item) return;
            queue.Running.Remove(item.Effect);
            Diag.For(log, NamedEffectLog)?.Write(("effect", item.Effect), ("context", item.Context), ("result", state.ToString()));
            ScheduleNamedEffectPump();
            if(item.Skill is {} skill)
            {
                try
                {
                    bool success=state==CareerEffectState.Completed && item.Open() && skill.Scope.Equals(queue.Battle)
                        && ReferenceEquals(skill.Active,queue.Active) && item.Definition==skill.Skill;
                    if(skill.Completion.Settle(success))ConfirmOriginalSkill(skill);
                }
                catch(Exception error){Diag.For(log,"career.presentation-failed")?.Write(("reason",error.GetBaseException()));}
            }
        }

        private sealed partial class Turn : ICareerSkillEffectTurn
        {
            internal MediaSkill? SkillObservation;
            internal bool SkillOrigin;
            private bool claimedSkill;
            public bool EnqueueSkillEffect(string effect,string context,Action<ICareerBoardTurn,Action<CareerEffectState>> start)
            {
                Check();
                if(Moment!=CareerMoment.Skill||NamedCall!=null||claimedSkill||!SkillOrigin&&ActorFrame==null)return false;
                claimedSkill=true;
                if(ActorFrame!=null)return EnqueueEffect(effect,context,start);
                var proof=SkillObservation;
                if(proof!=null&&!proof.Completion.Defer())return false;
                return host.EnqueueNamedEffect(this,effect,context,start,proof);
            }
            internal QueuedEffect? NamedCall;
            internal NamedEffectQueue? Queue;
            internal bool IndependentEffect=>NamedCall!=null;
            internal void MarkUnknown()
            {
                if(NamedCall!=null)NamedCall.Unknown=true;
            }
            internal void ReleaseInterruptedEffect()
            {
                if(Queue!=null&&NamedCall is {Finished:false,Unknown:false} call)
                    host.FinishNamedEffect(Queue,call,CareerEffectState.Failed);
            }
            internal Active ActiveState => active;
            internal ScopeRef BattleScope => Battle;
            internal SessionAccess SourceAccess => source;

            public bool EnqueueEffect(string effect, string context, Action<ICareerBoardTurn, Action<CareerEffectState>> start)
            {
                Check();
                if(ActorFrame!=null)
                {
                    // A seat completes standard selections and grants inline.
                    bool finished=false;
                    start(this,_=>finished=true);
                    return finished;
                }
                return host.EnqueueNamedEffect(this, effect, context, start);
            }
        }
    }
}
