using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Careers;
using Fight.ActionCommand;
using HarmonyLib;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private sealed class CreatingDraw
    {
        internal DataConfig Card=null!;
        internal ScopeRef Scope;
        internal int Sequence;
        internal string[] Enemies=Array.Empty<string>();
    }
    private sealed class OriginalDraw
    {
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal string Source="",Room="";
        internal StatusManager Owner=null!;
        internal Dictionary<string,Enemy> Enemies=new(StringComparer.Ordinal);
    }
    [ThreadStatic] private static CreatingDraw? materializing;
    private readonly Dictionary<(ScopeRef Scope,string Player,string Id),int> createCounts=new();
    private readonly Dictionary<(ScopeRef Scope,string Player,string Id,int Sequence),OriginalDraw> drawWitnesses=new();
    private void AttachDrawWitnesses()
    {
        patches.Patch(AccessTools.Method(typeof(FightUI),"CreateCardItemInternal",new[]{typeof(DataConfig)}),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginCreateCard)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndCreateCard)));
        var trigger=typeof(EventCenter).GetMethods().Single(m=>m.Name=="EventTrigger"&&m.IsGenericMethodDefinition&&
            m.GetParameters().Length==3&&m.GetParameters()[0].ParameterType==typeof(string)).MakeGenericMethod(typeof(CreateData));
        patches.Patch(trigger,prefix:new HarmonyMethod(typeof(NativeModes),nameof(LocalCreateSignal)));
    }
    private static void BeginCreateCard(FightUI __instance,DataConfig __0,out CreatingDraw? __state)
    {
        __state=materializing;materializing=null;
        if(current?.World.EncounterBattle is ScopeRef scope&&ReferenceEquals(__instance,UIManager.Instance?.GetUI<FightUI>("FightUI"))&&
            __0?.Type==DataType.Card&&FightManager.Instance?.IsFake==false)
            materializing=new CreatingDraw{Card=__0,Scope=scope};
    }
    private static Exception? EndCreateCard(CreatingDraw? __state,Exception? __exception)
    {materializing=__state;return __exception;}
    private static void LocalCreateSignal(string __0,CreateData __1,bool __2)
    {
        var slot=materializing;var h=current;
        if(__2||slot==null||slot.Sequence>0||h==null||__1.Id!=h.World.LocalMember||__0!="CreateInt"+__1.Id||
            !ReferenceEquals(__1.data,slot.Card)||!slot.Scope.Equals(h.World.EncounterBattle))return;
        h.ObserveCreate(slot.Scope,__1,slot);
    }
    internal static void WitnessPeerCreate(string actor,EventTriggerSync packet)
    {
        var h=current;var fight=FightManager.Instance;
        if(h==null||h.World.IsRemote||h.World.EncounterBattle is not ScopeRef scope||fight==null||!fight.isServer||fight.IsFake||
            packet.From!=actor||packet.Value==null||packet.Value.Length>131072||actor==h.World.LocalMember)return;
        try
        {
            var envelope=MemoryPack.MemoryPackSerializer.Deserialize<EventTriggerSync.EventTriggerData>(packet.Value);
            if(envelope.EventName!="CreateInt"+actor||envelope.ParamTypeName!=typeof(CreateData).AssemblyQualifiedName||
                envelope.ParamBytes==null||envelope.ParamBytes.Length==0)return;
            var created=MemoryPack.MemoryPackSerializer.Deserialize<CreateData>(envelope.ParamBytes);
            if(created.Id==actor&&created.dataType==DataType.Card)h.ObserveCreate(scope,created,null);
        }
        catch(Exception e){h.World.Log("event=expedition.card-peer-evidence-unavailable reason="+e.GetBaseException().Message);}
    }
    private void ObserveCreate(ScopeRef scope,CreateData created,CreatingDraw? local)
    {
        var fight=FightManager.Instance;string id=created.dataId,player=created.Id;
        if(fight==null||fight.IsFake||FightUI.IsReset||string.IsNullOrEmpty(id)||id.Length>220||
            !fight.statuses.TryGetValue(player,out var owner)||owner==null||owner.fatherObject is not (FightPlayer or OtherPlayer))return;
        var key=(scope,player,id);createCounts.TryGetValue(key,out int prior);int sequence=createCounts[key]=checked(prior+1);
        if(HealthRule(id)?.EnemyGrowthPercent is not >0)return;
        var hostRule=ObservedEnemySource(DataType.Card,id);
        var original=new OriginalDraw{Fight=fight,Epoch=fight.TempVarsMap,Owner=owner,Room=World.ExpeditionMembership,Source=hostRule};
        foreach(var body in fight.enemyManager.enemyList.Where(b=>LiveEnemy(fight,b)))
        {
            var status=(StatusManager)body.Status;int birth=CareerScriptBridge.Current?.OriginalBodyBirth(scope,status)??0;
            if(birth==0)continue;
            original.Enemies.Add(OpeningOrder.Hash(new object[]{status.InstanceId,birth,body.dataConfig.data["Id"]}),body);
        }
        if(!World.IsRemote)drawWitnesses[(scope,player,id,sequence)]=original;
        if(local!=null){local.Sequence=sequence;local.Enemies=original.Enemies.Keys.OrderBy(x=>x,StringComparer.Ordinal).ToArray();}
    }
}
