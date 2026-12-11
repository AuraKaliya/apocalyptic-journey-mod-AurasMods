using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Registration
{
    /// <summary>Issued for one provider, concrete operation and transform callback. Core closes it when the callback returns.</summary>
    public sealed class EditToken
    {
        public ProviderId Provider { get; }
        public ScopeRef Scope { get; }
        public OperationId Operation { get; }
        public string PointId { get; }
        public bool IsActive { get; private set; }
        internal object Issuer { get; }
        internal EditToken(object issuer, ProviderId provider, ScopeRef scope, OperationId operation, string pointId)
        {
            Issuer = issuer; Provider = provider; Scope = scope; Operation = operation; PointId = pointId; IsActive = true;
        }
        internal void Close() => IsActive = false;
    }

    public sealed class TransformContext<TSnapshot>
    {
        public TSnapshot Snapshot { get; }
        public string Source { get; }
        public Revision Revision { get; }
        public EditToken Edit { get; }
        public OperationId Operation => Edit.Operation;
        public ScopeRef Scope => Edit.Scope;
        internal TransformContext(TSnapshot snapshot, string source, Revision revision, EditToken edit)
        {
            Snapshot = snapshot; Source = source; Revision = revision; Edit = edit;
        }
    }

    public sealed class FactContext<TFact>
    {
        public TFact Fact { get; }
        public string Source { get; }
        public OperationId Parent { get; }
        public ScopeRef Scope { get; }
        public Revision Revision { get; }
        internal FactContext(TFact fact, string source, ScopeRef scope, OperationId parent, Revision revision)
        {
            Fact = fact; Source = source; Scope = scope; Parent = parent; Revision = revision;
        }
    }

    public sealed class StepContext<TArgs>
    {
        public TArgs Args { get; }
        public OperationId Parent { get; }
        public StepId Step { get; }
        public IStagingContext Staging { get; }
        internal StepContext(TArgs args, OperationId parent, StepId step, IStagingContext staging)
        {
            Args = args; Parent = parent; Step = step; Staging = staging;
        }
    }

    /// <summary>A handler runs under the provider that contributed the plan. The optional scope selects its concrete registration.</summary>
    public readonly struct HandlerRef
    {
        public string LocalId { get; }
        public string SemanticVersion { get; }
        public ScopeRef? Scope { get; }
        public HandlerRef(string localId, string semanticVersion, ScopeRef? scope = null)
        {
            LocalId = localId; SemanticVersion = semanticVersion; Scope = scope;
        }
    }

    public sealed class PlannedStep
    {
        public string LocalId { get; }
        public HandlerRef Handler { get; }
        public IReadOnlyList<StepRef> After { get; }
        internal Type ArgumentType { get; }
        internal object? Arguments { get; }
        private PlannedStep(string localId, HandlerRef handler, Type type, object? args, IEnumerable<StepRef>? after)
        {
            LocalId = localId; Handler = handler; ArgumentType = type; Arguments = args;
            After = Array.AsReadOnly((after ?? Array.Empty<StepRef>()).ToArray());
        }
        internal RulePolicy? Policy { get; private set; }
        internal Func<Func<bool>,Action<RuleDecision,string?>,Result<Unit>>? Open {get;private set;}
        internal Func<bool>? Live { get; private set; }
        internal Func<RuleCause,IStagingContext,string?,Result<Unit>>? Inline { get; private set; }
        internal static PlannedStep Rule<T>(BusinessRule<T> rule,FactContext<T> fact,string signature) =>
            new PlannedStep(rule.Declaration.LocalId,new HandlerRef(rule.Declaration.LocalId,rule.Declaration.SemanticVersion),
                typeof(string),signature,rule.After)
            {
                Policy=rule.Policy,
                Open=rule.Open==null?null:(live,complete)=>rule.Open(fact,live,complete),
                Live=rule.CheckLive==null?null:()=>rule.CheckLive(fact),
                Inline=(cause,stage,value)=>rule.Execute(new RuleExecution<T>(fact,cause,stage,value))
            };
        public static PlannedStep Create<TArgs>(string localId, HandlerRef handler, TArgs args, params StepRef[] after) =>
            new PlannedStep(localId, handler, typeof(TArgs), args, after);
    }

    public sealed class StepPlan
    {
        public static StepPlan Empty { get; } = new StepPlan();
        public IReadOnlyList<PlannedStep> Steps { get; }
        public StepPlan(params PlannedStep[] steps)
        {
            Steps = Array.AsReadOnly((steps ?? throw new ArgumentNullException(nameof(steps))).ToArray());
        }
    }
}
