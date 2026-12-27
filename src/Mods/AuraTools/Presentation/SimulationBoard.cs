using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation;

/// <summary>Common hand and target selection for two isolated simulation sessions. Only a submitted candidate advances a step.</summary>
internal sealed class SimulationBoard
{
    private string hand="",target="";
    private bool assumptions;
    internal static bool RandomTarget(VisibleUnit unit)=>unit.Active&&unit.Side==VisibleSide.Enemy;
    internal static string UnitName(BattleSnapshot state,string? id)
    {
        for(int i=0;i<state.Units.Count;i++)
            if(state.Units[i].InstanceId==id)return (i+1)+" · "+Name(state.Units[i].Name,"未命名单位");
        return "目标已离场";
    }
    internal void Reset(){hand=target="";assumptions=false;}

    internal IEnumerable<ViewComponent> Draw(BattleSnapshot state,IReadOnlyList<SimulationAction> legal,
        Action<string,Action> bind,Action<SimulationAction,string> submit,int queued,Func<IEnumerable<ViewComponent>> inputs)
    {
        var cards=new List<ViewComponent>();
        var selected=state.Hand.FirstOrDefault(c=>c.InstanceId==hand);
        for(int i=0;i<state.Hand.Count;i++)
        {
            var c=state.Hand[i];
            string key="Hand/"+i;
            bool enabled=legal.Any(x=>x.CardInstance==c.InstanceId);
            if(enabled)bind(key,()=>{hand=c.InstanceId;target="";assumptions=false;});
            cards.Add(GuiControls.DataRow(key,(i+1)+" · "+Name(c.Name,"未命名卡牌"),
                enabled?"门槛 "+c.RequiredPower+"   ·   实扣 "+c.ChargedPower:c.UnavailableReason??"当前不可用",
                enabled?"":"不可用",hand==c.InstanceId,enabled));
        }
        yield return GuiControls.Section("HandHeading","手牌   ·   "+state.Hand.Count);
        if(cards.Count!=0)yield return GuiControls.DetailGrid("HandChoices",cards,2,246);
        if(legal.Count==0)yield return GuiControls.Label("NoActions","当前没有可试算的手牌。");
        else if(selected==null)yield return GuiControls.DetailNote("HandHint","detail.hint","选择一张手牌，查看可选目标。");
        var group=legal.Where(x=>x.CardInstance==hand).ToArray();
        SimulationAction? chosen=null;
        string Destination(SimulationAction action)
        {
            if(action.TargetInstance==null)return selected?.Target==SimulationTarget.Self?"自己":"按规则选取";
            return UnitName(state,action.TargetInstance);
        }
        if(group.Length==1)chosen=group[0];
        else if(group.Length>1)
        {
            yield return GuiControls.Section("TargetHeading","选择目标");
            var targets=new List<ViewComponent>();
            for(int i=0;i<group.Length;i++)
            {
                var play=group[i];
                var unit=state.Units.FirstOrDefault(u=>u.InstanceId==play.TargetInstance);
                string key="Target/"+i;
                bind(key,()=>target=play.TargetInstance??"");
                bool active=target==play.TargetInstance;
                if(active)chosen=play;
                targets.Add(GuiControls.DataRow(key,Destination(play),unit==null?"按规则选取":
                    "生命 "+unit.Health+"/"+unit.MaxHealth+"   ·   护盾 "+unit.Shield,selected:active));
            }
            yield return GuiControls.DetailGrid("TargetChoices",targets,2,246);
        }
        bind("Assumptions",()=>assumptions=!assumptions);
        yield return GuiControls.Fold("Assumptions","随机目标假设"+(queued>0?"   ·   已排入 "+queued+" 个":""),
            assumptions,inputs);
        if(selected!=null&&chosen!=null)
        {
            string name=Name(selected.Name,"未命名卡牌");
            bind("Calculate",()=>submit(chosen,name));
            int position=state.Hand.TakeWhile(card=>card.InstanceId!=selected.InstanceId).Count()+1;
            string targetName=chosen.TargetInstance==null?Destination(chosen):"目标 "+Destination(chosen);
            yield return GuiControls.ContextBar("NextAction",GuiControls.Label("Decision",
                "手牌 "+position+" · "+name+"（实扣 "+selected.ChargedPower+"） → "+targetName),
                GuiControls.Primary("Calculate","试算这一步"));
        }
    }
    private static string Name(string? name,string fallback)=>string.IsNullOrWhiteSpace(name)?fallback:name!;
}
