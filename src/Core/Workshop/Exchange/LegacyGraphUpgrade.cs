using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Aura.Core.Workshop.Graph;

// Conversion of authored v1 rules and v2/v3 graph semantics. The archive retains the exact source document.
internal static class LegacyGraphUpgrade
{
    private static string Format(string text, params object[] values) => values.Length==0 ? text : string.Format(CultureInfo.InvariantCulture,text,values);
    internal static void UpgradeNumbers(CardBlueprint graph)
    {
        // Keep authored relative placement while making room for the wider inputs and separate outputs.
        if(graph.Nodes.Any(n=>n.Version<2)&&graph.Nodes.All(n=>Math.Abs(n.X)<=800000&&Math.Abs(n.Y)<=700000))
            foreach(var node in graph.Nodes){node.X*=1.25f;node.Y*=1.4f;}
        foreach(var node in graph.Nodes.ToArray())
        {
            if(node.Version>=2)continue;
            node.Version=2;
            if(node.Kind!=CardNodeKind.Value||node.ValueKind!=CardValueKind.Read||node.Field!=CardDataField.HealthPercent)continue;
            var consumers=graph.Edges.Where(e=>e.From==node.Id&&e.Output=="result").ToArray();if(consumers.Length==0)continue;
            float x=node.X+(node.X>999600?-360:360),y=node.Y+(node.Y>999800?-180:180);
            var scalar=graph.Add(CardNodeKind.Value,x,y);scalar.ValueKind=CardValueKind.PercentPoints;scalar.Label=Format("保留原百分数值（50% → 50）");scalar.GroupId=node.GroupId;
            foreach(var edge in consumers)edge.From=scalar.Id;
            graph.Link(node,"result",scalar,"a");
        }

    }
    internal static void UpgradeGraph(CardBlueprint graph,ICollection<string>? review)
    {
        if(graph?.Nodes==null||graph.Edges==null)throw new InvalidOperationException(Format("旧蓝图结构无效。"));
        foreach(var n in graph.Nodes.ToArray())
        {
            if(n.Kind==CardNodeKind.CaptureNumber||n.Kind==CardNodeKind.CaptureObject)
                n.VariableName=n.Label.Length>0&&n.Label.Length<=32?n.Label:n.Kind==CardNodeKind.CaptureNumber?Format("捕获数值"):Format("捕获对象");
            var incoming=graph.Edges.FirstOrDefault(e=>e.To==n.Id&&e.Input=="object");
            if(n.Kind==CardNodeKind.CaptureObject)
            {
                if(incoming==null&&(n.Subject==CardObjectKind.RandomEnemy||n.Subject==CardObjectKind.RandomFriend))
                {
                    n.Kind=n.Subject==CardObjectKind.RandomEnemy?CardNodeKind.PickEnemy:CardNodeKind.PickFriend;
                    n.Subject=n.Kind==CardNodeKind.PickEnemy?CardObjectKind.Enemies:CardObjectKind.Friends;
                    foreach(var edge in graph.Edges.Where(e=>e.From==n.Id&&e.Output=="next"))edge.Output="then";
                    review?.Add(Format("随机节点「{0}」改为已选中 / 无可选目标分支；请检查原先空目标时继续执行的步骤。", n.VariableName));
                }
                else
                {
                    if(incoming==null)
                    {
                        if(n.Subject==CardObjectKind.Saved)graph.Edges.Add(new(){From=n.VariableId,Output="result",To=n.Id,Input="object"});
                        else{var source=graph.Add(CardNodeKind.Object,n.X-330,n.Y+180);source.Subject=n.Subject;graph.Link(source,"result",n,"object");}
                    }
                    n.Subject=CardObjectKind.Self;n.VariableId="";
                }
                if(n.Label=="随机选择一个敌人"||n.Label=="随机选择一个友方")n.Label="";
            }
            if(CardNodeCatalog.FixedOwner(n)&&incoming!=null)
            {
                var source=graph.Nodes.FirstOrDefault(x=>x.Id==incoming.From);
                if(source?.Kind==CardNodeKind.Object&&source.Subject==CardObjectKind.Self)graph.Edges.Remove(incoming);
                else review?.Add(Format("「{0}」属于使用者，旧对象连接不合法，请删除或重新设计。", CardNodeCatalog.Title(n)));
            }
            // A previously wired Self overrides an unused default on player-only nodes.
            if(CardNodeCatalog.FixedOwner(n)&&incoming!=null&&!graph.Edges.Contains(incoming))n.Subject=CardObjectKind.Self;
        }
    }
    private static bool Random(CardObjectReference o)=>o!=null&&(o.Kind==CardObjectKind.RandomEnemy||o.Kind==CardObjectKind.RandomFriend);
    private static bool Async(CardEffectKind e)=>e==CardEffectKind.Draw||e==CardEffectKind.Discard||e==CardEffectKind.Burn||e==CardEffectKind.SelectFromDeck||e==CardEffectKind.SelectFromDiscard;
    private static IEnumerable<CardRuleBlock> Blocks(List<CardRuleBlock> bs,int depth=0)
    {
        if(bs==null||depth>12)yield break;
        foreach(var b in bs){if(b==null)continue;yield return b;foreach(var c in Blocks(b.Then,depth+1).Concat(Blocks(b.Else,depth+1)))yield return c;}
    }
    private static IEnumerable<CardValue> Values(CardValue v,int depth=0)
    {
        if(v==null||depth>12)yield break;yield return v;
        foreach(var c in v.Inputs??new())foreach(var x in Values(c,depth+1))yield return x;
    }
    internal static CardBlueprint FromProgram(IReadOnlyList<CustomCardRule> rules,ICollection<string> review)
    {
        foreach(var rule in rules)
        {
            if(rule==null||!Enum.IsDefined(typeof(CardRuleTrigger),rule.Trigger))throw new InvalidOperationException("旧触发入口无效。");
            CheckValue(rule.Condition,0);CheckBlocks(rule.Blocks,0);
        }
        foreach(var group in rules.Where(r=>r.Trigger<=CardRuleTrigger.Discard).GroupBy(r=>r.Trigger))
            if(group.Count()>1&&group.Take(group.Count()-1).Any(r=>Blocks(r.Blocks).Any(b=>b.Kind==CardBlockKind.Effect&&Async(b.Effect))))
                review.Add(CustomCardNames.Name(group.Key,CustomCardNames.Triggers)+"有多组规则与异步操作，新版依次完成后继续，请检查顺序。");
        if(rules.Any(r=>Blocks(r.Blocks).Any(b=>Random(b.Object)||Values(b.Value).Concat(Values(b.Condition)).Any(v=>Random(v.Object)))))
            review.Add("旧稿引用随机对象，请检查每次抽样的位置。使用选择并记住对象节点可复用同一目标。");
        var g=new CardBlueprint();int count=0;float row=40;
        CardGraphNode Node(CardNodeKind kind,float x,float y)
        {
            if(++count>1024)throw new InvalidOperationException(Format("旧稿过大，原稿保持不变。"));return g.Add(kind,x,y);
        }
        void Object(CardObjectReference value,CardGraphNode n)
        {
            n.Subject=value?.Kind??CardObjectKind.Self;n.VariableId=value?.VariableId??"";
            if(n.Subject==CardObjectKind.Saved)g.Edges.Add(new(){From=n.VariableId,Output="result",To=n.Id,Input="object"});
        }
        void Value(CardValue v,CardGraphNode parent,string port,int depth=0)
        {
            if(v==null||depth>12)throw new InvalidOperationException(Format("旧稿表达式无效或过深。"));
            if(v.Kind==CardValueKind.Number)
            {
                var literal=parent.Operand(port);literal.Value=v.Number;literal.Kind=v.NumberKind;literal.Format=v.NumberFormat;literal.IsSet=true;return;
            }
            if(v.Kind==CardValueKind.Variable){g.Edges.Add(new(){From=v.VariableId,Output="result",To=parent.Id,Input=port});return;}
            var n=Node(CardNodeKind.Value,parent.X-280,parent.Y+140+depth*25);n.ValueKind=v.Kind;n.Field=v.Field;n.ResourceId=v.ResourceId;Object(v.Object,n);
            if(v.Kind==CardValueKind.Read&&v.Field==CardDataField.HealthPercent&&v.NumberKind==CardNumberKind.Value)
            {
                var conversion=Node(CardNodeKind.Value,n.X+120,n.Y+150);conversion.ValueKind=CardValueKind.PercentPoints;g.Link(n,"result",conversion,"a");g.Link(conversion,"result",parent,port);
            }
            else g.Link(n,"result",parent,port);
            for(int i=0;i<(v.Inputs?.Count??0);i++)Value(v.Inputs![i],n,new[]{"a","b","c"}[i],depth+1);
        }
        CardGraphNode? Sequence(List<CardRuleBlock> blocks,CardGraphNode parent,string port,int depth=0)
        {
            if(blocks==null||depth>12)throw new InvalidOperationException(Format("旧稿控制结构无效或过深。"));
            CardGraphNode previous=parent;string output=port;CardGraphNode? first=null;
            foreach(var b in blocks)
            {
                if(b==null)throw new InvalidOperationException(Format("旧稿含空步骤。"));
                var kind=b.Kind switch {CardBlockKind.Effect=>CardNodeKind.Effect,CardBlockKind.If=>CardNodeKind.If,CardBlockKind.Repeat=>CardNodeKind.Repeat,CardBlockKind.ForEach=>CardNodeKind.ForEach,CardBlockKind.RememberNumber=>CardNodeKind.CaptureNumber,CardBlockKind.RememberObject=>CardNodeKind.CaptureObject,CardBlockKind.Stop=>CardNodeKind.Stop,CardBlockKind.PickEnemy=>CardNodeKind.PickEnemy,CardBlockKind.PickFriend=>CardNodeKind.PickFriend,CardBlockKind.PickFromSet=>CardNodeKind.PickFromSet,_=>CardNodeKind.Unsupported};
                var n=Node(kind,previous.X+300,previous.Y+(output=="next"?0:220));n.Id=b.Id;n.Effect=b.Effect;n.ResourceId=b.ResourceId;Object(b.Object,n);
                if(kind==CardNodeKind.PickEnemy)n.Subject=CardObjectKind.Enemies;
                if(kind==CardNodeKind.PickFriend)n.Subject=CardObjectKind.Friends;
                if(kind==CardNodeKind.PickFromSet&&!g.Edges.Any(e=>e.To==n.Id&&e.Input=="object"))
                {
                    var source=Node(CardNodeKind.Object,n.X-350,n.Y+200);source.Subject=n.Subject;g.Link(source,"result",n,"object");
                }
                if(kind==CardNodeKind.Effect)n.ManyTargets=!CustomCardNames.Single(n.Subject);
                if(kind==CardNodeKind.CaptureNumber||kind==CardNodeKind.CaptureObject)n.Label=b.VariableName;
                // Convert direct random effects into an explicit, once-per-step capture.
                if(kind==CardNodeKind.Effect&&Random(b.Object))
                {
                    var capture=Node(CardNodeKind.CaptureObject,n.X,n.Y);capture.Subject=b.Object.Kind;capture.Label=Format("随机选择对象");n.X+=300;
                    g.Link(previous,output,capture,"in");g.Link(capture,"next",n,"in");g.Link(capture,"result",n,"object");n.Subject=CardObjectKind.Self;
                }
                else g.Link(previous,output,n,"in");
                first??=n;
                if(kind==CardNodeKind.If)Value(b.Condition,n,"condition");
                if(kind==CardNodeKind.Repeat||kind==CardNodeKind.CaptureNumber||(kind==CardNodeKind.Effect&&CustomCardNames.HasAmount(b.Effect)))Value(b.Value,n,"value");
                if(CardNodeCatalog.IsBranch(kind)){if(CardNodeCatalog.IsPicker(kind))n.VariableName=b.VariableName;Sequence(b.Then,n,"then",depth+1);Sequence(b.Else,n,"else",depth+1);}
                if(kind==CardNodeKind.Repeat)Sequence(b.Then,n,"body",depth+1);
                if(kind==CardNodeKind.ForEach)
                {
                    // v1 allowed a per-object predicate. Keep it inside the matching scope.
                    var predicate=Node(CardNodeKind.If,n.X+300,n.Y+220);predicate.Label=Format("逐个对象的条件");
                    g.Link(n,"body",predicate,"in");Value(b.Condition,predicate,"condition");Sequence(b.Then,predicate,"then",depth+1);
                }
                previous=n;output="next";
            }
            return first;
        }
        foreach(var grouped in rules.GroupBy(r=>r.Trigger))
        {
            if(grouped.Key>CardRuleTrigger.Discard)
            {
                foreach(var r in grouped){var n=Node(CardNodeKind.Unsupported,40,row);n.Id=r.Id;n.Label=Format("旧监听 · {0}（原稿已保留）", (r.Trigger==CardRuleTrigger.AfterUseHurt?Format("使用后受到伤害"):r.Trigger==CardRuleTrigger.AfterUseRoundStart?Format("使用后回合开始"):Format("使用后回合结束")));row+=220;}continue;
            }
            var entry=Node(CardNodeKind.Entry,40,row);entry.Trigger=grouped.Key;row+=560;CardGraphNode previous=entry;
            foreach(var r in grouped)
            {
                if(grouped.Count()==1&&r.Condition.Kind==CardValueKind.Exists&&r.Condition.Object.Kind==CardObjectKind.Self)
                {entry.Id=r.Id;Sequence(r.Blocks,entry,"next");continue;}
                var guard=Node(CardNodeKind.If,previous.X+300,previous.Y);guard.Id=r.Id;guard.Label=Format("触发条件");
                g.Link(previous,"next",guard,"in");Value(r.Condition,guard,"condition");Sequence(r.Blocks,guard,"then");previous=guard;
            }
        }
        LegacyBlueprintLayout.Arrange(g);return g;
    }
    private static void CheckBlocks(List<CardRuleBlock>? sequence,int depth)
    {
        if(sequence==null||depth>12&&sequence.Count>0)throw new InvalidOperationException("旧控制步骤为空或嵌套过深。");
        foreach(var b in sequence)
        {
            if(b==null||b.Object==null||b.VariableName==null||b.ResourceId==null||b.Object.VariableId==null||
                !Enum.IsDefined(typeof(CardBlockKind),b.Kind)||!Enum.IsDefined(typeof(CardObjectKind),b.Object.Kind)||
                !Enum.IsDefined(typeof(CardEffectKind),b.Effect))throw new InvalidOperationException("旧步骤的类型、对象或变量损坏。");
            CheckValue(b.Value,0);CheckValue(b.Condition,0);
            CheckBlocks(b.Then,depth+1);CheckBlocks(b.Else,depth+1);
        }
    }
    private static void CheckValue(CardValue? value,int depth)
    {
        if(value==null||depth>12||value.Object==null||value.Object.VariableId==null||value.Inputs==null||value.Inputs.Count>3||
            value.ResourceId==null||value.VariableId==null||!Enum.IsDefined(typeof(CardObjectKind),value.Object.Kind)||
            !Enum.IsDefined(typeof(CardValueKind),value.Kind)||!Enum.IsDefined(typeof(CardDataField),value.Field))
            throw new InvalidOperationException("旧表达式的数据源、对象或输入端口损坏。");
        foreach(var child in value.Inputs)CheckValue(child,depth+1);
    }
}

internal static class LegacyBlueprintLayout
{
    public static void Arrange(CardBlueprint graph)
    {
        var placed=new Dictionary<string,(int Column,int Row)>();var occupied=new HashSet<string>();
        var remaining=graph.Nodes.ToList();int limit=remaining.Count+1;
        while(remaining.Count>0&&limit-->0)
        {
            bool progress=false;
            foreach(var node in remaining.ToArray())
            {
                var parents=graph.Edges.Where(e=>e.To==node.Id&&graph.Nodes.Any(n=>n.Id==e.From)).Select(e=>e.From).Distinct().ToArray();
                if(parents.Any(p=>!placed.ContainsKey(p)))continue;
                int column=parents.Length==0?0:parents.Max(p=>placed[p].Column)+1;
                int row=parents.Length==0?0:(int)Math.Round(parents.Average(p=>placed[p].Row));
                while(occupied.Contains(column+"/"+row))row++;
                occupied.Add(column+"/"+row);placed[node.Id]=(column,row);node.X=30+column*412;node.Y=30+row*350;
                remaining.Remove(node);progress=true;
            }
            if(!progress)break;
        }
        int extra=placed.Count==0?0:placed.Values.Max(p=>p.Row)+1;
        foreach(var node in remaining){node.X=30;node.Y=30+350*extra++;}
    }
}
