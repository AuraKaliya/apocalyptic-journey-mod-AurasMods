using System;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Registration
{
    /// <summary>A complete replacement declaration. Change the named handler version when changing executable behavior.</summary>
    public sealed class RegistrationDefinition
    {
        public RegistrationKind Kind { get; }
        public RegistrationSpec Spec { get; }
        public RegistrationPoint? Point { get; }
        internal Type PayloadType { get; }
        internal Delegate? Callback { get; }
        internal object? Content { get; }
        internal int Priority { get; }
        internal RulePolicy? Policy { get; private set; }
        internal Func<object?, OperationId, StepId, IStagingContext, Result<Unit>>? StepHandler { get; }

        private RegistrationDefinition(RegistrationKind kind, RegistrationSpec spec, RegistrationPoint? point,
            Type payloadType, Delegate? callback, object? content = null, int priority = 0,
            Func<object?, OperationId, StepId, IStagingContext, Result<Unit>>? stepHandler = null)
        {
            Kind = kind; Spec = spec; Point = point; PayloadType = payloadType;
            Callback = callback; Content = content; Priority = priority; StepHandler = stepHandler;
        }

        public static RegistrationDefinition Transform<TSnapshot, TChange>(HookDeclaration spec,
            TransformPoint<TSnapshot, TChange> point, Func<TransformContext<TSnapshot>, Result<TChange>> transform) =>
            new RegistrationDefinition(RegistrationKind.Transform, spec, point, typeof(TSnapshot), transform);

        public static RegistrationDefinition Append<TFact>(HookDeclaration spec,
            AppendPoint<TFact> point, Func<FactContext<TFact>, Result<StepPlan>> append) =>
            new RegistrationDefinition(RegistrationKind.AppendStep, spec, point, typeof(TFact), append);

        internal static RegistrationDefinition Rule<T>(BusinessRule<T> rule,string signature)
        {
            Result<StepPlan> Plan(FactContext<T> fact) => Result<StepPlan>.Success(
                rule.Match!=null && !rule.Match(fact)?StepPlan.Empty:new StepPlan(PlannedStep.Rule(rule,fact,signature)));
            return new RegistrationDefinition(RegistrationKind.AppendStep,rule.Declaration,rule.Point,typeof(T),
                (Func<FactContext<T>,Result<StepPlan>>)Plan,signature,rule.Policy.Priority){Policy=rule.Policy};
        }

        public static RegistrationDefinition Handler<TArgs>(HandlerSpec<TArgs> spec, Func<StepContext<TArgs>, Result<Unit>> execute) =>
            new RegistrationDefinition(RegistrationKind.Handler, spec, null, typeof(TArgs), execute,
                stepHandler: (args, parent, step, staging) => execute(new StepContext<TArgs>((TArgs)args!, parent, step, staging)));

        public static RegistrationDefinition List<T>(ContributionSpec spec, ListPoint<T> point, T value) =>
            new RegistrationDefinition(RegistrationKind.List, spec, point, typeof(T), null, value);

        public static RegistrationDefinition Numeric(ContributionSpec spec, NumericPoint point, Func<decimal, Result<decimal>> replace) =>
            new RegistrationDefinition(RegistrationKind.Numeric, spec, point, typeof(decimal), replace);

        public static RegistrationDefinition Exclusive<T>(ContributionSpec spec, ExclusivePoint<T> point, int priority, T value) =>
            new RegistrationDefinition(RegistrationKind.Exclusive, spec, point, typeof(T), null, value, priority);
    }
}
