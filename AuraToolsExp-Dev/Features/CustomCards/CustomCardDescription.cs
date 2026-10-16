using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AuraToolsExp.Dll.Features.CustomCards;

public static class CustomCardDescription
{
    public static string Describe(CustomCardDocument doc)
    {
        var result=CustomCardCompiler.Compile(doc);
        return result.Success?result.Description:string.Join("\n",result.Issues.Select(i=>i.Message));
    }
    internal static string DescribeRules(IReadOnlyList<CustomCardRule> rules)
    {
        var output=new StringBuilder();
        foreach(var rule in rules)
        {
            if(rule==null) continue;
            var body=new StringBuilder();var variables=new Dictionary<string,string>();
            if(rule.Condition.Kind!=CardValueKind.Exists || rule.Condition.Object.Kind!=CardObjectKind.Self)body.AppendLine(TextCatalog.Text("  满足 {0} 时：", Value(rule.Condition)));
            Blocks(rule.Blocks,body,variables,1);
            output.Append(CustomCardNames.Name(rule.Trigger,CustomCardNames.Triggers)).Append('：');
            var lines=body.ToString().TrimEnd().Split('\n');
            if(lines.All(line=>line.StartsWith("  ",StringComparison.Ordinal)&&!line.StartsWith("    ",StringComparison.Ordinal)&&line.TrimEnd().EndsWith("。",StringComparison.Ordinal)))
                output.AppendLine(string.Join("",lines.Select(line=>line.Trim())));
            else {output.AppendLine();output.Append(body);}
        }
        return output.ToString().TrimEnd().Replace("\r\n","\n");
    }
    private static void Blocks(List<CardRuleBlock>? blocks,StringBuilder output,Dictionary<string,string> vars,int depth)
    {
        if(depth>CustomCardCompiler.MaximumDepth || blocks==null) return;
        for(int index=0;index<blocks.Count;index++)
        {
            var b=blocks[index];
            if(b==null) continue;
            // Only a top-level final stop is equivalent to naturally completing this trigger.
            if(depth==1&&index==blocks.Count-1&&b.Kind==CardBlockKind.Stop)continue;
            output.Append(' ',depth*2).AppendLine(Block(b,vars));
            if(b.Kind==CardBlockKind.RememberNumber || b.Kind==CardBlockKind.RememberObject) vars[b.Id]=b.VariableName;
            bool pick=b.Kind==CardBlockKind.PickEnemy||b.Kind==CardBlockKind.PickFriend||b.Kind==CardBlockKind.PickFromSet;
            if(pick){var captured=new Dictionary<string,string>(vars){[b.Id]=b.VariableName};Blocks(b.Then,output,captured,depth+1);if(b.Else?.Count>0){output.Append(' ',depth*2).AppendLine(TextCatalog.Text("无可选目标："));Blocks(b.Else,output,new(vars),depth+1);}}
            else if(b.Kind==CardBlockKind.If || b.Kind==CardBlockKind.Repeat || b.Kind==CardBlockKind.ForEach) Blocks(b.Then,output,new(vars),depth+1);
            if(b.Kind==CardBlockKind.If && b.Else?.Count>0) { output.Append(' ',depth*2).AppendLine(TextCatalog.Text("否则：")); Blocks(b.Else,output,new(vars),depth+1); }
        }
    }
    internal static string Block(CardRuleBlock b,IReadOnlyDictionary<string,string>? vars=null)
    {
        return b.Kind switch
        {
            CardBlockKind.If => TextCatalog.Text("如果 {0}：", Value(b.Condition,vars)),
            CardBlockKind.Repeat => TextCatalog.Text("重复 {0} 次：", Value(b.Value,vars)),
            CardBlockKind.ForEach => TextCatalog.Text("逐个处理{0}，满足 {1}：", Subject(b.Object,vars), Value(b.Condition,vars)),
            CardBlockKind.RememberNumber => TextCatalog.Text("记住「{0}」＝{1}", b.VariableName, Value(b.Value,vars)),
            CardBlockKind.RememberObject => TextCatalog.Text("记住「{0}」＝{1}", b.VariableName, Subject(b.Object,vars)),
            CardBlockKind.Stop => TextCatalog.Text("不再执行此次触发的后续效果。"),
            CardBlockKind.PickEnemy=>TextCatalog.Text("随机选择一个敌人，选中后："),CardBlockKind.PickFriend=>TextCatalog.Text("随机选择一个友方（含使用者），选中后："),CardBlockKind.PickFromSet=>TextCatalog.Text("从{0}中随机选择一个角色，选中后：", Subject(b.Object,vars)),
            _ => Effect(b.Effect,Subject(b.Object,vars),CustomCardNames.HasAmount(b.Effect)?EffectAmount(b.Value,vars):"",b.ResourceId)
        };
    }
    internal static string Effect(CardEffectKind kind,string subject,string amount,string resource)
    {
        subject=subject=="使用者"?TextCatalog.Text("自身"):subject=="使用时选中目标"?TextCatalog.Text("选中目标"):subject;
        return kind switch
        {
            CardEffectKind.Damage=>TextCatalog.Text("对{0}造成 {1} 点普通伤害。", subject, amount),
            CardEffectKind.TrueDamage=>TextCatalog.Text("对{0}造成 {1} 点真实伤害。", subject, amount),
            CardEffectKind.Shield=>TextCatalog.Text("给予{0} {1} 点护盾。", subject, amount),
            CardEffectKind.Heal=>TextCatalog.Text("为{0}恢复 {1} 点生命。", subject, amount),
            CardEffectKind.MaxHealth=>TextCatalog.Text("{0}生命上限增加 {1}。", subject, amount),
            CardEffectKind.Energy=>TextCatalog.Text("获得 {0} 点能量。", amount),
            CardEffectKind.Draw=>TextCatalog.Text("抽 {0} 张牌。", amount),
            CardEffectKind.AddBuff=>TextCatalog.Text("对{0}施加 {1} 层「{2}」。", subject, amount, resource),
            CardEffectKind.RemoveBuff=>TextCatalog.Text("移除{0}的「{1}」。", subject, resource),
            CardEffectKind.Discard=>TextCatalog.Text("弃掉 {0} 张手牌。", amount),
            CardEffectKind.Burn=>TextCatalog.Text("焚毁 {0} 张手牌。", amount),
            CardEffectKind.Shuffle=>TextCatalog.Text("重洗牌堆。"),
            CardEffectKind.SelectFromDeck=>TextCatalog.Text("从抽牌堆选择 {0} 张牌加入手牌。", amount),
            CardEffectKind.SelectFromDiscard=>TextCatalog.Text("从弃牌堆选择 {0} 张牌加入手牌。", amount),
            CardEffectKind.EndTurn=>TextCatalog.Text("结束回合。"),
            _=>throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
    private static string EffectAmount(CardValue value,IReadOnlyDictionary<string,string>? vars)
    {
        if(value.Kind==CardValueKind.Number)return Math.Floor(value.Number).ToString("0.###",CultureInfo.InvariantCulture);
        var text=Value(value,vars);
        if(value.Kind==CardValueKind.Floor||value.Kind==CardValueKind.Ceiling||(value.Kind==CardValueKind.Read&&value.Field!=CardDataField.HealthPercent))return text;
        return TextCatalog.Text("向下取整({0})", text);
    }
    internal static string Subject(CardObjectReference? o,IReadOnlyDictionary<string,string>? vars=null) => o==null ? TextCatalog.Text("[选择对象]") : o.Kind==CardObjectKind.Saved ? Variable(o.VariableId,vars) : CustomCardNames.Name(o.Kind,CustomCardNames.Objects);
    private static string Variable(string id,IReadOnlyDictionary<string,string>? vars) => vars!=null && vars.TryGetValue(id,out var name) ? "「"+name+"」" : TextCatalog.Text("[记住的值]");
    internal static string Value(CardValue? v,IReadOnlyDictionary<string,string>? vars=null,int depth=0)
    {
        if(v==null || depth>CustomCardCompiler.MaximumDepth) return TextCatalog.Text("[填写表达式]");
        string Arg(int i) => v.Inputs!=null && i<v.Inputs.Count ? Value(v.Inputs[i],vars,depth+(CardBlueprintNumbers.Conversion(v.Kind)?0:1)) : TextCatalog.Text("[填写]");
        if(v.Kind==CardValueKind.Number) return CardBlueprintNumbers.Format(v.Number,v.NumberFormat)+(v.NumberFormat==CardNumberFormat.Percent?"%":v.NumberKind==CardNumberKind.Ratio?TextCatalog.Text("（比例）"):"");
        if(v.Kind==CardValueKind.AsRatio)return TextCatalog.Text("比例({0})", Arg(0));
        if(v.Kind==CardValueKind.AsNumber)return TextCatalog.Text("比例的小数值({0})", Arg(0));
        if(v.Kind==CardValueKind.PercentPoints)return TextCatalog.Text("百分数值({0})", Arg(0));
        if(v.Kind==CardValueKind.Approximately)return TextCatalog.Text("{0} 约等于 {1}（容差 {2}）", Arg(0), Arg(1), Arg(2));
        if(v.Kind==CardValueKind.Read) return TextCatalog.Text("{0}的{1}{2}", Subject(v.Object,vars), CustomCardNames.Name(v.Field,CustomCardNames.Fields), (v.Field==CardDataField.BuffStacks ? "「"+v.ResourceId+"」" : ""));
        if(v.Kind==CardValueKind.Variable) return Variable(v.VariableId,vars);
        if(v.Kind==CardValueKind.Exists) return TextCatalog.Text("{0}存在", Subject(v.Object,vars));
        var op=v.Kind switch { CardValueKind.Add=>"＋",CardValueKind.Subtract=>"－",CardValueKind.Multiply=>"×",CardValueKind.Divide=>"÷",CardValueKind.Equal=>"＝",CardValueKind.NotEqual=>"≠",CardValueKind.Greater=>"＞",CardValueKind.AtLeast=>"≥",CardValueKind.Less=>"＜",CardValueKind.AtMost=>"≤",CardValueKind.And=>TextCatalog.Text("且"),CardValueKind.Or=>TextCatalog.Text("或"),_=>"" };
        return op.Length>0 ? "("+Arg(0)+" "+op+" "+Arg(1)+")" : CustomCardNames.Name(v.Kind,CustomCardNames.Values)+"("+string.Join("，",Enumerable.Range(0,CustomCardNames.Arity(v.Kind)).Select(Arg))+")";
    }
}
