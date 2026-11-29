using System;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    public NativeActionSession StartChoiceView(BattleSnapshot source, long task, long prompt, long view) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeSkillPrograms.Prefix + "toggle-view", task,
            new[] { StateValue.Reference(task), StateValue.Int64(prompt), StateValue.Reference(view) }, AllBindings), DecisionBoundary.PostAction, true);
    public NativeActionSession StartCloseChoice(BattleSnapshot source, long task, long prompt)
    {
        var branch = source.Fork();
        if (!NativeCoroutineState.Choices(branch).Any(c => c.Task == task && c.Prompt.Id == prompt) || branch.Entities[branch.Entities[task].OwnerId].Definition != NativeSkillSelection.Definition)
            throw new InvalidOperationException("Only an owned native deck window can be closed.");
        return new NativeActionSession(this, EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(branch), programSet, NativeSkillPrograms.Prefix + "close-choice", task,
            new[] { StateValue.Reference(task), StateValue.Int64(prompt) }, AllBindings), DecisionBoundary.PostAction, true);
    }
    internal BattleSnapshot AdmitSelection(BattleSnapshot source, long context, SelectionPrompt captured)
    {
        // This frozen entry contains only a guarded call, reads and Choice before suspension.
        // It never executes UseScript, payment, UI opening or a completed native result.
        var session = StartCoroutine(source, NativeSkillPrograms.Prefix + "import-select", context, new[] { StateValue.Reference(context) });
        var progress = session.Advance(128);
        if (progress.Kind != RuleAdvanceKind.Completed) throw new NotSupportedException("Could not materialize the native selection continuation: " + progress.Detail);
        var restored = session.Snapshot().Fork(); var choice = NativeCoroutineState.Choices(restored).Single(c => c.Task == session.RootCoroutine);
        NativeCoroutineState.UpdateChoice(restored, choice.Task, choice.Prompt.Id,
            new SelectionPrompt(captured.Id, captured.Candidates, choice.Prompt.Minimum, choice.Prompt.Maximum, true, true, captured.Selected));
        restored.Entities[context] = restored.Entities[context].WithField("task", StateValue.Reference(choice.Task)); restored.Boundary = DecisionBoundary.Selection; return restored.Build();
    }
    internal BattleSnapshot AdmitHandSelection(BattleSnapshot source,long context,SelectionPrompt captured)
    {
        var session=StartCoroutine(source,NativeHandSelectionPrograms.Prefix+"import",context,new[]{StateValue.Reference(context)},domain:NativeCoroutineDomain.Unity);
        var progress=session.Advance(128);if(progress.Kind!=RuleAdvanceKind.Completed)throw new NotSupportedException("Could not transfer the native hand selection: "+progress.Detail);
        var restored=session.Snapshot().Fork();var choice=NativeCoroutineState.Choices(restored).Single(c=>c.Task==session.RootCoroutine);
        NativeCoroutineState.UpdateChoice(restored,choice.Task,choice.Prompt.Id,new SelectionPrompt(captured.Id,captured.Candidates,captured.Minimum,captured.Maximum,true,false,captured.Selected));
        restored.Entities[context]=restored.Entities[context].WithField("task",StateValue.Reference(choice.Task));restored.Boundary=DecisionBoundary.Selection;return restored.Build();
    }
}
