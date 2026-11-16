using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureDiceObject(object value)
    {
        var id = identities.Get(value); if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        var kind = value is ScriptExecutor.DiceWrapper ? NativeDiceRuntime.Wrapper : value is Dice.State ? NativeDiceRuntime.Result : NativeDiceRuntime.Die;
        entities[id] = new StateEntity(id, EntityKind.StateBlock, kind, 2, StateLifetime.Instance, fields);
        if (value is Dice.State) CopyScalars(value, fields, "", "Value", "Bonus");
        else if (value is ScriptExecutor.DiceWrapper wrapper)
        {
            fields["dice"] = StateValue.Reference(CaptureDiceObject(ReadField(wrapper, "dice")!));
            fields["OnRoll"] = StateValue.Reference(ReadField(wrapper, "OnRoll") is Delegate callback ? CaptureDelegate(callback, id, 0) : 0);
            fields["callbackType"]=StateValue.Text(typeof(Action<Dice.State>).FullName!);
            if(fields["OnRoll"].AsReference()!=0){var function=entities[fields["OnRoll"].AsReference()];if(function.Fields["noOp"].AsBoolean()&&!function.Fields.ContainsKey("invocation")&&function.Fields["method"].AsText().Contains("Roll"))battle["dice/resetCallback"]=fields["OnRoll"];}
            var result = ReadField(wrapper, "result"); fields["result"] = StateValue.Reference(result == null ? 0 : CaptureDiceObject(result));
        }
        else
        {
            var cursor = ReadField(value, "_cursor"); var fight = ReadField(typeof(FightManager), "Instance"); var shared = fight == null ? null : ReadField(fight, "DefaultDice"); var die = shared == null ? null : ReadField(shared, "dice");
            var alias=die!=null&&ReferenceEquals(cursor,ReadField(die,"_cursor"))?"fight/default":null;var mode=ReadField(ReadField(typeof(MapManager),"Instance")!,"ModeMapManager");var mapDie=mode==null?null:ReadField(mode,"NowDice");if(alias==null&&mapDie!=null&&ReferenceEquals(cursor,ReadField(mapDie,"_cursor")))alias="map";if(alias==null)throw new NotSupportedException("The captured dice cursor has no admitted stream alias.");
            fields["alias"] = StateValue.Text(alias); PutScalar(fields, "type", ReadField(value, "Type")); var range = ReadField(value, "Range")!;
            PutScalar(fields, "min", ReadField(range, "Item1")); PutScalar(fields, "max", ReadField(range, "Item2"));
        }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, kind, 2, StateLifetime.Instance, fields); return id;
    }
}
