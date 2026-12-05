using System;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private sealed class DeckIntent
    {
        internal BattlePolicy Rule=null!;
        internal ExpeditionIntentSource Terms=null!;
        internal Enemy Body=null!;
        internal ObjectCard Original=null!;
        internal object Epoch=null!;
    }
    private sealed class DeckAction
    {
        internal DeckIntent Intent=null!;
        internal ScopeRef Battle;
        internal int Batch,Slots;
        internal bool Invoked;
    }
    private readonly ConditionalWeakTable<StatusManager,DeckIntent> originalDeckIntents=new();
    [ThreadStatic] private static DeckAction? deckAction;
    private static readonly System.Reflection.FieldInfo ConsumedIntentBatch=AccessTools.Field(typeof(FightManager),"lastConsumedActionIntentBatchRevision");
    private void AddOriginalDeckIntent(BattlePolicy policy,ExpeditionEncounter node,Enemy enemy,StatusManager status)
    {
        var pool=node.EnemyTerms!.DeckIntents;
        if(pool.Length==0||originalDeckIntents.TryGetValue(status,out _))return;
        var roster=approvedRoster;
        if(roster==null||roster.Token!=OriginalRosterToken())throw new RosterFault("该节点的敌方意图未准入。");
        string seed=OpeningOrder.Hash(new object[]{node.Run,node.Floor,node.Position,node.Destination,status.InstanceId,"deck-intent"});
        var terms=pool[ExpeditionDecision.Draw(seed,pool.Length)];
        CheckIntentSource(terms);
        var card=new ObjectCard{status=status};card.Init(new DataConfig(terms.Intent.Id,DataType.EnemyCard));
        if(!ReferenceEquals(card.dataConfig.scriptExecutor.Self,status)||card.dataConfig.data["Id"]!=terms.Intent.Id)
            throw new RosterFault("原敌方行动没有取得约定的脚本和持有者。");
        // ApplyIntent indexes this very list on every peer. A card in the intent display alone is never executed.
        enemy.FightAction.AddCard(card);
        originalDeckIntents.Add(status,new DeckIntent{Rule=policy,Terms=terms,Body=enemy,Original=card,Epoch=policy.Fight.TempVarsMap});
    }
    private static void BeginDeckAction(ObjectAction __instance,out DeckAction? __state)
    {
        __state=deckAction;deckAction=null;
        var h=ActiveExpedition();var card=__instance.TryGetCard();var role=RoleTable.Instance;
        if(h==null||h.World.IsRemote||role==null||h.World.EncounterBattle is not ScopeRef battle||
            card?.status is not StatusManager status||!h.originalDeckIntents.TryGetValue(status,out var lease)||
            !ReferenceEquals(card,lease.Original)||!ReferenceEquals(lease.Body.FightAction,__instance))return;
        var fight=lease.Rule.Fight;
        if(FightUI.IsReset||!lease.Rule.IsCurrent(lease.Rule.Adventure)||!ReferenceEquals(fight.TempVarsMap,lease.Epoch)||
            !fight.isServer||status.CurHp<=0||!fight.enemyManager.enemyList.Contains(lease.Body)||
            !fight.statuses.TryGetValue(status.InstanceId,out var live)||!ReferenceEquals(live,status)||
            !Singleton<TempDataManager>.Instance.RoleStatusMap.TryGetValue(role.Id,out var actors)||!actors.Contains(status.InstanceId))return;
        var intent=__instance.CaptureIntent();
        int revision=(int)ConsumedIntentBatch.GetValue(fight);
        if(intent?.CardIds==null||intent.CardIds.Length==0||intent.CardIds[0]!=lease.Terms.Intent.Id||revision<0)return;
        deckAction=new DeckAction{Intent=lease,Battle=battle,Batch=revision,Slots=intent.CardIds.Length};
    }
    private static Exception? EndDeckAction(DeckAction? __state,Exception? __exception)
    {deckAction=__state;return __exception;}
    internal static void RunDeckIntent(ScriptExecutor? e)
    {
        var h=ActiveExpedition();var call=deckAction;var role=RoleTable.Instance;
        if(h==null||call==null||call.Invoked||role==null||e==null||!call.Battle.Equals(h.World.EncounterBattle)||
            !ReferenceEquals(call.Intent.Original.dataConfig.scriptExecutor,e)||!ReferenceEquals(e.Self,call.Intent.Body.Status)||
            !ReferenceEquals(e.Target,FightPlayer.Instance?.Status)||e.Target?.InstanceId!=role.Id)return;
        call.Invoked=true;
        try
        {
            h.CheckIntentSource(call.Intent.Terms);
            var n=call.Intent.Rule.Expedition!;
            string id=OpeningOrder.Hash(new object[]{h.World.CurrentSave,n.Run,n.Floor,n.Position,n.Destination,call.Battle.InstanceId,
                call.Battle.Generation,call.Batch,e.Self.InstanceId,call.Slots,call.Intent.Terms.Intent.Id,role.Id});
            h.StartDeckOrder(id,call.Intent,role);
        }
        catch(Exception error){h.ExpeditionProblem(error);}
    }
}
