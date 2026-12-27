using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class OpeningHold
    {
        internal FightManager Fight=null!;
        internal object Epoch=null!,Connection=null!;
        internal RoleTable Player=null!;
        internal string Member="";
        internal FightUI Ui=null!;
        internal StatusManager Body=null!;
        internal MediaService.DirectorRule Rule=null!;
        internal OpeningDirectorCanvas? View;
        internal bool Released;
    }
    private OpeningHold? director;

    private void InstallOpeningDirector()
    {
        try
        {
            var signature=new[]{typeof(string),typeof(byte[]),typeof(byte[]),typeof(float),typeof(float)};
            var original=AccessTools.GetDeclaredMethods(typeof(FightManager)).Single(m=>m.Name.StartsWith("$Rougamo_UserCode_Init__",StringComparison.Ordinal)&&
                m.ReturnType==typeof(void)&&m.GetParameters().Select(p=>p.ParameterType).SequenceEqual(signature));
            patches.Patch(original,transpiler:new HarmonyMethod(typeof(NativeMediaSignals),nameof(AtOriginalReady)));
        }
        catch(Exception e){Diag.For(log, "presentation.battle-opening-unavailable")?.Write(("reason", e.GetBaseException()));}
    }
    private static IEnumerable<CodeInstruction> AtOriginalReady(IEnumerable<CodeInstruction> original)
    {
        var code=original.ToArray();var ready=AccessTools.Method(typeof(FightManager),nameof(FightManager.ReadyToStart),Type.EmptyTypes);
        var sites=code.Where(i=>i.Calls(ready)).ToArray();if(sites.Length!=1)throw new MissingMethodException("原生 Init 内唯一的 ReadyToStart 调用不可确认。");
        sites[0].opcode=OpCodes.Call;sites[0].operand=AccessTools.Method(typeof(NativeMediaSignals),nameof(OriginalOpeningReady));
        return code;
    }
    private static void OriginalOpeningReady(FightManager fight)
    {
        var service=current;
        if(service!=null)
        {
            // Start the other tracks whether the optional director is enabled or not. Readiness
            // must never depend on a decoder or on the success of this visual refresh.
            if(ReferenceEquals(fight,FightManager.Instance))Guard(h=>h.RefreshBattleSkins(true));
            try {if(service.TryHoldOpening(fight))return;}
            catch(Exception ex){Diag.For(service.log, "presentation.battle-opening-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        fight.ReadyToStart();
    }
    private bool TryHoldOpening(FightManager fight)
    {
        if(director is OpeningHold prior)
        {
            if(ReferenceEquals(prior.Fight,fight)&&ReferenceEquals(prior.Epoch,fight.TempVarsMap))return true;
            FinishOpening(prior,"OriginalPreparationReplaced");
        }
        if(fight==null||fight.IsFake||fight.fightType!=FightType.Init||FightUI.IsReset||!owner.HasLocalPlayer||fight.TempVarsMap==null||
            !ReferenceEquals(FightManager.Instance,fight)||RoleTable.Instance is not RoleTable role||role.Id!=owner.LocalPlayer.Id||PlayerManager.Instance?.PlayerId!=role.Id||
            FightPlayer.Instance?.Status is not StatusManager body||!fight.statuses.TryGetValue(role.Id,out var actual)||!ReferenceEquals(actual,body)||
            UIManager.Instance?.GetUI<FightUI>("FightUI") is not FightUI ui||!ui.gameObject.activeInHierarchy||Mirror.NetworkClient.connection==null)return false;
        var rule=media.ChooseDirector();if(rule==null)return false;
        var roster=OpeningCast(fight,body,rule.Spec.IncludeCompanions);
        int friendly=roster.Count(a=>a.Friendly);
        if(friendly==0||friendly==roster.Count||roster.Count>32)
        {Diag.For(log, "presentation.battle-opening-unavailable")?.Write(("source", rule.Id), ("friends", friendly), ("enemies", (roster.Count-friendly)));return false;}
        var hold=new OpeningHold{Fight=fight,Epoch=fight.TempVarsMap,Connection=Mirror.NetworkClient.connection,Player=role,Member=role.Id,Ui=ui,Body=body,Rule=rule};
        var go=new GameObject("Aura.BattleOpening",typeof(RectTransform));go.SetActive(false);
        try
        {
            var view=go.AddComponent<OpeningDirectorCanvas>();hold.View=view;
            view.Configure(roster,rule.Spec,()=>ShowCurrentOpening(hold),reason=>FinishOpening(hold,reason));
            director=hold;go.SetActive(true);
            Diag.For(log, "presentation.battle-opening-started")?.Write(
                ("level", fight.level), ("member", role.Id), ("source", rule.Id),
                ("friends", friendly), ("enemies", (roster.Count-friendly)));
            return true;
        }
        catch
        {
            if(ReferenceEquals(director,hold))director=null;hold.Released=true;Object.Destroy(go);throw;
        }
    }
    private static List<OpeningDirectorCanvas.Actor> OpeningCast(FightManager fight,StatusManager local,bool companions)
    {
        var all=new List<OpeningDirectorCanvas.Actor>();var seen=new HashSet<string>(StringComparer.Ordinal);
        void Add(StatusManager? s,bool friendly)
        {
            if(s==null||s.CurHp<=0||string.IsNullOrWhiteSpace(s.InstanceId)||!fight.statuses.TryGetValue(s.InstanceId,out var registered)||
                !ReferenceEquals(s,registered)||!seen.Add(s.InstanceId))return;
            all.Add(new OpeningDirectorCanvas.Actor(fight,s,friendly));
        }
        if(fight.roleQueue!=null)foreach(var role in fight.roleQueue)if(role!=null&&fight.statuses.TryGetValue(role.InstanceId,out var s))Add(s,true);
        Add(local,true);
        if(companions)foreach(var s in fight.statuses.Values.Where(s=>s!=null&&s.fatherObject is Partner).OrderBy(s=>s.InstanceId,StringComparer.Ordinal))Add(s,true);
        var enemies=EnemyManager.Instance?.enemyList;if(enemies!=null)foreach(var e in enemies)if(e?.Status is StatusManager s)Add(s,false);
        return all;
    }
    private static bool OriginalDirectorRoom(OpeningHold h)=>h.Fight!=null&&ReferenceEquals(FightManager.Instance,h.Fight)&&
        ReferenceEquals(h.Epoch,h.Fight.TempVarsMap)&&h.Fight.fightType==FightType.Init&&!h.Fight.IsFake&&!FightUI.IsReset&&
        ReferenceEquals(Mirror.NetworkClient.connection,h.Connection)&&PlayerManager.Instance?.PlayerId==h.Member;
    private bool ShowCurrentOpening(OpeningHold h)=>!h.Released&&ReferenceEquals(director,h)&&OriginalDirectorRoom(h)&&h.Ui!=null&&
        h.Ui.gameObject.activeInHierarchy&&ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),h.Ui)&&ReferenceEquals(RoleTable.Instance,h.Player)&&h.Body!=null&&
        ReferenceEquals(FightPlayer.Instance?.Status,h.Body)&&h.Fight.statuses.TryGetValue(h.Member,out var actual)&&ReferenceEquals(actual,h.Body);
    internal void DirectorSourceClosed(MediaService.DirectorRule rule)
    {if(director is OpeningHold h&&ReferenceEquals(h.Rule,rule))FinishOpening(h,"SourceWithdrawn");}
    private void CloseDirector(){if(director is OpeningHold hold)FinishOpening(hold,"RuntimeReleased");}
    private void FinishOpening(OpeningHold hold,string reason)
    {
        if(hold.Released)return;hold.Released=true;if(ReferenceEquals(director,hold))director=null;
        try
        {
            if(hold.View!=null)
            {
                var view=hold.View.gameObject;
                try{view.SetActive(false);}finally{Object.Destroy(view);}
            }
        }
        finally
        {
            // Closing the view can synchronously replace the room. Verify the original preparation at the actual send.
            bool ready=OriginalDirectorRoom(hold);
            try{if(ready)hold.Fight.ReadyToStart();}
            finally{Diag.For(log, "presentation.battle-opening-finished")?.Write(
                ("member", hold.Member), ("source", hold.Rule.Id), ("result", reason),
                ("originalReady", ready));}
        }
    }
}
