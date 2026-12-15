using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Effects;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private ScopeRef? lowScope;private object? lowBody;private float lowVocalUntil;
    private readonly HashSet<ScopeRef> dyingSceneBattles=new();
    private sealed class Victory
    {
        internal Fight_Win Action=null!;internal FightManager Fight=null!;internal RoleTable Role=null!;
        internal FightUI Page=null!;internal IStatusManager Body=null!;internal ScopeRef Scope;internal string Career="",Player="";
    }
    private Victory? victory;
    private static string? LocalCareer()=>RoleTable.Instance?.Career?.data?.TryGetValue("Id",out var value)==true?value:null;
    private void InstallOriginalMedia()
    {
        Hook(typeof(GameEntryUI),"ShowDetail",nameof(BeforeSelection),nameof(SelectionConfirmed),new[]{typeof(ShowCareer),typeof(string),typeof(bool)});
        Hook(typeof(Fight_Win),"$Rougamo_Init",nameof(EnterVictory),null,Type.EmptyTypes);
        Hook(typeof(Fight_Win),"$Rougamo_WinLogic",nameof(OriginalVictory),null,Type.EmptyTypes);
        var playVocal=AccessTools.Method(typeof(StatusManager),nameof(StatusManager.PlayVocal),new[]{typeof(IStatusManager.VocalState)});
        if(playVocal!=null)
            patches.Patch(playVocal,postfix:new HarmonyMethod(typeof(NativeMediaSignals),nameof(DyingVocal)){priority=Priority.Last});
        else
            Diag.For(log,"presentation.signal-unavailable")?.Write(("point","StatusManager.PlayVocal"),("reason","Method not found"));
    }
    private static void DyingVocal(StatusManager __instance,IStatusManager.VocalState __0)=>Guard(h=>{
        if(__0!=IStatusManager.VocalState.Dying||__instance==null||
            h.battle is not ScopeRef scope||!h.scopes.IsLive(scope)||
            FightManager.Instance==null||FightManager.Instance.IsFake||FightUI.IsReset||
            !ReferenceEquals(__instance,FightPlayer.Instance?.Status)||
            RoleTable.Instance==null||RoleTable.Instance.Id!=h.owner.LocalPlayer.Id||
            __instance.InstanceId!=RoleTable.Instance.Id)return;
        h.TriggerDyingScene(scope);
    });
    internal void TriggerDyingScene(ScopeRef scope)
    {
        if(!scopes.IsLive(scope)||!owner.HasLocalPlayer||LocalCareer() is not string career)return;
        if(!media.PersonalSlotEnabled(scope,PresentationSlot.LowHealthScene))return;
        string subject=PresentationSubjects.LowHealthScene(career);
        if(!media.HasPresentation(PresentationSlot.LowHealthScene,subject,scope,exact:true)&&
            media.HasPresentation(PresentationSlot.LowHealthScene,career,scope,exact:true))
            subject=career;
        if(media.Preferred(scope,PresentationSlot.LowHealthScene,subject)==null)return;
        if(!dyingSceneBattles.Add(scope))return;
        media.NativeSignal(scope,PresentationSlot.LowHealthScene,subject,"dying-scene/"+scope.InstanceId,"dying",career);
    }
    private static void BeforeSelection(out string? __state)=>__state=LocalCareer();
    private static void SelectionConfirmed(ShowCareer __0,string __1,bool __2,string? __state)=>Guard(h=>{
        if(!__2||__1!="职业选择"||__0?.dataConfig==null||!ReferenceEquals(RoleTable.Instance?.Career,__0.dataConfig)||
            LocalCareer() is not string career||career==__state)return;
        h.RoleVoice(h.media.NativeScope(),PresentationSubjects.Selection(career),"career-selected/"+(++h.serial));
    });
    private void RoleVoice(ScopeRef scope,string subject,string op)
    {
        if(media.HasPresentation(PresentationSlot.Voice,subject,scope))media.NativeSignal(scope,PresentationSlot.Voice,subject,op,"original-role-vocal",LocalCareer());
    }
    private void ObserveLowHealth(CombatSettlement fact,CombatHostUnit target)
    {
        if(!battle.Equals(fact.Target.Battle)||!owner.HasLocalPlayer||!ReferenceEquals(target.Identity,FightPlayer.Instance?.Status)||
            FightManager.Instance==null||FightManager.Instance.IsFake||fact.HealthLost<=0||fact.HealthAfter<=0||target.Max<=0||
            fact.MaxHealthBefore<=0||(long)fact.HealthBefore*100<=35L*fact.MaxHealthBefore||(long)fact.HealthAfter*100>35L*target.Max||LocalCareer() is not string career)return;
        float now=UnityEngine.Time.realtimeSinceStartup;
        if(lowScope.Equals(battle)&&ReferenceEquals(lowBody,target.Identity)&&now<lowVocalUntil)return;
        lowScope=battle;lowBody=target.Identity;lowVocalUntil=now+1;
        RoleVoice(fact.Target.Battle,PresentationSubjects.LowHealth(career),fact.Operation.Value+"/"+fact.Step.Value);
    }
    private static void EnterVictory(Fight_Win __instance)=>Guard(h=>{
        var fight=FightManager.Instance;var role=RoleTable.Instance;var body=FightPlayer.Instance?.Status;
        var page=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(h.battle is not ScopeRef scope||!h.scopes.IsLive(scope)||!h.owner.HasLocalPlayer||fight==null||fight.IsFake||
            role==null||role.Id!=h.owner.LocalPlayer.Id||body==null||body.InstanceId!=role.Id||page==null||LocalCareer() is not string career)return;
        h.victory=new Victory{Action=__instance,Fight=fight,Role=role,Body=body,Page=page,Scope=scope,Player=role.Id,Career=career};
    });
    private static void OriginalVictory(Fight_Win __instance)=>Guard(h=>{
        var v=h.victory;if(v==null||!ReferenceEquals(v.Action,__instance))return;
        h.victory=null;
        if(!h.battle.Equals(v.Scope)||!h.scopes.IsLive(v.Scope)||!h.owner.HasLocalPlayer||h.owner.LocalPlayer.Id!=v.Player||
            !ReferenceEquals(FightManager.Instance,v.Fight)||!ReferenceEquals(v.Role,RoleTable.Instance)||!ReferenceEquals(v.Body,FightPlayer.Instance?.Status)||
            !ReferenceEquals(v.Page,Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI"))||LocalCareer()!=v.Career)return;
        h.RoleVoice(v.Scope,PresentationSubjects.Victory(v.Career),"battle-victory/"+v.Scope.InstanceId);
    });
}
