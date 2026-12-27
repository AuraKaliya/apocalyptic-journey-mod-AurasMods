using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Content.Tests;

// No host assemblies or live combat. A second capture deliberately reports a changed opponent.
internal sealed class StudioBattleExample:ISimulationSource
{
    private int calls;
    internal bool TacticalCards {get;set;}
    public Result<SimulationCapture> Read(ScopeRef battle,OwnerRef owner,object issuer)
    {
        T Make<T>(params object?[] args)=>(T)Activator.CreateInstance(typeof(T),System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,
            null,args,null)!;
        var units=new[]{Make<VisibleUnit>("hero","使用者",VisibleSide.LocalPlayer,28,36,3,true,new[]{Make<VisibleBuff>("guard",2)},true),
            Make<VisibleUnit>("enemy","示例敌人",VisibleSide.Enemy,++calls==1?19:12,26,4,true,null,true)};
        var empty=new Dictionary<string,float>();
        var cards=TacticalCards?new[]{
            Make<VisibleHandCard>("hit","attack","打击",1,1,true,SimulationTarget.Selected,null,new[]{"enemy"}),
            Make<VisibleHandCard>("guard","defense","防御",1,1,true,SimulationTarget.Self,null,null)
        }:Array.Empty<VisibleHandCard>();
        var rules=new BattleRules(issuer,0,0,1,cards.ToDictionary(c=>c.InstanceId,c=>
            CardRule.Read(c.InstanceId=="hit"?"Damage(\"5\");":"ChangeDefence(\"6\");",c.Target,false,1,null)),
            units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side==VisibleSide.LocalPlayer,empty,empty,null)),1,
            new BlueprintBattleFacts(3,true,1,1,new[]{"enemy"},new[]{"hero"},true));
        return Result<SimulationCapture>.Success(new SimulationCapture("hero",true,3,7,3,cards,units,rules));
    }
}
