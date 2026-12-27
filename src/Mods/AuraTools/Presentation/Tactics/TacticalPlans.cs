using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private static readonly string[] Weights={"禁止","强烈避免","尽量避免","普通","优先","强烈优先"};
    private static readonly string[] Subjects={"任意行动","打出手牌","使用技能","攻击","护盾","治疗","引燃队友","消耗余烬","结束行动",
        "选择目标","选择焚毁牌","选择弃牌","选牌","选择化身","其他选项","确认","取消"};
    private static readonly string[] Facts={"始终","全部满足","任一满足","取反","自身生命％","自身护盾","魔能","回合","手牌数","敌人数","队友数",
        "最低队友生命％","目标生命","目标生命％","目标护盾","友方目标（1）","实扣费用","自身状态层数","目标状态层数","职业匹配（1）","指定手牌数",
        "技能剩余冷却","含标签（1）","上次行动匹配（1）","曾跳过效果（1）","公开威胁","基础伤害","基础治疗","基础护盾"};
    private static readonly string[] Compares={"等于","小于","不高于","大于","不低于","不等于"};
    private static readonly string[] Modes={"本地决策","逐步决策","回合计划","复杂局面"};
    private ViewComponent Pick(string key,int index,string[] values,Action<int> select,Func<int,bool>? enabled=null,bool defer=false)
    {
        return Selector(key,index,values,n=>{if(defer)select(n);else Edit(()=>select(n));},enabled);
    }
    private ViewComponent Number(string key,string label,int n,Action<int> set)=>
        Setting(label,"",NumericInput(key,label,n,set));
    private ViewComponent NumericInput(string key,string label,int n,Action<int> set)
    {
        string value=invalid.TryGetValue(key,out var wrong)?wrong.value:n.ToString(CultureInfo.InvariantCulture);
        return Input("Input"+key,label,value,v=>
        {
            if(int.TryParse(v,out var parsed)){invalid.Remove(key);set(parsed);}
            else invalid[key]=(label,v);
        });
    }
    private static string[] DistinctLabels(IEnumerable<string> labels)
    {
        var array=labels.ToArray();
        foreach(var group in array.Select((label,i)=>(label,i)).GroupBy(x=>x.label).Where(g=>g.Count()>1))
        {
            int n=1;foreach(var item in group)array[item.i]=item.label+"（"+n+++"）";
        }
        return array;
    }
    private ViewComponent Career(string key,string id,Action<string> set,bool all)
    {
        var ids=careers.Keys.ToList();
        int index=ids.IndexOf(id);
        if(index<0&&ids.Count(x=>careers[x]==id)==1)index=ids.FindIndex(x=>careers[x]==id);
        ids.Insert(0,"");
        var names=DistinctLabels(ids.Select(x=>x.Length==0?all?"全部职业":"选择职业":careers[x]));
        if(index<0&&id.Length>0)
        {
            return Pick(key,names.Length,names.Concat(new[]{"原职业不可用，请重新选择"}).ToArray(),i=>set(ids[i]),i=>i<ids.Count&&(i>0||all));
        }
        return Pick(key,index+1,names,i=>set(ids[i]),i=>i>0||all);
    }
    private TacticalPlan Selected=>local?temporary:Library.Plans[plan];
    private static TacticalRule NewRule()=>new(){Name="新原则",Weight=TacticalWeight.Prefer,Subject=TacticalSubject.Card};
    private string Summary(TacticalRule item)
    {
        var c=item.When;
        if(!seat&&c.RequiresHistory())return "依赖上次自动行动，请更换条件。";
        string act=Weights[(int)item.Weight]+Subjects[(int)item.Subject];
        if(c.Fact==TacticalFact.Always)return act;
        if(c.Children.Count>0||c.Key.Length!=0)return "满足指定条件时，"+act;
        string metric=c.Fact==TacticalFact.LowestAllyPercent?"队友最低生命％":Facts[(int)c.Fact];
        bool percent=metric.EndsWith("％",StringComparison.Ordinal);
        return metric.TrimEnd('％')+Compares[(int)c.Compare]+c.Value+(percent?"%":"")+" 时，"+act;
    }
    private string ruleFilter="";
    private int rulePage;
    private void Plans(List<ViewComponent> r)
    {
        var d=Library;
        var current=Selected;
        if(rule<0||rule>=current.Rules.Count)
        {
            if(manage){ManagePlans(r);return;}
            r.Add(Title(local?"本场临时原则":"战术原则"));
            if(!local)r.Add(Setting("当前方案",d.Plans[Binding].Name,Link("ManagePlans","管理方案",()=>manage=true)));
            else r.Add(Note("战斗结束后清除，只约束当前功能。"));
            const int size=10;
            var matches=GuiDirectory.Filter(Enumerable.Range(0,current.Rules.Count),ruleFilter,
                i=>current.Rules[i].Name,i=>Summary(current.Rules[i]));
            if(current.Rules.Count>size||ruleFilter.Length>0)
            {
                handlers.Add("FindRule",v=>{ruleFilter=v??"";rulePage=0;});
                r.Add(G.Search("FindRule",ruleFilter,"搜索名称、行动或条件"));
            }
            rulePage=Math.Min(rulePage,Math.Max(0,matches.Length-1)/size);
            var indices=matches.OrderBy(i=>current.Rules[i].Weight!=TacticalWeight.Forbid).Skip(rulePage*size).Take(size).ToArray();
            foreach(bool hard in new[]{true,false})
            {
                var items=indices.Where(i=>(current.Rules[i].Weight==TacticalWeight.Forbid)==hard).ToArray();
                if(items.Length==0)continue;
                r.Add(Title(hard?"强制限制":"行动倾向"));
                foreach(var i in items)
                {
                    var row=current.Rules[i];
                    handlers.Add("Rule"+i,_=>rule=i);
                    r.Add(G.DataRow("Rule"+i,row.Name,Summary(row)));
                }
            }
            if(matches.Length>size)
            {
                handlers.Add("Rules/Prev",_=>rulePage--);
                handlers.Add("Rules/Next",_=>rulePage++);
                r.Add(GuiDirectory.Pages("Rules",rulePage,matches.Length,size));
            }
            if(current.Rules.Count>0&&matches.Length==0)r.Add(Note("没有匹配的原则。"));
            if(current.Rules.Count==0)r.Add(Note("尚无自定义原则。禁止项直接排除候选，其他倾向只改变优先级。"));
            r.Add(Setting("添加原则","可限定职业、对象和触发条件。",
                Button("NewRule","添加",()=>Edit(()=>{current.Rules.Add(NewRule());rule=current.Rules.Count-1;}),current.Rules.Count<64)));
            if(!local&&battle.HasValue)r.Add(Setting("本场临时","本场结束后清除。",Link("Temporary","编辑",()=>local=true)));
            return;
        }
        var entry=current.Rules[rule];
        r.Add(Title("编辑原则"));
        r.Add(Setting("名称","",Input("InputRule","原则名称",entry.Name,v=>entry.Name=v)));
        r.Add(Setting("作用范围","",Pick("Subject",(int)entry.Subject,Subjects,v=>entry.Subject=(TacticalSubject)v,v=>(TacticalSubject)v!=TacticalSubject.Confirm)));
        r.Add(Setting("处理方式","禁止会排除该行动，其他选项调整倾向。",Pick("Weight",(int)entry.Weight,Weights,v=>entry.Weight=(TacticalWeight)v)));
        r.Add(Title("生效条件"));Condition(r,entry.When,"C",0);
        r.Add(Title("限定范围"));
        r.Add(Setting("适用职业","",Career("Career",entry.Career,v=>entry.Career=v,true)));
        r.Add(Setting("限定对象","牌名、技能或目标，可留空。",Input("InputDefinition","对象名称",entry.Definition,v=>entry.Definition=v.Trim())));
        r.Add(Setting("移除这条原则","应用更改前可以放弃整个草稿。",Link("RemoveRule","移除",()=>confirmation=("移除「"+entry.Name+"」？",()=>Edit(()=>{current.Rules.RemoveAt(rule);rule=-1;})))));
    }
    private void ManagePlans(List<ViewComponent> rows)
    {
        var d=Library;
        rows.Add(Title("方案管理"));
        rows.Add(Setting("当前方案","切换后将作为正在使用的方案。",Pick("Plan",Binding,d.Plans.Select(p=>p.Name).ToArray(),n=>plan=Binding=n)));
        rows.Add(Setting("名称","",Input("InputPlan","方案名称",Selected.Name,v=>Selected.Name=v.Trim())));
        rows.Add(Setting("新方案","新建后可以添加战术原则。",Button("NewPlan","创建",()=>Edit(()=>AddPlan(new TacticalPlan{Name="新方案"})),d.Plans.Count<32)));
        rows.Add(Setting("分享方案","仅交换战术原则，不包含个人配置。",Link("Share",sharing?"收起":"展开",()=>sharing=!sharing)));
        if(sharing)
        {
            rows.Add(Setting("导出当前方案","",Link("Export","导出",()=>confirmation=("将当前方案写入 Tactics/Exchange/Plan.json 并替换已有文件？",()=>
            {
                var result=api.Export(Selected);status=result.IsSuccess?"已导出到 Tactics/Exchange/Plan.json":result.Error.Message;
            }))));
            rows.Add(Setting("导入为新方案","",Button("Import","导入",()=>
            {
                var result=api.Import();
                if(!result.IsSuccess)status=result.Error.Message;
                else if(!seat&&result.Value.Rules.Any(x=>x.When.RequiresHistory()))status="该方案依赖上次自动行动，顾问无法使用。";
                else Edit(()=>AddPlan(result.Value));
            },d.Plans.Count<32)));
        }
        if(d.Plans.Count>1)rows.Add(Setting("移除当前方案","仅在应用后生效。",Link("RemovePlan","移除",()=>
        {
            int next=plan==0?1:0;
            confirmation=($"移除「{Selected.Name}」并切换到「{d.Plans[next].Name}」？",()=>Edit(()=>
            {
                d.Plans.RemoveAt(plan);plan=Binding=0;rule=-1;
            }));
        })));
    }
    private void AddPlan(TacticalPlan value)
    {
        value.Name=value.Name.Trim();
        if(Library.Plans.Any(p=>p.Name.Equals(value.Name,StringComparison.OrdinalIgnoreCase)))
        {
            int n=1;string stem=value.Name.Substring(0,Math.Min(34,value.Name.Length));
            do{value.Name=stem+" "+n++;}while(Library.Plans.Any(p=>p.Name.Equals(value.Name,StringComparison.OrdinalIgnoreCase)));
        }
        Library.Plans.Add(value);plan=Binding=Library.Plans.Count-1;local=manage=false;rule=-1;
    }
    private void Condition(List<ViewComponent> list,TacticalCondition c,string path,int depth)
    {
        list.Add(Setting("条件类型","",Pick(path,(int)c.Fact,Facts,v=>
        {
            void Change()
            {
                c.Fact=(TacticalFact)v;c.Key="";
                if(v is 1 or 2 or 3)
                {
                    if(c.Children.Count==0)c.Children.Add(new TacticalCondition());
                    if(v==3&&c.Children.Count>1)c.Children.RemoveRange(1,c.Children.Count-1);
                }
                else c.Children.Clear();
            }
            if(c.Children.Count>(v==3?1:0)&&v is not (1 or 2))confirmation=("切换条件将移除不再适用的子条件，是否继续？",()=>Edit(Change));
            else Edit(Change);
        },v=>(TacticalFact)v!=TacticalFact.Threat&&(depth<5||v is not (1 or 2 or 3))&&(seat||(TacticalFact)v is not (TacticalFact.Previous or TacticalFact.PreviousSkipped)),defer:true)));
        if(c.Fact==TacticalFact.Always)return;
        if(c.Fact is TacticalFact.All or TacticalFact.Any or TacticalFact.Not)
        {
            for(int i=0;i<c.Children.Count;i++)
            {
                int at=i;string part=path+"_"+i;
                list.Add(Row(Text("条件 "+(i+1)),Button("Minus"+part,"移除",()=>Edit(()=>c.Children.RemoveAt(at)),c.Children.Count>1)));
                Condition(list,c.Children[i],part,depth+1);
            }
            if(c.Fact!=TacticalFact.Not)list.Add(Button("Plus"+path,"添加同组条件",()=>Edit(()=>c.Children.Add(new TacticalCondition())),c.Children.Count<8));
            return;
        }
        if(c.Fact==TacticalFact.Career)list.Add(Setting("职业","",Career(path+"Career",c.Key,v=>c.Key=v,false)));
        if(c.Fact is TacticalFact.Buff or TacticalFact.TargetBuff or TacticalFact.HandContains or
            TacticalFact.SkillCooldown or TacticalFact.Tag or TacticalFact.Previous)
            list.Add(Setting("匹配对象","",Input("InputKey"+path,"对象名称",c.Key,v=>c.Key=v.Trim())));
        string label=Facts[(int)c.Fact].EndsWith("％",StringComparison.Ordinal)?"生命比例（%）":"比较数值";
        list.Add(Setting(label,"",G.PreferencePair("Comparison"+path,
            Pick("Compare"+path,(int)c.Compare,Compares,v=>c.Compare=(TacticalCompare)v),
            NumericInput("Number"+path,label,c.Value,v=>c.Value=v))));
    }
}
