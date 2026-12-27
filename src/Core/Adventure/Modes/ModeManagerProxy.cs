#nullable enable
using System;
using Aura.Core.Api.Adventure.Modes;
using Data.Save;
using Witch;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    // Native callers keep the normal Mirror-backed map manager as the transport owner. Only mode dispatch is decorated.
    internal sealed class ModeManagerProxy:IModeManager
    {
        internal readonly IModeManager Base;
        internal readonly ModePlan Plan;
        private readonly NativeModes host;
        internal ModeManagerProxy(NativeModes host,ModePlan plan,IModeManager parent){this.host=host;Plan=plan;Base=parent;}
        public bool lazyLoad {get=>Base.lazyLoad;set=>Base.lazyLoad=value;}
        public Dice NowDice {get=>Base.NowDice;set=>Base.NowDice=value;}
        public int Level {get=>Base.Level;set=>Base.Level=value;}
        public MapTree MapTree=>Base.MapTree;
        public bool CanMultiplayer()=>Base.CanMultiplayer();
        public float GetCurrentEnemyPositiveMultiplier()=>Base.GetCurrentEnemyPositiveMultiplier();
        public int GetCurrentSettlementScoreBonus()=>Base.GetCurrentSettlementScoreBonus();
        public bool EnableWheelBattleForMultiEnemy()=>Base.EnableWheelBattleForMultiEnemy();
        private ModeDecision Dispatch(ModeSection section,string method,string? type=null,string? id=null)
        {
            if(!host.Owns(this))return new ModeDecision(true,type,id);
            var answer=host.World.Decide(Plan,section,method,type,id);
            Diag.For(host.World.Log, "mode.node")?.Write(
                ("mode", Plan.ModeId), ("section", section), ("method", method),
                ("behavior", Plan.Section(section).Behavior), ("native", answer.CallBase));
            return answer;
        }
        public void ReadyToChangeMap(){if(Dispatch(ModeSection.Map,"ReadyToChangeMap").CallBase)Base.ReadyToChangeMap();}
        public void GeneratrMap(){if(Dispatch(ModeSection.Map,"GenerateMap").CallBase)Base.GeneratrMap();}
        public void ShowMapSelect(){if(Dispatch(ModeSection.Map,"ShowMapSelect").CallBase)Base.ShowMapSelect();}
        public void MapItemInit(MapSelectUI ui)
        {
            if(Dispatch(ModeSection.Node,"MapItemInit").CallBase&&!host.InitializeChapter(this,ui))Base.MapItemInit(ui);
        }
        public void MapUIStart(MapSelectUI ui){if(Dispatch(ModeSection.Map,"MapUIStart").CallBase)Base.MapUIStart(ui);}
        public void CloseMapUI(){if(Dispatch(ModeSection.Map,"CloseMapUI").CallBase)Base.CloseMapUI();}
        public void RpcLoadMap(string type,string id)
        {
            var section=type=="event"?ModeSection.Event:type=="build"&&id=="shop"?ModeSection.Shop:ModeSection.Node;
            var route=Dispatch(section,"RpcLoadMap",type,id);
            if(!route.CallBase && string.IsNullOrWhiteSpace(route.NodeType))return;
            Base.RpcLoadMap(route.NodeType??type,route.NodeId??id);
        }
        public void SetReward(BattleRewardsUI ui)
        {
            if(!Dispatch(ModeSection.BattleReward,"SetReward").CallBase)return;
            if(!host.Owns(this)||!Aura.Core.Rewards.NativeRewardHooks.RenderExpeditionReward(ui))Base.SetReward(ui);
        }
        public void SetRewardType(string value){var d=Dispatch(ModeSection.BattleReward,"SetRewardType",id:value);if(d.CallBase)Base.SetRewardType(d.NodeId??value);}
        public bool WinTheGame(){var d=Dispatch(ModeSection.Ending,"WinTheGame");return d.Terminal??(d.CallBase&&Base.WinTheGame());}
        public RoleTable InitRoleTable(RoleTable row){var normal=Base.InitRoleTable(row);return host.Owns(this)?host.Initialized(normal):normal;}
        public void CardCountSet(RoleTable row)=>Base.CardCountSet(row);
    }
}
