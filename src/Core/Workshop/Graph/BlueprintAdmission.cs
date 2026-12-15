using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Networking.Commands;

namespace Aura.Core.Workshop.Graph;

/// <summary>First authenticate a complete envelope against the active room and battle.
/// Only a valid original request is entitled to a response about the effect or its source.</summary>
internal static class BlueprintAdmission
{
    internal static bool Bound(BlueprintOrder o, NetworkMembership room, string battle) =>
        room.Connected && NetworkCommandWire.Nonce(o.Activation) &&
        NetworkCommandWire.Digest(o.SourceStamp) && NetworkCommandWire.Digest(o.TargetStamp) &&
        NetworkCommandWire.Local(o.Node) && NetworkCommandWire.Part(o.Card,256) && NetworkCommandWire.Part(o.Target) &&
        room.Members.Contains(o.Source) && room.Members.Contains(o.Writer) &&
        o.Generation == room.Generation && o.Room == room.RoomId && o.Battle == battle &&
        o.Serial is >0 and <=131072 && o.Id == o.Key() && o.Parameters() &&
        o.Play != null && o.Step != null && o.Field != null && o.Buff != null && o.ActionRole != null &&
        NetworkCommandWire.Local(o.Phase) && o.Trigger is "Use" or "Draw" or "Discard" &&
        o.Method is "Read" or "OnlineDamage" or "ChangeHp" or "ChangeDefence" or "ChangeMaxHp" or "AddBuff" or "RemoveBuff";

    internal static BlueprintReport? Refusal(BlueprintOrder order, bool currentPhase, Func<string,WorkPublication?> source)
    {
        if (!currentPhase) return new BlueprintReport { Reason = "原战斗阶段或角色已更换。" };
        var program = source(order.Card)?.Program.Blueprint;
        if (program == null) return new BlueprintReport { Reason = "未取得同版卡牌原件，无法执行跨玩家效果。" };
        return Matches(order, program) ? null : new BlueprintReport { Reason = "效果与已核验的卡牌原件不符。" };
    }

    private static bool Matches(BlueprintOrder o, CustomCardCompilation program)
    {
        if (!Enum.TryParse<CardRuleTrigger>(o.Trigger, out var trigger)) return false;
        var block=program.Program.Where(r=>r.Trigger==trigger).SelectMany(r=>Walk(r.Blocks)).FirstOrDefault(b=>b.Id==o.Node);
        if(block==null)return false;
        if(o.Method=="Read")
        {
            var reads=Values(block.Value).Concat(Values(block.Condition));
            return reads.Any(v=>v.Kind==CardValueKind.Read&&v.Field.ToString()==o.Field&&v.ResourceId==o.Buff);
        }
        return block.Kind==CardBlockKind.Effect&&block.Effect is CardEffectKind.Damage or CardEffectKind.TrueDamage or CardEffectKind.Heal or
            CardEffectKind.Shield or CardEffectKind.MaxHealth or CardEffectKind.AddBuff or CardEffectKind.RemoveBuff&&
            BlueprintOrder.MethodName(block.Effect)==o.Method&&block.ResourceId==o.Buff&&
            (!CustomCardNames.HasAmount(block.Effect)||block.Value.Kind!=CardValueKind.Number|| (int)Math.Floor(block.Value.Number)==o.Input);
    }
    private static IEnumerable<CardRuleBlock> Walk(IEnumerable<CardRuleBlock> blocks)
    {foreach(var b in blocks){yield return b;foreach(var child in Walk(b.Then.Concat(b.Else)))yield return child;}}
    private static IEnumerable<CardValue> Values(CardValue v)
    {yield return v;foreach(var child in v.Inputs)foreach(var item in Values(child))yield return item;}
}
