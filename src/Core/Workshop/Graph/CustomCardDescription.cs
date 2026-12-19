using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Aura.Core.Workshop.Graph;

/// <summary>Derive card copy from the exact lowered rule tree used by the script emitter.
/// Status fingerprints remain with the compiler, never in the card's text.</summary>
internal sealed class CustomCardDescription
{
    private readonly Func<string,string?>? display;
    private readonly Dictionary<string,string> labels = new(StringComparer.Ordinal);

    internal CustomCardDescription(Func<string,string?>? display) => this.display = display;

    private string Status(string id)
    {
        if (labels.TryGetValue(id, out var label)) return label;
        string? name = display?.Invoke(id);
        return labels[id] = string.IsNullOrWhiteSpace(name) || name == id ? "指定状态" : name!;
    }

    internal string DescribeRules(IReadOnlyList<CustomCardRule> rules)
    {
        var output=new StringBuilder();
        foreach(var rule in rules)
        {
            if(rule==null) continue;
            var body=new StringBuilder();var variables=new Dictionary<string,string>();
            if(rule.Condition.Kind!=CardValueKind.Exists || rule.Condition.Object.Kind!=CardObjectKind.Self)body.AppendLine(string.Format(CultureInfo.InvariantCulture, "  满足 {0} 时：", Value(rule.Condition)));
            Blocks(rule.Blocks,body,variables,1);
            bool heading=rules.Count>1||rule.Trigger!=CardRuleTrigger.Use;
            if(heading)output.Append(CustomCardNames.Name(rule.Trigger,CustomCardNames.Triggers));
            var lines=body.ToString().TrimEnd().Split('\n');
            if(lines.All(line=>line.StartsWith("  ",StringComparison.Ordinal)&&!line.StartsWith("    ",StringComparison.Ordinal)&&line.TrimEnd().EndsWith("。",StringComparison.Ordinal)))
            {
                if(heading)output.Append('，');
                output.AppendLine(string.Join("，",lines.Select(line=>line.Trim().TrimEnd('。')))+"。");
            }
            else
            {
                if(heading)output.AppendLine("：");
                foreach(var line in lines)output.AppendLine((!heading&&line.StartsWith("  ",StringComparison.Ordinal)?line.Substring(2):line).TrimEnd());
            }
        }
        return output.ToString().TrimEnd().Replace("\r\n","\n");
    }
    private void Blocks(List<CardRuleBlock>? blocks,StringBuilder output,Dictionary<string,string> vars,int depth)
    {
        if(depth>CustomCardCompiler.MaximumDepth || blocks==null) return;
        for(int index=0;index<blocks.Count;index++)
        {
            var b=blocks[index];
            if(b==null) continue;
            // Only a top-level final stop is equivalent to naturally completing this trigger.
            if(depth==1&&index==blocks.Count-1&&b.Kind==CardBlockKind.Stop)continue;
            if (b.Kind == CardBlockKind.Repeat && b.Value.Kind == CardValueKind.Number &&
                b.Then.Count == 1 && b.Then[0] is { Kind:CardBlockKind.Effect, Effect:CardEffectKind.Damage,
                    Value:{Kind:CardValueKind.Number}, Object:{Kind:CardObjectKind.Target or CardObjectKind.Self} } hit)
            {
                // Retain the hit count. A dynamic target or amount must stay inside the loop.
                output.Append(' ',depth*2).AppendLine(Effect(hit.Effect,Subject(hit.Object,vars),
                    EffectAmount(b.Value,vars)+" 次 "+EffectAmount(hit.Value,vars),""));
                continue;
            }
            output.Append(' ',depth*2).AppendLine(Block(b,vars));
            if(b.Kind==CardBlockKind.RememberNumber || b.Kind==CardBlockKind.RememberObject) vars[b.Id]=b.VariableName;
            bool pick=b.Kind==CardBlockKind.PickEnemy||b.Kind==CardBlockKind.PickFriend||b.Kind==CardBlockKind.PickFromSet;
            if(pick){var captured=new Dictionary<string,string>(vars){[b.Id]=b.VariableName};Blocks(b.Then,output,captured,depth+1);if(b.Else?.Count>0){output.Append(' ',depth*2).AppendLine("无可选目标：");Blocks(b.Else,output,new(vars),depth+1);}}
            else if(b.Kind==CardBlockKind.If || b.Kind==CardBlockKind.Repeat || b.Kind==CardBlockKind.ForEach) Blocks(b.Then,output,new(vars),depth+1);
            if(b.Kind==CardBlockKind.If && b.Else?.Count>0) { output.Append(' ',depth*2).AppendLine("否则："); Blocks(b.Else,output,new(vars),depth+1); }
        }
    }
    private string Block(CardRuleBlock b,IReadOnlyDictionary<string,string>? vars=null)
    {
        return b.Kind switch
        {
            CardBlockKind.If => string.Format(CultureInfo.InvariantCulture, "如果 {0}：", Value(b.Condition,vars)),
            CardBlockKind.Repeat => string.Format(CultureInfo.InvariantCulture, "重复 {0} 次：", Value(b.Value,vars)),
            CardBlockKind.ForEach => string.Format(CultureInfo.InvariantCulture, "逐个处理{0}，满足 {1}：", Subject(b.Object,vars), Value(b.Condition,vars)),
            CardBlockKind.RememberNumber => string.Format(CultureInfo.InvariantCulture, "记住「{0}」＝{1}", b.VariableName, Value(b.Value,vars)),
            CardBlockKind.RememberObject => string.Format(CultureInfo.InvariantCulture, "记住「{0}」＝{1}", b.VariableName, Subject(b.Object,vars)),
            CardBlockKind.Stop => "不再执行此次触发的后续效果。",
            CardBlockKind.PickEnemy=>"随机选择一个敌人，选中后：",CardBlockKind.PickFriend=>"随机选择一个友方（含使用者），选中后：",CardBlockKind.PickFromSet=>string.Format(CultureInfo.InvariantCulture, "从{0}中随机选择一个角色，选中后：", Subject(b.Object,vars)),
            _ => Effect(b.Effect,Subject(b.Object,vars),CustomCardNames.HasAmount(b.Effect)?EffectAmount(b.Value,vars):"",CustomCardNames.NeedsBuff(b.Effect)?Status(b.ResourceId):"")
        };
    }
    private static string Effect(CardEffectKind kind,string subject,string amount,string resource)
    {
        subject=subject=="使用者"?"自身":subject=="使用时选中目标"?"目标":subject;
        return kind switch
        {
            CardEffectKind.Damage=>string.Format(CultureInfo.InvariantCulture, "对{0}造成 {1} 点普通伤害。", subject, amount),
            CardEffectKind.TrueDamage=>string.Format(CultureInfo.InvariantCulture, "对{0}造成 {1} 点真实伤害。", subject, amount),
            CardEffectKind.Shield when subject=="自身"=>"获得 "+amount+" 点护盾。",
            CardEffectKind.Shield=>string.Format(CultureInfo.InvariantCulture, "给予{0} {1} 点护盾。", subject, amount),
            CardEffectKind.Heal=>string.Format(CultureInfo.InvariantCulture, "为{0}恢复 {1} 点生命。", subject, amount),
            CardEffectKind.MaxHealth=>string.Format(CultureInfo.InvariantCulture, "{0}生命上限增加 {1}。", subject, amount),
            CardEffectKind.Energy=>string.Format(CultureInfo.InvariantCulture, "获得 {0} 点能量。", amount),
            CardEffectKind.Draw=>string.Format(CultureInfo.InvariantCulture, "抽 {0} 张牌。", amount),
            CardEffectKind.AddBuff=>string.Format(CultureInfo.InvariantCulture, "对{0}施加 {1} 层「{2}」。", subject, amount, resource),
            CardEffectKind.RemoveBuff=>string.Format(CultureInfo.InvariantCulture, "移除{0}的「{1}」。", subject, resource),
            CardEffectKind.Discard=>string.Format(CultureInfo.InvariantCulture, "弃掉 {0} 张手牌。", amount),
            CardEffectKind.Burn=>string.Format(CultureInfo.InvariantCulture, "焚毁 {0} 张手牌。", amount),
            CardEffectKind.Shuffle=>"重洗牌堆。",
            CardEffectKind.SelectFromDeck=>string.Format(CultureInfo.InvariantCulture, "从抽牌堆选择 {0} 张牌加入手牌。", amount),
            CardEffectKind.SelectFromDiscard=>string.Format(CultureInfo.InvariantCulture, "从弃牌堆选择 {0} 张牌加入手牌。", amount),
            CardEffectKind.EndTurn=>"结束回合。",
            _=>throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
    private string EffectAmount(CardValue value,IReadOnlyDictionary<string,string>? vars)
    {
        if(value.Kind==CardValueKind.Number)return Math.Floor(value.Number).ToString("0.###",CultureInfo.InvariantCulture);
        var text=Value(value,vars);
        if(value.Kind==CardValueKind.Floor||value.Kind==CardValueKind.Ceiling||(value.Kind==CardValueKind.Read&&value.Field!=CardDataField.HealthPercent))return text;
        return string.Format(CultureInfo.InvariantCulture, "向下取整({0})", text);
    }
    private static string Subject(CardObjectReference? o,IReadOnlyDictionary<string,string>? vars=null) => o==null ? "[选择对象]" : o.Kind==CardObjectKind.Saved ? Variable(o.VariableId,vars) : CustomCardNames.Name(o.Kind,CustomCardNames.Objects);
    private static string Variable(string id,IReadOnlyDictionary<string,string>? vars) => vars!=null && vars.TryGetValue(id,out var name) ? "「"+name+"」" : "[记住的值]";
    private string Value(CardValue? v,IReadOnlyDictionary<string,string>? vars=null,int depth=0)
    {
        if(v==null || depth>CustomCardCompiler.MaximumDepth) return "[填写表达式]";
        string Arg(int i) => v.Inputs!=null && i<v.Inputs.Count ? Value(v.Inputs[i],vars,depth+(CardBlueprintNumbers.Conversion(v.Kind)?0:1)) : "[填写]";
        if(v.Kind==CardValueKind.Number) return CardBlueprintNumbers.Format(v.Number,v.NumberFormat)+(v.NumberFormat==CardNumberFormat.Percent?"%":v.NumberKind==CardNumberKind.Ratio?"（比例）":"");
        if(v.Kind==CardValueKind.AsRatio)return string.Format(CultureInfo.InvariantCulture, "比例({0})", Arg(0));
        if(v.Kind==CardValueKind.AsNumber)return string.Format(CultureInfo.InvariantCulture, "比例的小数值({0})", Arg(0));
        if(v.Kind==CardValueKind.PercentPoints)return string.Format(CultureInfo.InvariantCulture, "百分数值({0})", Arg(0));
        if(v.Kind==CardValueKind.Approximately)return string.Format(CultureInfo.InvariantCulture, "{0} 约等于 {1}（容差 {2}）", Arg(0), Arg(1), Arg(2));
        if(v.Kind==CardValueKind.Read) return string.Format(CultureInfo.InvariantCulture, "{0}的{1}{2}", Subject(v.Object,vars), CustomCardNames.Name(v.Field,CustomCardNames.Fields), (v.Field==CardDataField.BuffStacks ? "「"+Status(v.ResourceId)+"」" : ""));
        if(v.Kind==CardValueKind.Variable) return Variable(v.VariableId,vars);
        if(v.Kind==CardValueKind.Exists) return string.Format(CultureInfo.InvariantCulture, "{0}存在", Subject(v.Object,vars));
        var op=v.Kind switch { CardValueKind.Add=>"＋",CardValueKind.Subtract=>"－",CardValueKind.Multiply=>"×",CardValueKind.Divide=>"÷",CardValueKind.Equal=>"＝",CardValueKind.NotEqual=>"≠",CardValueKind.Greater=>"＞",CardValueKind.AtLeast=>"≥",CardValueKind.Less=>"＜",CardValueKind.AtMost=>"≤",CardValueKind.And=>"且",CardValueKind.Or=>"或",_=>"" };
        return op.Length>0 ? "("+Arg(0)+" "+op+" "+Arg(1)+")" : CustomCardNames.Name(v.Kind,CustomCardNames.Values)+"("+string.Join("，",Enumerable.Range(0,CustomCardNames.Arity(v.Kind)).Select(Arg))+")";
    }
}
