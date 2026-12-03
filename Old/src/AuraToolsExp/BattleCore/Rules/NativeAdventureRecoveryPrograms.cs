using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureRecoveryPrograms
{
    public const string Prefix="native:framework/adventure-recovery/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=new NativeFlowBuilder("native.adventure-recovery.");b.I("restore-begin","backup");b.Read("san","backup","role/san");b.Read("max","backup","role/maxSan");b.Call(NativeVitalPrograms.Prefix+"role-san","","san");b.Call(NativeVitalPrograms.Prefix+"role-max","","max");b.I("restore-lists","","backup");foreach(var property in new[]{"relicList","WithoutArmedRelicList","cardList","UnCardList","San","Money"}){b.C("property",StateValue.Text(property));b.Call(NativeRoleWatchers.NotifyProgram,"","property");}b.Wait("owner",.3f);b.Call(Prefix+"escape","","owner");b.Return();result.Add(b.Build(Prefix+"fake-loss","owner"));
        b=new NativeFlowBuilder("native.adventure-recovery.");b.I("escape-begin","alive");b.Branch("alive","escape");b.Return();b.Label("escape");b.C("nil",StateValue.Reference(0));b.C("event",StateValue.Text("Escape"));b.Emit("event","nil","nil");b.Primitive("native.terminal.win-none");b.Label("wait");b.Primitive("native.terminal.animations-finished","finished");b.Branch("finished","finish");b.Yield("owner");b.Jump("wait");b.Label("finish");b.Primitive("native.terminal.clear-cooldowns");b.I("escape-player-event","event");b.Emit("event","nil","nil");b.C("clear",StateValue.Boolean(false));b.Call(NativeTerminalPrograms.Prefix+"reset-cards","","clear");b.Primitive("native.terminal.reward-multiplier");b.C("event",StateValue.Text("Win"));b.Emit("event","nil","nil");b.I("escape-score");foreach(var disposal in new[]{2,1}){b.C("disposal",StateValue.Int32(disposal));b.Event("clear-disposal","","disposal");}b.C("clear",StateValue.Boolean(true));b.Call(NativeTerminalPrograms.Prefix+"reset-cards","","clear");b.I("escape-level-event","event");b.I("has-event","emit","event");b.Branch("emit","event");b.Jump("close");b.Label("event");b.Emit("event","nil","nil");b.Label("close");b.Call(NativeTerminalPrograms.Prefix+"close-ui","","owner");b.Call(NativeTerminalPrograms.Prefix+"clear-blessings");b.I("escape-finish");b.Return();result.Add(b.Build(Prefix+"escape","owner"));return result.ToArray();
    }
}
