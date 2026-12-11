using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Fight.ActionCommand;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class GainHand
    {
        internal CareerRuleService Service=null!;
        internal GainTurn Turn=null!;
        internal DataConfig Data=null!;
        internal GainHand? Previous;
        internal HashSet<CardItem> Before=null!;
        internal readonly HashSet<string> Actual=new(StringComparer.Ordinal);
    }
    private sealed class GainPile
    {
        internal CareerRuleService Service=null!;
        internal GainTurn Turn=null!;
        internal FightCardManager Deck=null!;
        internal string Definition="";
        internal HashSet<DataConfig> Before=null!;
        internal NativeCombatCards Native=null!;
        internal HashSet<string> BeforePhysical=null!;
        internal DataConfig? Exact;
        internal readonly HashSet<DataConfig> Inserted=new();
        internal readonly Dictionary<string,DataConfig> InsertedPhysical=new(StringComparer.Ordinal);
        internal bool Accept(DataConfig data)=>data!=null&&!data.Vars.ContainsKey("Aura.TemporaryCombatOrigin")&&
            (Exact!=null?ReferenceEquals(Exact,data):!Before.Contains(data)&&data.data.TryGetValue("Id",out var id)&&id.Replace("*","")==Definition);
        internal void OnArrival(object sender,NotifyCollectionChangedEventArgs change)
        {
            if(change.Action!=NotifyCollectionChangedAction.Add||change.NewItems==null)return;
            bool draw=ReferenceEquals(sender,Deck.cardList);var pile=draw?Deck.cardList:Deck.usedCardList;
            for(int i=0;i<change.NewItems.Count;i++)
            {
                if(change.NewItems[i] is not DataConfig data||!Accept(data))continue;
                Inserted.Add(data);int at=change.NewStartingIndex+i;
                if(at<0||at>=pile.Count||!ReferenceEquals(pile[at],data))continue;
                var actual=Native.RecordPileId(draw?0:1,at);
                if(actual!=null&&!BeforePhysical.Contains(actual)&&ReferenceEquals(Native.OriginalPhysicalCard(actual),data))InsertedPhysical[actual]=data;
            }
        }
    }
    [ThreadStatic] private static GainHand? creatingGazeHand;
    private static void BeforeGazeCard(FightUI __instance,DataConfig __0,out GainHand? __state)
    {
        __state=null;
        var s=CareerScriptBridge.Current;
        if(s?.CurrentGaze() is not GainTurn t||!ReferenceEquals(__instance,t.Screen)||__0==null)return;
        __state=new GainHand{Service=s,Turn=t,Data=__0,Previous=creatingGazeHand,Before=new HashSet<CardItem>(FightUI.cardItemList)};
        creatingGazeHand=__state;
    }
    private static void ReadGazeHand(GainHand capture)
    {
        if(!capture.Service.OriginalGaze(capture.Turn))return;
        foreach(var item in FightUI.cardItemList)
            if(item!=null&&!capture.Before.Contains(item)&&ReferenceEquals(item.dataConfig,capture.Data)&&
                ReferenceEquals(item.status,capture.Turn.Seat.Body)&&capture.Service.cards.GetBattleCardId(item) is string id)
                capture.Actual.Add(id);
    }
    private static void ObserveGazeCard(string __0,bool __1)
    {
        var capture=creatingGazeHand;
        if(__1||capture==null||__0!="EndCreateCardItem"+capture.Turn.Seat.Body.InstanceId)return;
        try{ReadGazeHand(capture);}catch(Exception e){Diag.For(capture.Service.log, "difficulty.gain-hand-unavailable")?.Write(("reason", e.GetType().Name));}
    }
    private static void AfterGazeCard(GainHand? __state)
    {
        if(__state==null)return;
        creatingGazeHand=__state.Previous;
        try
        {
            ReadGazeHand(__state);
            foreach(var id in __state.Actual)__state.Service.AddGazeGain(__state.Turn,id);
        }
        catch(Exception e){Diag.For(__state.Service.log, "difficulty.gain-hand-unavailable")?.Write(("reason", e.GetType().Name));}
    }
    private static void BeforeGazePile(ScriptExecutor __instance,string __0,out GainPile? __state)
        =>__state=FreezeGazePile(__instance,__0,null,true);
    private static void BeforeGazeFake(ScriptExecutor __instance,out GainPile? __state)
        =>__state=FreezeGazePile(__instance,"cursecard_15",null,false);
    private static void BeforeGazeMaterial(ScriptExecutor __instance,DataConfig __0,out GainPile? __state)
        =>__state=__0==null?null:FreezeGazePile(__instance,"",__0,false);
    private static GainPile? FreezeGazePile(ScriptExecutor script,string definition,DataConfig? exact,bool targeted)
    {
        var s=CareerScriptBridge.Current;
        if(s?.CurrentGaze() is not GainTurn t||!ReferenceEquals(t.Seat.Body,script.Self)||
            targeted&&!ReferenceEquals(t.Seat.Body,script.status)||FightCardManager.Instance is not FightCardManager deck||deck.cardList==null||deck.usedCardList==null||
            s.cards.Source is not NativeCombatCards native)return null;
        var capture=new GainPile{Service=s,Turn=t,Deck=deck,Definition=(definition??"").Replace("*","").Trim(),Exact=exact,
            Native=native,BeforePhysical=new HashSet<string>(native.Read(s.scopes.LocalPlayer).Cards.Select(c=>c.Id),StringComparer.Ordinal),
            Before=new HashSet<DataConfig>(deck.cardList.Concat(deck.usedCardList))};
        deck.cardList.CollectionChanged+=capture.OnArrival;deck.usedCardList.CollectionChanged+=capture.OnArrival;
        return capture;
    }
    private static void AfterGazePile(GainPile? __state)
    {
        if(__state==null)return;
        __state.Deck.cardList.CollectionChanged-=__state.OnArrival;__state.Deck.usedCardList.CollectionChanged-=__state.OnArrival;
        if(!__state.Service.OriginalGaze(__state.Turn)||!ReferenceEquals(__state.Deck,FightCardManager.Instance)||
            __state.Service.cards.Source is not NativeCombatCards native)return;
        try
        {
            var board=native.Read(__state.Service.scopes.LocalPlayer);
            foreach(var row in board.Cards.Where(c=>!__state.BeforePhysical.Contains(c.Id)))
            {
                var data=native.OriginalPhysicalCard(row.Id);
                if(data!=null&&__state.Accept(data)){__state.Inserted.Add(data);__state.InsertedPhysical[row.Id]=data;}
            }
            foreach(var data in __state.Inserted)
            {
                var matches=__state.InsertedPhysical.Where(p=>ReferenceEquals(p.Value,data)).Select(p=>p.Key).ToArray();
                if(matches.Length==0)Diag.For(__state.Service.log, "difficulty.gain-pile-unavailable")?.Write(("reason", "original-slot-unverified"), ("instance", data.InstanceID));
                foreach(string original in matches)__state.Service.AddGazeGain(__state.Turn,original);
            }
        }
        catch(Exception e){Diag.For(__state.Service.log, "difficulty.gain-pile-unavailable")?.Write(("reason", e.GetType().Name));}
    }
    private void ChangeGazePrice(GainTurn turn,GainTier level,bool add)
    {
        var owner=scopes.LocalPlayer;var api=cards.Bind(system);var ops=transactions.Bind(system);
        var current=api.GetCostModifiers(turn.Seat.Battle,owner).Value.FirstOrDefault(p=>p.Provider==system.Provider.Value&&p.Spec.LocalId==level.CostKey);
        if(add?current!=null:current==null)return;
        var begin=ops.BeginOperation(new OperationRequest(turn.Seat.Battle,level.CostKey+(add?".apply."+ ++level.CostAttempt:".retire"),owner,"Difficulty.GainCard.Cost")).Value;
        if(begin.Transaction is not IWriteTransaction tx)return;
        try
        {
            var step=add?api.ApplyCardCostModifier(tx,owner,new CostModifierSpec(level.CostKey,CostLifetime.Turn,
                CostTarget.Both,add:level.Source.Rule.NextCardCost,nextAcceptedPlay:true)):
                api.RemoveCardCostModifier(tx,owner,level.CostKey,current!.Revision);
            if(!step.IsSuccess)throw new InvalidOperationException(step.Error.Message);
            var actual=ops.Commit(tx).Value;
            if(actual.Status!=OperationStatus.Committed)throw new InvalidOperationException(actual.Reason);
        }
        catch{ops.Cancel(tx,CancelReason.PrerequisiteLost);throw;}
    }
    private void AddGazeCurse(GainTurn turn,GainTier level,int threshold)
    {
        var game=GameConfigManager.Instance;var deck=FightCardManager.Instance;
        if(game==null||deck?.cardList==null)throw new InvalidOperationException("OriginalDeckUnavailable");
        var table=game.GetTable(DataType.Card);
        bool Eligible(KeyValuePair<string,Dictionary<string,string>> pair)
        {
            var row=pair.Value;string id=pair.Key;
            if(string.IsNullOrEmpty(id)||id.StartsWith("*",StringComparison.Ordinal)||!row.TryGetValue("Id",out string original)||id!=original||
                !game.DataConfigCache.TryGetValue(id,out var cached)||cached==null||cached.Type!=DataType.Card||cached.isCompiling||
                !row.TryGetValue("Type",out string type))return false;
            bool curse=type.Contains("诅咒")||type.Contains("詛咒")||type.IndexOf("curse",StringComparison.OrdinalIgnoreCase)>=0||
                row.TryGetValue("Tag",out string tags)&&tags.Split(new[]{'|',',',';',' '},StringSplitOptions.RemoveEmptyEntries).Contains("Curse",StringComparer.OrdinalIgnoreCase);
            return curse&&HardRowSignature(cached.data)==HardRowSignature(row);
        }
        var pool=table.dataDic.Where(Eligible).OrderBy(c=>c.Key,StringComparer.Ordinal).ToArray();
        if(pool.Length==0){Diag.For(log, "difficulty.curse-unavailable")?.Write(("reason", "empty-verified-pool"), ("threshold", threshold));return;}
        var chosen=pool[UnityEngine.Random.Range(0,pool.Length)];
        var card=new DataConfig(chosen.Key,DataType.Card);
        if(card.Type!=DataType.Card||HardRowSignature(card.data)!=HardRowSignature(chosen.Value))throw new InvalidOperationException("CardSourceChanged");
        var purpose=level.CostKey+"."+threshold;
        card.Vars["Aura.TemporaryCombatOrigin"]=purpose;
        int target=UnityEngine.Random.Range(0,deck.cardList.Count+1);
        // Only the live fight pile receives this object. The player's permanent deck never takes ownership.
        deck.cardList.Insert(target,card);
        deck.CardTagCheck(card);
        turn.Screen.DoCardUseAnimation(new UseCard.CardUseData{cardData=card,isBurning=false},false,true);
        Diag.For(log, "difficulty.temporary-curse")?.Write(
            ("owner", turn.Seat.Role.Id), ("operation", purpose), ("card", chosen.Key),
            ("instance", card.InstanceID));
    }
}
