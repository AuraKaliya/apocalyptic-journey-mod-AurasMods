using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Rewards;
using UnityEngine;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Rewards
{
    internal sealed partial class NativeRewardHooks
    {
        private sealed class Victory
        {
            internal readonly ScopeRef Adventure,Battle;
            internal readonly RoleTable Role;
            internal readonly FightUI Screen;
            internal readonly FightManager Fight;
            internal readonly string Level;
            internal readonly NativeModes.BattlePolicy? Mode;
            internal Victory(ScopeRef adventure,ScopeRef battle,RoleTable role,FightUI screen,FightManager fight)
            {
                Adventure=adventure;Battle=battle;Role=role;Screen=screen;Fight=fight;Level=fight.level;
                Mode=NativeModes.CurrentBattlePolicy();
            }
        }

        private Victory? winning;
        private ScopeRef? lastVictoryBattle;
        private readonly Dictionary<BattleRewardsUI,Victory> chestOrigins=new Dictionary<BattleRewardsUI,Victory>();

        private void VictoryScope(ScopeChange change)
        {
            if(change.Scope.Kind==ScopeKind.Battle&&change.Kind==ScopeChangeKind.Opened)
            {lastVictoryBattle=change.Scope;winning=null;chestOrigins.Clear();chestCalls.Clear();}
            if(change.Scope.Kind==ScopeKind.Adventure&&change.Kind==ScopeChangeKind.Closed)
            {
                if(winning?.Adventure.Equals(change.Scope)==true)winning=null;
                foreach(var row in chestOrigins.Where(x=>x.Value.Adventure.Equals(change.Scope)).ToArray())chestOrigins.Remove(row.Key);
                chestCalls.Clear();
            }
        }
        private static void Win(ModHookContext c)=>Run(h=>
        {
            if(c.Target is not Fight_Win||FightManager.Instance is not FightManager fight||fight.IsFake||fight.fightType!=FightType.Win||
                UIManager.Instance?.GetUI<FightUI>("FightUI") is not FightUI screen||RoleTable.Instance==null){h.winning=null;return;}
            var battles=h.scopes.OfKind(ScopeKind.Battle);var adventures=h.scopes.OfKind(ScopeKind.Adventure);
            if(battles.Count!=1||adventures.Count!=1||!h.scopes.Contains(adventures[0],battles[0])){h.winning=null;return;}
            h.lastVictoryBattle=battles[0];
            h.winning=new Victory(adventures[0],battles[0],RoleTable.Instance,screen,fight);
        });
        private bool StillOriginal(Victory item)=>lastVictoryBattle.Equals(item.Battle)&&scopes.IsLive(item.Adventure)&&
            ReferenceEquals(item.Role,RoleTable.Instance)&&ReferenceEquals(item.Fight,FightManager.Instance)&&!item.Fight.IsFake&&item.Fight.level==item.Level;

        private sealed class ChestProbe
        {
            internal readonly Victory Origin;
            internal readonly BattleRewardsUI? Before;
            internal ChestProbe(Victory origin,BattleRewardsUI? before){Origin=origin;Before=before;}
        }
        private readonly Dictionary<FightUI,Stack<ChestProbe?>> chestCalls=new Dictionary<FightUI,Stack<ChestProbe?>>();

        private static void BeforeChest(ModHookContext c)=>Run(h=>
        {
            if(c.Target is not FightUI screen)return;
            if(!h.chestCalls.TryGetValue(screen,out var calls))h.chestCalls[screen]=calls=new Stack<ChestProbe?>();
            var source=h.winning;
            bool current=source!=null&&ReferenceEquals(source.Screen,screen)&&h.StillOriginal(source)&&
                ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),screen)&&screen.chest!=null&&screen.chest.activeSelf&&
                (bool)ShowReward.GetValue(screen)&&source.Fight.fightType!=FightType.Loss;
            calls.Push(current?new ChestProbe(source!,UIManager.Instance?.GetUI<BattleRewardsUI>("BattleRewardsUI")):null);
        });
        private static void AfterChest(ModHookContext c)=>Run(h=>
        {
            if(c.Target is not FightUI screen||!h.chestCalls.TryGetValue(screen,out var calls)||calls.Count==0)return;
            var probe=calls.Pop();if(calls.Count==0)h.chestCalls.Remove(screen);
            if(probe==null||!ReferenceEquals(h.winning,probe.Origin)||!h.StillOriginal(probe.Origin)||(bool)ShowReward.GetValue(screen))return;
            var actual=UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
            if(actual==null||ReferenceEquals(actual,probe.Before))return;
            h.chestOrigins[actual]=probe.Origin;h.origins[actual]=RewardOrigin.Victory;h.winning=null;
        });
    }
}
