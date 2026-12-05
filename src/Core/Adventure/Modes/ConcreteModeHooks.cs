#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Aura.Core.Api.Adventure.Modes;
using HarmonyLib;
using Witch;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        // Native UI, escape, reward and achievement handlers test the concrete Teach/Slot type.
        // Leave that component in the map and interpose on its actual IModeManager call targets.
        private readonly HashSet<Type> concreteTypes=new HashSet<Type>();
        private readonly HashSet<MethodInfo> concreteMethods=new HashSet<MethodInfo>();
        private void AttachConcrete(Type type)
        {
            if(concreteTypes.Contains(type))return;
            var targets=type.GetInterfaceMap(typeof(IModeManager));
            for(int index=0;index<targets.InterfaceMethods.Length;index++)
            {
                var contract=targets.InterfaceMethods[index];var target=targets.TargetMethods[index];
                if(target==null||concreteMethods.Contains(target))continue;
                string? entry=null,after=null;
                switch(contract.Name)
                {
                    case "ReadyToChangeMap":case "GeneratrMap":case "ShowMapSelect":case "MapItemInit":case "MapUIStart":case "CloseMapUI":case "SetReward":entry=nameof(ConcreteMethod);break;
                    case "RpcLoadMap":entry=nameof(ConcreteLoad);break;
                    case "SetRewardType":entry=nameof(ConcreteReward);break;
                    case "WinTheGame":entry=nameof(ConcreteEnd);break;
                    case "InitRoleTable":after=nameof(ConcreteRole);break;
                }
                if(entry==null&&after==null)continue;
                patches.Patch(target,entry==null?null:new HarmonyMethod(typeof(NativeModes),entry),after==null?null:new HarmonyMethod(typeof(NativeModes),after));
                concreteMethods.Add(target);
            }
            concreteTypes.Add(type);
        }
        private static ModePlan? ConcretePlan(object instance)
        {
            var live=current;if(live==null||!ReferenceEquals(MapManager.Instance?.ModeMapManager,instance))return null;
            var plan=live.World.Plan(live.World.HostAccess,live.World.ActiveScope);
            return plan.IsSuccess&&plan.Value.Provider!="Game"&&plan.Value.Spec.BaseMode!="Normal"?plan.Value:null;
        }
        private static bool ConcreteMethod(object __instance,MethodBase __originalMethod)
        {
            var plan=ConcretePlan(__instance);if(plan==null)return true;
            string method=__originalMethod.Name;var section=method=="SetReward"?ModeSection.BattleReward:method=="MapItemInit"?ModeSection.Node:ModeSection.Map;
            return current!.World.Decide(plan,section,method=="GeneratrMap"?"GenerateMap":method).CallBase;
        }
        private static bool ConcreteLoad(object __instance,ref string __0,ref string __1)
        {
            var plan=ConcretePlan(__instance);if(plan==null)return true;
            var section=__0=="event"?ModeSection.Event:__0=="build"&&__1=="shop"?ModeSection.Shop:ModeSection.Node;
            var route=current!.World.Decide(plan,section,"RpcLoadMap",__0,__1);
            if(!route.CallBase&&string.IsNullOrEmpty(route.NodeType))return false;
            __0=route.NodeType??__0;__1=route.NodeId??__1;return true;
        }
        private static bool ConcreteReward(object __instance,ref string __0)
        {
            var plan=ConcretePlan(__instance);if(plan==null)return true;
            var decision=current!.World.Decide(plan,ModeSection.BattleReward,"SetRewardType",id:__0);__0=decision.NodeId??__0;return decision.CallBase;
        }
        private static bool ConcreteEnd(object __instance,ref bool __result)
        {
            var plan=ConcretePlan(__instance);if(plan==null)return true;
            var rule=current!.World.Decide(plan,ModeSection.Ending,"WinTheGame");
            if(rule.CallBase&&!rule.Terminal.HasValue)return true;
            __result=rule.Terminal??false;return false;
        }
        private static void ConcreteRole(object __instance,ref RoleTable __result)
        {if(ConcretePlan(__instance)!=null)__result=current!.Initialized(__result);}
    }
}
