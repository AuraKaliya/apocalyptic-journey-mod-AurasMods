using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Content.Tests;

internal static class StudioTemplateChecks
{
    internal static void Run(RoundServices world,Func<ViewHost.Instance> current)
    {
        ViewComponent Part(string key)=>current().Components[key];
        void Press(string key)
        {
            var sent=world.Views.Input(current(),key);
            if(!sent.IsSuccess)throw new InvalidOperationException(key+" "+sent.Error.Message);
        }
        var names=new[]{"直接伤害","护盾后攻击","生命低于一半强化","群体攻击","三段攻击","抽牌后获得护盾",
            "已有状态条件","丢弃时获得护盾","选牌后继续","抽到时获得能量","随机敌人和空目标分支","从友方集合随机给予护盾"};
        // Keep the original unsaved example active for the caller's subsequent save and duplicate operations.
        foreach(int preset in Enumerable.Range(1,names.Length).OrderBy(i=>i==2))
        {
            string name=names[preset-1];
            void Check(bool ok,string why)
            {
                if(!ok)throw new InvalidOperationException(name+"  "+why);
            }
            Press("Library");
            Press("Templates");
            Press("Category/0");
            string action="Example/"+preset;
            if(!current().Components.ContainsKey(action))Press("ExamplesNext");
            Press(action);
            Check(Part("Center/Example").Text==name,"作品库的模板名称有误。");
            Press("UseTemplate");Press("DropThenOpen");
            Check(Part("WorkTitle").Text.Contains(name) && Part("Save").Enabled,"打开模板应创建独立的未保存作品。");
            var graph=Part("Diagram").Diagram!;
            foreach(var a in graph.Nodes)
            {
                Check(a.X>=graph.OriginX && a.Y>=graph.OriginY &&
                    (a.X+a.Width-graph.OriginX)*graph.Scale<=ViewDiagram.ViewWidth+1 &&
                    (a.Y+a.Height-graph.OriginY)*graph.Scale<=ViewDiagram.ViewHeight+1,"新建时节点在视野之外。");
                Check(!graph.Nodes.Any(b=>a!=b && a.X+a.Width>b.X && b.X+b.Width>a.X &&
                    a.Y+a.Height>b.Y && b.Y+b.Height>a.Y),"模板节点重叠。");
            }
            bool Node(int i,string title,string detail="")
            {
                var n=graph.Nodes.Single(n=>n.Id=="n"+i);
                return n.Title==title && n.Detail.Contains(detail);
            }
            bool Link(int a,int b,string output="next",string input="in")=>
                graph.Links.Any(e=>e.From=="n"+a && e.To=="n"+b && e.Output==output && e.Input==input);
            bool Actor(int i,string choice)
            {
                var field=graph.Nodes.Single(n=>n.Id=="n"+i).Fields.Single(f=>f.Id=="object");
                return field.Kind=="choice"&&field.Options.Zip(field.Captions,(id,caption)=>id==choice&&caption==field.Value).Any(match=>match);
            }
            Check(Node(0,preset switch {8=>"本牌丢弃时",10=>"本牌抽到时",_=>"本牌使用时"}) && Link(0,1),"触发时机或首个动作错误。");
            Check(preset switch
            {
                1=>Node(1,"造成普通伤害","6"),
                2=>Node(1,"给予护盾","5") && Link(1,2) && Node(2,"造成普通伤害","6"),
                3 or 7=>(preset==3 ? Node(3,"生命百分比","使用者") && Node(2,"小于","50%") :
                    Node(3,"指定状态层数","选中目标") && Node(2,"大于","0")) &&
                    Link(3,2,"result","a") && Link(2,1,"result","condition") &&
                    Link(1,4,"then") && Node(4,"造成普通伤害","12") && Link(1,5,"else") && Node(5,"造成普通伤害","6"),
                4=>Node(1,"逐个对象执行","敌方全体") && Actor(1,"Enemies") && Link(1,2,"body") && Link(3,2,"result","condition") &&
                    Node(3,"对象存在","当前对象") && Actor(3,"Current") && Link(2,4,"then") && Node(4,"造成普通伤害","4") && Actor(4,"Current"),
                5=>Node(1,"重复若干次","3") && Link(1,2,"body") && Node(2,"造成普通伤害","2"),
                6=>Node(1,"使用者抽牌","2") && Link(1,2) && Node(2,"给予护盾","手牌数量") &&
                    Link(3,2,"result","value") && Node(3,"手牌数量"),
                8=>Node(1,"给予护盾","3"),
                9=>Node(1,"从抽牌堆选牌入手","1") && Link(1,2) && Node(2,"给予护盾","3"),
                10=>Node(1,"使用者获得能量","1"),
                11=>Node(1,"随机选择一个敌人") && Link(1,2,"then") && Link(1,2,"result","object") &&
                    Node(2,"造成普通伤害","6") && Link(1,3,"else") && Node(3,"给予护盾","3"),
                12=>Node(2,"所有友方（含使用者）") && Link(2,1,"result","object") &&
                    Link(1,3,"then") && Link(1,3,"result","object") && Node(3,"给予护盾","6"),
                _=>false
            },"效果、数值或连线不符合模板。"+string.Join(" / ",graph.Nodes.Select(n=>n.Title+" "+n.Detail)));
            bool missing=preset==7&&graph.Nodes.Any(n=>n.Issue&&n.Fields.Any(f=>f.Kind=="status"&&f.Value=="选择状态"));
            if(missing)
            {
                Check(Part("StudioMessage").Text.Contains("状态") && Part("B/States").Enabled,"缺失状态时应定位并提示补选。");
                Press("B/States");
                Check(current().Components.ContainsKey("B/StateSearch"),"不能从目录补选状态。");
                Press("B/Back");
            }
            Press("Validate");
            var result=Part("StudioMessage").Text;
            Check(missing ? !result.Contains("检查通过") : result.Contains("检查通过"),result);
            Press("Card");
            Check(Part(preset is 1 or 2 or 3 or 5 or 7 ? "Aim" : "NoAim").Selected,"用牌时选取目标的规则错误。");
            if(preset==1)
            {
                Press("Art");
                var canvas=Part("Paint").Pixels!;
                Check(canvas.Width==64 && canvas.Height==64 && canvas.Rgba.All(b=>b==0),"应直接进入 64×64 透明卡面。");
            }
            Press("Graph");
            if(preset==8)
            {
                Press("B/Nodes");Press("B/Node/n1");Press("B/Actor/Target");
                Press("Card");
                Check(!current().Components.ContainsKey("RestoreTarget")&&Part("TargetConflict").Text.Contains("丢弃时")
                    &&Part("NoAim").Selected&&!Part("Craft").Enabled,"丢弃时缺少选中目标不能通过修改出牌方式修复。");
                Press("LocateIssue");
                Check(Part("B/Actor/Target").Selected,"没有定位到丢弃时错误引用目标的节点。");
                Press("B/Actor/Self");
                Press("Card");
                Check(Part("NoAim").Selected&&Part("Craft").Enabled,"修正节点后不应改变技能牌的使用方式。");
                Press("Graph");
            }
            if(preset==3)
            {
                Press("B/Nodes");Press("B/Node/n2");
                Check(Part("B/Number/b").Text=="50%","阈值应按百分比显示。");
                Press("B/Ratio/b");
                Check(Part("B/Number/b").Text=="0.5","同一阈值切换为比例小数时数值变化。");
                Press("B/Percent/b");
                Check(Part("B/Number/b").Text=="50%","切回百分比时数值变化。");
            }
            if(preset==12)
            {
                Press("More");Press("Practice");Press("SampleFriend");Press("PreviewExample");
                Check(Part("StudioMessage").Text.Contains("练习伙伴")&&Part("StudioMessage").Text.Contains("护盾 0 → 6"),Part("StudioMessage").Text);
                Press("B/Back");
            }
        }
    }
}
