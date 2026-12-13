using System;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class CombatCardService
{
    internal Func<ScopeRef,bool>? NeedsPlayerInput;
    internal Func<bool>? SettlementPending;
    internal event Action<ScopeRef, OwnerRef>? PlayerRequestedEnd;
    internal void ReportPersonalEnd(ScopeRef battle) => PlayerRequestedEnd?.Invoke(battle,Player);
}

internal sealed partial class NativeCombatCards
{
    // Prefixing TurnBtn would be too late. onChangeTurnBtn has already burned the
    // Nihility cards by then. Defer only the original request, never the answers.
    private sealed class ClosingTurn
    {
        internal readonly FightUI Screen;
        internal readonly ScopeRef Scope;
        internal readonly FightPlayer Player=FightPlayer.Instance;
        internal readonly FightManager Fight=FightManager.Instance;
        internal readonly object Turn=FightUnitField.GetValue(FightManager.Instance)!;
        internal readonly object Epoch=FightManager.Instance.TempVarsMap;
        internal ClosingTurn(FightUI screen,ScopeRef scope){Screen=screen;Scope=scope;}
        internal bool Live(NativeCombatCards host)=>Screen!=null&&ReferenceEquals(Screen,UI)&&!FightUI.IsReset&&
            host.world.Current is ScopeRef scope&&scope.Equals(Scope)&&ReferenceEquals(Player,FightPlayer.Instance)&&
            Player!=null&&Player.Status is {CurHp:>0}&&Player.Status.state!=IStatusManager.State.Dead&&
            Fight!=null&&ReferenceEquals(Fight,FightManager.Instance)&&ReferenceEquals(Epoch,Fight.TempVarsMap)&&
            ReferenceEquals(Turn,FightUnitField.GetValue(Fight))&&Fight.fightType==FightType.Player&&!Fight.IsFake;
    }

    private ClosingTurn? closingTurn;
    private bool continuingEnd;
    [ThreadStatic] private static int manualEndDepth;
    private static void MarkButton(Michsky.MUIP.ButtonManager __instance,out bool __state)
    {
        __state=__instance!=null&&__instance==UI?.turnButton;
        if(__state)manualEndDepth++;
    }
    private static void MarkShortcut(out bool __state){__state=true;manualEndDepth++;}
    private static void UnmarkInput(bool __state){if(__state)manualEndDepth--;}

    private static bool BeforePersonalEnd(FightUI __instance)
    {
        if(current is not {} host||host.continuingEnd||host.world.Current is not ScopeRef scope)return true;
        if(host.closingTurn is {} pending)
        {
            if(pending.Live(host))return false;
            host.closingTurn=null;
        }
        var request=new ClosingTurn(__instance,scope);
        if(!request.Live(host))return true;
        if(manualEndDepth>0)host.world.ReportPersonalEnd(scope);
        if(!host.WaitForInput(scope))return true;
        host.closingTurn=request;
        return false;
    }
    private bool WaitForInput(ScopeRef scope)=>heldPlay!=null||world.NeedsPlayerInput?.Invoke(scope)==true;
    private void ContinuePersonalEnd()
    {
        if(closingTurn is not {} pending)return;
        if(!pending.Live(this)){closingTurn=null;return;}
        if(WaitForInput(pending.Scope))return;
        closingTurn=null;
        continuingEnd=true;
        try{pending.Screen.onChangeTurnBtn();}
        finally{continuingEnd=false;}
    }
}
