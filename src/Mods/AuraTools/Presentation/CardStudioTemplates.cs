using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private static readonly string[] Templates =
    {
        "空白蓝图", "直接伤害", "护盾后攻击", "生命低于一半强化", "群体攻击", "三段攻击",
        "抽牌后获得护盾", "已有状态条件", "丢弃时获得护盾", "选牌后继续", "抽到时获得能量",
        "随机敌人和空目标分支", "从友方集合随机给予护盾"
    };

    // Templates are editable node graphs, never alternate effect scripts or references to another author's work.
    private Result<WorkBlueprint> BuildTemplate(int preset)
    {
        if (workshop is not IWorkshopBlueprintApi nodes || preset<0 || preset>=Templates.Length)
            return Result<WorkBlueprint>.Failure(CoreErrorCode.SourceUnavailable,"此模板暂不可用。");
        var graph=new WorkBlueprint { Targeted=preset is 0 or 1 or 2 or 3 or 5 or 7 };
        CoreError? failure=null;
        WorkBlueprintNode Add(string type,int column,int row=0,int? amount=null,string? actor=null)
        {
            var created=nodes.CreateNode(type,"n"+graph.Nodes.Count);
            if (!created.IsSuccess)
            {
                failure??=created.Error;
                return new WorkBlueprintNode();
            }
            var node=created.Value;
            node.X=column*364;
            node.Y=row*268;
            if (actor!=null)node.Actor=actor;
            if (amount.HasValue)node.Numbers["a"]=new WorkOperand {Filled=true,Value=amount.Value};
            graph.Nodes.Add(node);
            return node;
        }
        void Link(WorkBlueprintNode from,WorkBlueprintNode to,string output="next",string input="in") =>
            graph.Edges.Add(new WorkEdge {From=from.Id,Output=output,To=to.Id,Input=input});
        var trigger=preset switch { 8=>"Discard",10=>"Draw",_=>"Use" };
        var entry=Add("entry."+trigger,preset is 3 or 7 ? 1 : 0);
        switch (preset)
        {
            case 0: break;
            case 1:
                Link(entry,Add("effect.Damage",1,amount:6));
                break;
            case 2:
            case 9:
            {
                var first=preset==2 ? Add("effect.Shield",1,amount:5) : Add("effect.SelectFromDeck",1,amount:1);
                Link(entry,first);
                Link(first,preset==2 ? Add("effect.Damage",2,amount:6) : Add("effect.Shield",2,amount:3));
                break;
            }
            case 3:
            case 7:
            {
                var branch=Add("node.If",2);
                var compare=Add(preset==3?"value.Less":"value.Greater",1,1);
                var read=Add(preset==3?"value.Read.HealthPercent":"value.Read.BuffStacks",0,1,actor:preset==3?"Self":"Target");
                if (preset==7)
                {
                    read.StatusId=DefaultTemplateStatus();
                }
                compare.Numbers["b"]=new WorkOperand {Filled=true,Value=preset==3 ? 0.5 : 0,Ratio=preset==3,Percent=preset==3};
                Link(entry,branch);
                Link(read,compare,"result","a");
                Link(compare,branch,"result","condition");
                Link(branch,Add("effect.Damage",3,amount:12),"then");
                Link(branch,Add("effect.Damage",3,1,6),"else");
                break;
            }
            case 4:
            {
                var each=Add("node.ForEach",1,actor:"Enemies");
                var branch=Add("node.If",2);
                var alive=Add("value.Exists",1,1,actor:"Current");
                Link(entry,each);
                Link(each,branch,"body");
                Link(alive,branch,"result","condition");
                Link(branch,Add("effect.Damage",3,amount:4,actor:"Current"),"then");
                break;
            }
            case 5:
            {
                var repeat=Add("node.Repeat",1,amount:3);
                Link(entry,repeat);
                Link(repeat,Add("effect.Damage",2,amount:2),"body");
                break;
            }
            case 6:
            {
                var draw=Add("effect.Draw",1,amount:2);
                var shield=Add("effect.Shield",2);
                shield.Numbers["a"]=new WorkOperand();
                Link(entry,draw);
                Link(draw,shield);
                Link(Add("value.Read.HandCount",1,1),shield,"result","value");
                break;
            }
            case 8: Link(entry,Add("effect.Shield",1,amount:3)); break;
            case 10: Link(entry,Add("effect.Energy",1,amount:1)); break;
            case 11:
            case 12:
            {
                bool enemy=preset==11;
                // PickFromSet always reads its wired collection. Preserve the catalog's default for the unused literal.
                var pick=Add(enemy?"node.PickEnemy":"node.PickFromSet",1);
                pick.VariableName=enemy?"本次选中的敌人":"本次选中的友方";
                Link(entry,pick);
                if(!enemy)Link(Add("object.Friends",0,1),pick,"result","object");
                var effect=Add(enemy?"effect.Damage":"effect.Shield",2,amount:6,actor:"Self");
                Link(pick,effect,"then");
                Link(pick,effect,"result","object");
                if(enemy)Link(pick,Add("effect.Shield",2,1,3),"else");
                break;
            }
        }
        return failure!=null?Result<WorkBlueprint>.Failure(failure):Result<WorkBlueprint>.Success(graph);
    }

    private Result<Unit> NewBlueprint(int preset)
    {
        var built=BuildTemplate(preset);
        if(!built.IsSuccess)return Fault(built.Error);
        var graph=built.Value;
        var statusRead=graph.Nodes.FirstOrDefault(n=>n.TypeId=="value.Read.BuffStacks");
        var opened=workshop.OpenDraft(WorkKind.Card,"w"+Guid.NewGuid().ToString("N"),true);
        if(!opened.IsSuccess)return Fault(opened.Error);
        var card=opened.Value.Content;
        card.Name=preset==0?"未命名卡牌":Templates[preset];
        card.Description="";
        card.Origin=preset==0?"自建":"内置模板 · "+Templates[preset];
        card.Nodes.Clear();
        card.Edges.Clear();
        card.Blueprint=graph;
        card.Art=new PixelArt { Width=64, Height=64, Frames={new PixelFrame {Rgba=new byte[64*64*4]}} };
        var activated=ActivateDraft(opened.Value);
        if(!activated.IsSuccess||statusRead==null||statusRead.StatusId.Length!=0)return activated;
        SelectInDiagram(statusRead.Id);
        return Message("请选择要判断的状态，再制作这张卡牌。");
    }

    private string DefaultTemplateStatus()
    {
        // The author can replace this example. Never silently choose a mod's homonym or a stale source.
        var runtime=scopes.Find(ScopeKind.Runtime,null,OwnerRef.System);
        if(!runtime.IsSuccess||runtime.Value.Count!=1||workshop is not IWorkshopExchangeApi sources)return "";
        var query=content.ListContributions(new ContentQuery(runtime.Value[0],ContentKind.Buff,locale:"zh-CN"));
        if(!query.IsSuccess)return "";
        foreach(var name in new[]{"灼烧","中毒","流血"})
        {
            var found=query.Value.Rows.Where(s=>s.Source==ContentSource.Game && IsNamedStatus(s) && s.Name==name).Take(2).ToArray();
            if(found.Length==1 && sources.CurrentStatusSource(found[0].NativeId!).IsSuccess)return found[0].NativeId!;
        }
        return "";
    }
}
