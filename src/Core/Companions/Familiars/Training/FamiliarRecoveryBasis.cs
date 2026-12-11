using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Aura.Core.Api.Companions;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class OriginalEffect
    {
        internal StatusManager Body=null!;internal string Id="";internal int Before,Primary,Amount;
        internal bool Entered,Written,Direct;internal int Depth;
        internal IBuffItem? Result;
    }
    private sealed class BlessingApplication
    {
        internal StatusManager Body=null!;internal RoleTable Role=null!;internal FightManager Fight=null!;internal object Epoch=null!;
        internal string Room="",Original="",Signature="";internal long Generation;
        internal ScriptExecutor Script=null!;internal DataConfig Data=null!;internal RecoveryRule Rule=null!;
        internal OriginalEffect? Marker,Basis;
    }
    private readonly List<BlessingApplication> openingBasis=new();
    [ThreadStatic] private static StatusManager? applyingBlessings;
    [ThreadStatic] private static BlessingApplication[]? applyingOriginal;
    [ThreadStatic] private static OriginalEffect? originalEffect;

    private void AttachRecoveryBasis(Harmony h)
    {
        HarmonyMethod Hook(string name)=>new(typeof(FamiliarSelectionService),name);
        h.Patch(AccessTools.Method(typeof(BlessingRelic),"Apply",new[]{typeof(StatusManager)}),prefix:Hook(nameof(BlessingsEntered)),finalizer:Hook(nameof(BlessingsLeft)));
        h.Patch(AccessTools.Method(typeof(ScriptExecutor),"RunScript",new[]{typeof(string)}),prefix:Hook(nameof(BlessingStarted)),finalizer:Hook(nameof(BlessingFinished)));
        h.Patch(AccessTools.Method(typeof(ScriptExecutor),"$Rougamo_AddBuff",new[]{typeof(string),typeof(string)}),transpiler:Hook(nameof(OriginalBlessingCall)));
        h.Patch(AccessTools.Method(typeof(BuffBarUI),"AddBuff",new[]{typeof(string),typeof(int)}),prefix:Hook(nameof(BuffBarStarted)),finalizer:Hook(nameof(BuffBarFinished)));
        h.Patch(AccessTools.Method(typeof(BuffBarUI),"AddBuff",new[]{typeof(IBuffItemConfig)}),prefix:Hook(nameof(BuffBarStarted)),finalizer:Hook(nameof(BuffBarFinished)));
        h.Patch(AccessTools.Method(typeof(BuffBarUI),"$Rougamo_AddBuff",new[]{typeof(string),typeof(int)}),transpiler:Hook(nameof(OriginalBarCall)));
        h.Patch(AccessTools.Method(typeof(BuffItem),"Init",new[]{typeof(BuffItemConfig),typeof(StatusManager),typeof(BuffBarUI)}),prefix:Hook(nameof(ObserveOriginalBirth)));
    }
    private static void BlessingsEntered(BlessingRelic __instance,StatusManager __0,out StatusManager? __state)
    {__state=applyingBlessings;applyingBlessings=ReferenceEquals(__instance,Singleton<BlessingRelic>.Instance)&&ReferenceEquals(__0,FightPlayer.Instance?.Status)?__0:null;}
    private static void BlessingsLeft(StatusManager? __state)=>applyingBlessings=__state;
    private static void BlessingStarted(ScriptExecutor __instance,string __0,out BlessingApplication[]? __state)
    {
        __state=applyingOriginal;applyingOriginal=null;
        if(__0!="FightScript"||applyingBlessings is not StatusManager body||current is not FamiliarSelectionService s||
            !ReferenceEquals(body,__instance.Self)||__instance.dataConfig is not DataConfig data||data.Type!=DataType.Bless||
            !ReferenceEquals(data.scriptExecutor,__instance)||FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset||
            RoleTable.Instance is not RoleTable role||!s.host.HasLocalPlayer||role.Id!=s.host.LocalPlayer.Id||role.Id!=body.InstanceId||
            role.blessingConfigs==null||!role.blessingConfigs.Any(b=>ReferenceEquals(b,data))||!ReferenceEquals(body.fatherObject,FightPlayer.Instance))return;
        try
        {
            string id=data.data["Id"];var applicable=s.recoveryRules.Values.Where(r=>r.Spec.Kind==FamiliarRecoveryKind.UnusedAtOpening&&r.Spec.SourceBlessing==id).ToArray();
            if(applicable.Length==0)return;
            string proof=s.benefits.OriginalBenefitSource(DataType.Bless,id);var room=s.network.CurrentMembership;
            applyingOriginal=applicable.Select(rule=>new BlessingApplication{Body=body,Role=role,Fight=fight,Epoch=fight.TempVarsMap,Room=room.RoomId,
                Generation=room.Generation,Original=Guid.NewGuid().ToString("N"),Signature=proof,Script=__instance,Data=data,Rule=rule}).ToArray();
        }
        catch(Exception e){Diag.For(s.log, "familiar.original-blessing-unavailable")?.Write(("reason", e.GetBaseException()));}
    }
    private static void BlessingFinished(BlessingApplication[]? __state,Exception? __exception)
    {
        var group=applyingOriginal;applyingOriginal=__state;
        if(group==null||current is not FamiliarSelectionService s)return;
        foreach(var app in group)
        {
            try
            {
                if(__exception!=null||app.Marker?.Written!=true||app.Basis?.Written!=true||!s.BlessingVersionMatches(app))
                {Diag.For(s.log, "familiar.original-blessing-incomplete")?.Write(("original", app.Original), ("blessing", app.Rule.Spec.SourceBlessing));continue;}
                s.openingBasis.RemoveAll(b=>!ReferenceEquals(b.Fight,app.Fight)||!ReferenceEquals(b.Epoch,app.Epoch));
                if(!s.openingBasis.Any(b=>ReferenceEquals(b.Body,app.Body)&&b.Rule.Signature==app.Rule.Signature))s.openingBasis.Add(app);
            }
            catch(Exception e){Diag.For(s.log, "familiar.original-blessing-unavailable")?.Write(("original", app.Original), ("reason", e.GetBaseException()));}
        }
    }
    private bool BlessingVersionMatches(BlessingApplication app)
    {
        string id=app.Rule.Spec.SourceBlessing;
        if(!app.Role.blessingConfigs.Any(b=>ReferenceEquals(b,app.Data))||!ReferenceEquals(app.Data.scriptExecutor,app.Script)||
            benefits.OriginalBenefitSource(DataType.Bless,id)!=app.Signature)return false;
        var g=GameConfigManager.Instance;var raw=g.GetTable(DataType.Bless)?.GetOneById(id);
        if(raw==null||!g.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=DataType.Bless||cache.isCompiling)return false;
        if(raw.Count!=app.Data.data.Count||raw.Any(p=>!app.Data.data.TryGetValue(p.Key,out string a)||a!=p.Value)||
            raw.Count!=cache.data.Count||raw.Any(p=>!cache.data.TryGetValue(p.Key,out var v)||v!=p.Value))return false;
        return app.Script.ScriptDict.TryGetValue("FightScript",out var actual)&&cache.scriptExecutor.ScriptDict.TryGetValue("FightScript",out var original)&&Equals(actual,original);
    }
    // Scope only the native call after AddBuffData listeners. A listener's independent grant may use the same ID.
    private static IEnumerable<CodeInstruction> OriginalBlessingCall(IEnumerable<CodeInstruction> original)
    {
        var input=AccessTools.Method(typeof(IStatusManager),"AddBuff",new[]{typeof(string),typeof(int)});
        var wrapper=AccessTools.Method(typeof(FamiliarSelectionService),nameof(ApplyOriginalBuff));int found=0;
        foreach(var i in original)
        {
            if(!i.Calls(input)){yield return i;continue;}
            found++;yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(i).MoveBlocksFrom(i);
            yield return new CodeInstruction(OpCodes.Call,wrapper);
        }
        if(found!=1)throw new InvalidOperationException("宿主 AddBuff 物理调用位置发生变化。");
    }
    private static IStatusManager ApplyOriginalBuff(IStatusManager target,string id,int amount,ScriptExecutor source)
    {
        var apps=applyingOriginal;
        if(apps==null||target is not StatusManager body)return target.AddBuff(id,amount);
        var selected=apps.Where(w=>ReferenceEquals(w.Script,source)&&ReferenceEquals(w.Body,body)&&
            (id==w.Rule.Spec.SourceStatus&&amount>0&&w.Marker==null||id==w.Rule.Spec.OriginalGrant&&amount==w.Rule.Spec.OriginalAmount&&w.Marker?.Written==true&&w.Basis==null)).ToArray();
        if(selected.Length==0)return target.AddBuff(id,amount);
        var real=new OriginalEffect{Body=body,Id=id,Amount=amount};var value=WatchOriginalWrite(real);
        foreach(var app in selected)
        {
            if(id==app.Rule.Spec.SourceStatus){app.Marker=real;continue;}
            if(real.Primary-real.Before==amount)app.Basis=real;
        }
        return value;
    }
    private static IStatusManager WatchOriginalWrite(OriginalEffect evidence)
    {
        var parent=originalEffect;originalEffect=evidence;
        try
        {
            var result=evidence.Body.AddBuff(evidence.Id,evidence.Amount);
            evidence.Result=evidence.Body.GetBuff(evidence.Id);
            evidence.Written=evidence.Written&&evidence.Result!=null&&ReferenceEquals(evidence.Result.buffConfig?.status,evidence.Body)&&evidence.Primary>evidence.Before;
            return result;
        }
        finally{originalEffect=parent;}
    }
    private static void BuffBarStarted(BuffBarUI __instance,out OriginalEffect? __state)
    {
        __state=originalEffect;
        if(__state!=null)__state.Depth++;
    }
    private static void BuffBarFinished(OriginalEffect? __state){if(__state!=null)__state.Depth--;}
    private static IEnumerable<CodeInstruction> OriginalBarCall(IEnumerable<CodeInstruction> original)
    {
        var create=AccessTools.Method(typeof(BuffBarUI),"CreateNewBuff",new[]{typeof(string),typeof(int)});
        var level=AccessTools.PropertySetter(typeof(BuffItemConfig),"Level");int born=0,written=0;
        foreach(var i in original)
        {
            if(i.Calls(create)){born++;i.opcode=OpCodes.Call;i.operand=AccessTools.Method(typeof(FamiliarSelectionService),nameof(CreateWatchedBuff));}
            else if(i.Calls(level)){written++;i.opcode=OpCodes.Call;i.operand=AccessTools.Method(typeof(FamiliarSelectionService),nameof(SetWatchedLevel));}
            yield return i;
        }
        if(born!=1||written!=1)throw new InvalidOperationException("宿主添加状态的创建或写层数位置发生变化。");
    }
    private static void SetWatchedLevel(BuffItemConfig item,int value)
    {
        var e=originalEffect;
        if(e==null||e.Depth!=1||e.Entered||e.Id!=item.BuffId||!ReferenceEquals(e.Body,item.status)){item.Level=value;return;}
        e.Entered=true;e.Before=item.level;e.Direct=true;
        try{item.Level=value;}finally{e.Direct=false;}
    }
    private static void CreateWatchedBuff(BuffBarUI bar,string id,int level)
    {
        var e=originalEffect;
        if(e==null||e.Depth!=1||e.Entered||e.Id!=id||!ReferenceEquals(e.Body,bar.status)){bar.CreateNewBuff(id,level);return;}
        e.Direct=true;try{bar.CreateNewBuff(id,level);}finally{e.Direct=false;}
    }
    private static void ObserveOriginalBirth(BuffItemConfig __0,StatusManager __1)
    {
        var e=originalEffect;if(e==null||!e.Direct||e.Depth!=1||e.Entered||e.Id!=__0.BuffId||!ReferenceEquals(e.Body,__1)||!ReferenceEquals(__0.status,__1))return;
        e.Entered=true;e.Before=0;e.Primary=__0.level;e.Written=true;
    }
    private static void SeeOriginalLevel(string __0,bool __1)
    {
        var e=originalEffect;
        if(e!=null&&!__1&&e.Direct&&e.Depth==1&&e.Entered&&!e.Written&&__0==e.Id+"OnLevelChange"+e.Body.InstanceId&&e.Body.GetBuff(e.Id)?.buffConfig is BuffItemConfig item)
        {e.Primary=item.level;e.Written=true;}
    }
}
