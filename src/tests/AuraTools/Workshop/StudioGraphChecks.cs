using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Content.Tests;

/// <summary>Drive the actual editor through its current view, without manufacturing a graph for the caller.</summary>
internal static class StudioGraphChecks
{
    private static void Check(bool passed,string message)
    {
        if(!passed)throw new InvalidOperationException(message);
    }

    private static void Input(RoundServices world,Func<ViewHost.Instance> current,string key,string? value=null)
    {
        var view=current();
        Check(view.Components.TryGetValue(key,out var action)&&action.Enabled,"不可操作的蓝图控件 "+key);
        var sent=world.Views.Input(view,key,value);
        if(!sent.IsSuccess)throw new InvalidOperationException(key+" "+sent.Error.Message);
    }

    internal static void Run(RoundServices world,Func<ViewHost.Instance> current)
    {
        ViewComponent Part(string key)=>current().Components[key];
        bool Has(string key)=>current().Components.ContainsKey(key);
        void Press(string key,string? value=null)=>Input(world,current,key,value);
        ViewDiagram Diagram()=>Part("Diagram").Diagram!;
        var studio=Part("GraphStudio");
        Check(studio.Children.Count==3 && studio.Children[0].Key=="NodePalette" &&
            studio.Children[1].Key=="GraphBody" && studio.Children[2].Key.StartsWith("Inspector/",StringComparison.Ordinal),
            "蓝图左右面板未与画布分区。");
        Check(Diagram().Nodes.Count==1 && Diagram().Links.Count==0 && Part("B/Targeted").Selected &&
            !Has("Blueprint") && !Has("PreviewExample") && !Has("Dependency"),"新建卡牌没有直接进入使用时蓝图。");
        Press("B/Palette"); Press("B/Inspector");
        Check(Part("GraphStudio").Children.Count==1 && Has("Diagram"),"收起面板应保留画布。");
        Press("B/Palette"); Press("B/Inspector");
        var previous=current();
        Press("B/Filter","造成普通伤害");
        Check(Has("B/Add/effect.Damage") && !Has("B/Add/effect.Shield") &&
            !world.Views.Input(previous,"B/Add/effect.Shield").IsSuccess,"节点库筛选后仍接受过期操作。");
        Press("B/Filter","");
        Press("B/From/next");
        Press("B/Add/effect.Damage");
        var edge=Diagram().Links.Single();
        Check(edge.Output=="next" && edge.Input=="in" && Diagram().Nodes.Count==2 &&
            Part("B/Actor/Target").Selected,"从执行端口添加动作没有连入选中目标伤害。");
        Check(!Has("B/Ratio/a"),"An amount-only node offered a ratio control.");
        Press("B/Number/a","50%");
        Check(Part("B/Number/a").Text!="50%","Damage accepted a percentage.");
        Press("B/Number/a","6");
        Check(Part("B/Number/a").Text=="6","伤害值没有进入选中节点。");

        Press("B/From/next");
        Press("B/Add/effect.Shield");
        Check(Diagram().Links.Count==2,"未能在伤害后添加护盾节点。");
        Press("B/From/next"); Press("B/Nodes"); Press("B/Node/"+edge.To);
        Press("B/To/in");
        Check(Diagram().Links.Count==2 && Diagram().Links.Any(e=>e.From==edge.From && e.To==edge.To),
            "拒绝执行环时破坏原有连线。");
        Press("Close");
        Check(!Has("B/CancelWire")&&Has("Diagram"),"连线中返回应只取消等待连接，不退出工坊。");
        Press("WorkUndo");
        Check(Diagram().Nodes.Count==2 && Diagram().Links.Count==1,"撤销应一次移除新节点与自动连线。");
        Press("WorkRedo");
        Check(Diagram().Nodes.Count==3 && Diagram().Links.Count==2,"重做未恢复已连接动作。");
        Press("WorkUndo");
        Press("B/Edit"); Press("D/Name","目标伤害"); Press("D/Group"); Press("D/Fold");
        Check(Diagram().Nodes.Any(n=>n.Title=="目标伤害") && Diagram().Links.Count==1,"折叠分组后丢失外部连线。");
        Press("D/Fold"); Press("D/Ungroup"); Press("B/Back"); Press("D/Fit");
        Check(Diagram().Links.Single().To==edge.To && Part("B/Number/a").Text=="6",
            "取消分组或调整视口后改变了制卡内容。");

        Press("B/Add/effect.AddBuff");
        Check(Has("B/States") && !Has("B/Status"),"状态编辑不应要求手填原生编号。");
        Press("B/States");
        Check(Has("B/StateSearch"),"状态选择器未提供搜索入口。");
        Press("B/Back"); Press("WorkUndo");
        Press("B/Nodes"); Press("B/Node/"+edge.To);
        Check(Diagram().Nodes.Count==2 && Diagram().Links.Count==1 && Part("B/Number/a").Text=="6" &&
            Part("B/Actor/Target").Selected,"编辑后还原的蓝图与玩家创作内容不一致。");
    }

    internal static void Preview(RoundServices world,Func<ViewHost.Instance> current)
    {
        void Press(string key)=>Input(world,current,key);
        Press("Validate");
        Check(current().Components["StudioMessage"].Text.Contains("检查通过"),"有效的制卡作品未通过检查。");
        Press("More");Press("Practice"); Press("SampleEnemy"); Press("PreviewExample");
        string displayed=string.Join(" ",current().Components.Values.Select(c=>c.Text));
        Check(displayed.Contains("生命 12 → 8") && displayed.Contains("护盾 2 → 0"),
            "试算应在吸收两点护盾后对练习敌人造成四点实际生命损失。");
        Press("B/Back");
    }
}
