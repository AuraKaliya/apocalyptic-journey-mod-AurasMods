using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class ActorValueTests
{
    internal static int Run()
    {
        var count=0;void Check(bool yes,string message){if(!yes)throw new InvalidOperationException(message);count++;}
        var state=VitalRuleTests.CreateState();
        state.Entities[40]=new StateEntity(40,EntityKind.StateBlock,"fixture:config",0,StateLifetime.Instance,new Dictionary<string,StateValue>{{"executor",StateValue.Reference(41)}});
        state.Entities[41]=new StateEntity(41,EntityKind.StateBlock,"native:ScriptExecutor",40,StateLifetime.Instance,new Dictionary<string,StateValue>{{"Self",StateValue.Reference(6)}});
        string Value(string name)=>NativeScalarPrimitives.All["native.scalar.actor-"+name](state,new[]{StateValue.Reference(40)})!.AsText();
        foreach(var number in new[]{-2,0,83,int.MaxValue})
        {
            state.Entities[6]=state.Entities[6].WithField("intent/Attack",StateValue.Int32(number)).WithField("intent/Defend",StateValue.Int32(number));
            Check(Value("attack")==number.ToString(System.Globalization.CultureInfo.GetCultureInfo("en-US"))&&Value("defend")==number.ToString(System.Globalization.CultureInfo.GetCultureInfo("en-US")),"Actor values retain exact signed integers.");
        }
        state.Entities[6]=state.Entities[6].WithField("unit/isEnemy",StateValue.Boolean(false)).WithField("unit/isPartner",StateValue.Boolean(true));
        Check(Value("attack")==int.MaxValue.ToString(),"Partner values use the same OtherObj backing attributes.");
        state.Entities[6]=state.Entities[6].WithField("unit/destroyed",StateValue.Boolean(true));Check(Value("defend")=="0","Destroyed native actor references return zero.");
        state.Entities[41]=state.Entities[41].WithField("Self",StateValue.Reference(5));Check(Value("attack")=="0"&&Value("defend")=="0","A player does not expose enemy/partner intent attributes.");
        state.Entities[41]=state.Entities[41].WithField("Self",StateValue.Reference(0));Check(Value("attack")=="0","atk accepts a null Self.");
        var failed=false;try{Value("defend");}catch(NativeRuleFaultException){failed=true;}Check(failed,"def preserves its distinct null-Self fault.");return count;
    }
}
