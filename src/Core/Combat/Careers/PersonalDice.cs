using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Registration;
using HarmonyLib;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal RegistrationRegistry? DiceRegistrations;
    private static readonly System.Reflection.FieldInfo EventDieSource=AccessTools.Field(typeof(EventUI),"dataConfig");

    private static bool OwnedMapScript(RoleTable role,ScriptExecutor source)
    {
        if(source.dataConfig is not DataConfig card||!ReferenceEquals(card.scriptExecutor,source))return false;
        if(ReferenceEquals(role.Career,card)||role.cardList.Contains(card)||role.UnCardList.Contains(card)||
            role.blessingConfigs.Contains(card)||role.relicList.Contains(card))return true;
        var window=UIManager.Instance?.GetUI<EventUI>("EventUI");
        return window!=null&&window.gameObject.activeInHierarchy&&ReferenceEquals(EventDieSource?.GetValue(window),card);
    }

    private void ApplyPersonalDice(RollSource source,Dice.State result)
    {
        var scope=source.OriginalMap!=null?source.Adventure:source.Battle;
        if(DiceRegistrations?.HasHook(scope,PersonalDicePoints.Adjust)!=true)return;
        try
        {
            string id=source.Source.dataConfig?.data?.GetValueOrDefault("Id","")??"";
            var slot=source.Kind==CareerMoment.CheckDiceRolled?PersonalDieKind.Check:PersonalDieKind.Value;
            var snapshot=new PersonalDieRoll(source.Adventure,source.OriginalMap!=null?null:source.Battle,scopes.LocalPlayer,slot,result.Value,result.Bonus,id);
            var operation=new OperationId(Guid.NewGuid().ToString("N"));
            var frame=DiceRegistrations.Capture(scope,operation,new Revision(0),id);
            var changes=frame.Transform(PersonalDicePoints.Adjust,()=>snapshot,
                (provider,error)=>log("event=dice.provider-unavailable provider="+provider.Value+" reason="+error.Message));
            if(!changes.IsSuccess){log("event=dice.rules-unavailable reason="+changes.Error.Message);return;}
            long amount=changes.Value.Sum(x=>(long)x);
            if(amount==0)return;
            int value=checked((int)(snapshot.Value+amount)),bonus=checked((int)(snapshot.Bonus+amount));
            new Dice.State(value,bonus).CopyTo(result);
            log("event=dice.adjusted player="+scopes.LocalPlayer.Id+" operation="+operation.Value+" kind="+slot+" source="+id+
                " before="+snapshot.Value+" after="+value+" bonus="+bonus);
        }
        catch(Exception e){log("event=dice.adjustment-unavailable reason="+e.GetBaseException().Message);}
    }

    // A deferred native card callback may have read the shared wrapper when its listener was installed.
    // Attribute this single invocation to its issuing executor and restore the enclosing script frame.
    internal static Dice.State RollFromSource(ScriptExecutor.DiceWrapper die,int? target,ScriptExecutor executor)
    {
        var previous=scriptSource;var request=diceRequest;
        try {scriptSource=executor;diceRequest=Tuple.Create(executor,die);return die.Roll(target);}
        finally {scriptSource=previous;diceRequest=request;}
    }
}
