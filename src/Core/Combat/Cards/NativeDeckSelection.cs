using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Combat.Cards;
using Aura.Foundation.Storage;
using HarmonyLib;
using Michsky.MUIP;
using Witch.Core;
using UIManager=Witch.UI.UIManager;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

// SelectDeckCards can wait behind a prior window. Correlate the actual source list,
// never "the next DeckUI", its translated title, or a copied list of names.
internal sealed class NativeDeckOffer
{
    internal readonly ScopeRef Battle;
    internal readonly DeckUI Window;
    internal readonly string Actor,Source;
    internal readonly object Executor;
    internal readonly int Count;
    internal readonly List<IDataConfig> Selected;
    internal readonly DataConfig[] Cards;
    internal readonly DisplayCard[] Views;
    internal readonly string[] Ids;
    internal readonly bool Automatic;
    internal NativeDeckOffer(ScopeRef battle,DeckUI window,string actor,string source,int count,
        List<IDataConfig> selected,DataConfig[] cards,DisplayCard[] views,bool automatic,string[] ids,object executor)
    {Battle=battle;Window=window;Actor=actor;Source=source;Count=count;Selected=selected;Cards=cards;Views=views;Automatic=automatic;Ids=ids;Executor=executor;}
    internal bool Live()
    {
        if(Window==null||!Window.isActiveAndEnabled||UIManager.Instance?.GetUI<DeckUI>("DeckUI")!=Window||
            FightManager.Instance==null||FightManager.Instance.IsFake||FightUI.IsReset||RoleTable.Instance?.Id!=Actor||
            FightCardManager.Instance?.cardList is not {} draw||Selected.Count>=Count)return false;
        for(int i=0;i<Cards.Length;i++)
            if(Views[i]==null||!ReferenceEquals(Views[i].dataConfig,Cards[i])||
                !draw.Any(c=>ReferenceEquals(c,Cards[i]))||
                Views[i].isSelect!=Selected.Any(c=>ReferenceEquals(c,Cards[i])))return false;
        return Selected.All(x=>Cards.Any(c=>ReferenceEquals(c,x)));
    }
    internal bool Choose(int index)
    {
        if(!Automatic||!Live()||(uint)index>=Cards.Length||Views[index].isSelect||!Views[index].isActiveAndEnabled)return false;
        var button=Views[index].transform.parent.GetComponent<ButtonManager>();
        if(button==null||!button.isActiveAndEnabled||!button.isInteractable)return false;
        int before=Selected.Count;
        button.onClick.Invoke();
        return Selected.Count==before+1&&ReferenceEquals(Selected[before],Cards[index]);
    }
}

internal sealed partial class CombatCardService
{
    internal Action<NativeDeckOffer>? OfferReceived;
    internal bool EnsurePickers(ScopeRef battle)=>battle.Equals(Current)&&native?.ObservePickers()==true;
    internal Action<ScopeRef,string,string,int>? NativeChoice;
    internal (CardCostQuote? price,string[] tags)[]? SelectionFacts(string[] ids)
    {
        if(Current is not {} scope)return null;
        var read=Query(host,scope,Player,(b,board)=>
        {
            var pile=board.Cards.Where(x=>x.Zone==CardZone.DrawPile).ToDictionary(x=>x.Id);
            var rows=ids.Select(id=>pile.TryGetValue(id,out var card)
                ?((CardCostQuote?)b.Costs.Quote(b.Scope,b.Owner,board,card,null,new Revision(b.Revision)),card.Tags)
                :(null,Array.Empty<string>())).ToArray();
            return Result<(CardCostQuote?,string[])[]>.Success(rows);
        });
        return read.IsSuccess?read.Value:null;
    }
    internal bool AdvisedTurnEnd(ScopeRef battle)=>native?.AdvisedTurnEnd(battle)==true;
    internal bool SubmitAdvisedCard(ScopeRef battle,string id,string? target,int debit,Action<object> bind)
    {
        if(native==null||native.PlayInProgress||native.DrawingHand||!battle.Equals(Current)||!CardItem.canUse||!PriceReady(battle))return false;
        var ready=Query(host,battle,Player,(b,board)=>
        {
            var quote=Quote(b,board,id,null);
            if(!quote.IsSuccess||quote.Value.Debit!=debit||quote.Value.Conflicts.Count>0||board.Find(id) is not {} record||NativeCombatCards.UnsafeDisposition(record.Tags))return CostLedger.Fail(CoreErrorCode.StaleRevision,"实付费用已变化");
            return Playable(board,board.Find(id),quote.Value,target);
        });
        if(!ready.IsSuccess||native.BlueprintHand(id) is not CommonCardItem item||!item.isActiveAndEnabled||
            item.hasDone||item.hasUse||item.scriptExecutor==null||item.enchScriptExecutor!=null||
            NativeCombatCards.UnsafeDisposition(item.Tags)||item.Vars.GetValueOrDefault("NeedRemove","")=="True")return false;
        bind(item.scriptExecutor);
        native.Play(id,target);return true;
    }
}

internal sealed partial class NativeCombatCards
{
    internal bool AdvisedTurnEnd(ScopeRef battle)
    {
        if(UI is not {} screen||!battle.Equals(world.Current)||PlayInProgress||DrawingHand||closingTurn!=null||
            BlocksBattleInput()||WaitForInput(battle)||!new ClosingTurn(screen,battle).Live(this))return false;
        // The manual input queue must never retain a command after the pilot relinquishes control.
        continuingEnd=true;
        try{screen.onChangeTurnBtn();return true;}
        finally{continuingEnd=false;}
    }
    internal static bool UnsafeDisposition(IEnumerable<string> tags)=>tags.Any(t=>t is
        "Instant" or "Annihilation" or "Fragmented" or "Combo" or "Ouroboros");
    private sealed class SelectionSource
    {
        internal ScopeRef Battle;
        internal string Actor="",Definition="";
        internal bool Automatic;
        internal object Executor=null!;
    }
    private readonly ConditionalWeakTable<List<IDataConfig>,SelectionSource> selectionSources=new();
    private const string PickerPatch="Aura.Core.CombatDeckSelection";
    private Harmony? pickerHooks;
    // Patching ScriptExecutor can run its type initializer (Addressables). Wait for a live,
    // readable fight and a real script instance. Never make payment hooks depend on the picker.
    internal bool ObservePickers()
    {
        if(!ReferenceEquals(current,this)||paidHooks==null)return false;
        if(pickerHooks!=null)return true;
        if(FightPlayer.Instance?.Status==null||UI==null)return false;
        var hooks=new Harmony(PickerPatch);
        try{InstallDeckObserver(hooks);pickerHooks=hooks;return true;}
        catch{hooks.UnpatchAll(PickerPatch);throw;}
    }
    private static void InstallDeckObserver(Harmony hooks)
    {
        foreach(var name in new[]{nameof(ScriptExecutor.BurnCard),nameof(ScriptExecutor.ThrowCard)})
            hooks.Patch(AccessTools.DeclaredMethod(typeof(ScriptExecutor),name),
                prefix:new HarmonyMethod(PaidMethod(nameof(BeforeHandPick))),postfix:new HarmonyMethod(PaidMethod(nameof(HandPick))));
        hooks.Patch(AccessTools.DeclaredMethod(typeof(ScriptExecutor),"SelectDeckCards"),prefix:new HarmonyMethod(PaidMethod(nameof(ObserveDeckRequest))));
        hooks.Patch(AccessTools.DeclaredMethod(typeof(DeckUI),nameof(DeckUI.CreateDeckMenuForSelect)),postfix:new HarmonyMethod(PaidMethod(nameof(ObserveDeckMenu))));
    }
    private static void BeforeHandPick(out bool __state)=>__state=!FightUI.InIEn;
    private static void HandPick(bool __state,ScriptExecutor __instance,string __0)=>Call(h=>
    {
        if(!__state||__0!="1"||!FightUI.InIEn||FightUI.SpecialCount!=1||UI?.instance==null||
            h.Active() is not {Play:{Paid:true} play} action||!ReferenceEquals(action.Item.scriptExecutor,__instance))return;
        h.world.NativeChoice?.Invoke(play.Battle.Scope,play.Play,FightUI.SelectType,UI.instance.GetInstanceID());
    });
    // Audited 27595138 UseScript signatures. Replacements still get hints when recognizable, never execution.
    internal static int RetrievalLimit(string definition,string script)
    {
        if(definition is not ("careercard_1" or "timekeeper_18")||script.Length>8192)return 0;
        var fingerprint=AtomicFileStore.Key(string.Concat(script.Where(c=>!char.IsWhiteSpace(c)))).ToUpperInvariant();
        return (definition,fingerprint) switch
        {
            ("careercard_1","6E9F553E298237F50808625E69673E156EBAA6788080CAA4722EB342B7D28627")=>1,
            ("timekeeper_18","3123C0D1DD005860BA22AEE6ABCE379146B5C7E0C885478538A0954CD6A64F26")=>2,
            _=>0
        };
    }
    internal static bool IsRetrieval(string script)
    {
        // Conservative allow-list of effects, not of window types. A sacrifice uses the same picker.
        string body=string.Concat(script.Where(c=>!char.IsWhiteSpace(c)));
        return body.Contains("PackToDeckAction(\"1\",DeckCard.Cast<IDataConfig>().ToList(),")&&
            body.Contains("GetCardFromDeck(list[0]);")&&!body.Contains("RemoveCard(")&&!body.Contains("BurnCard")||
            System.Text.RegularExpressions.Regex.IsMatch(body,@"^SetStatus\(""Self""\);AddCardByCardList\(""[1-9]""(?:,""[a-zA-Z_]+"")?\);$");
    }
    private static void ObserveDeckRequest(ScriptExecutor __instance,List<IDataConfig> __1)=>Call(h=>
    {
        if(__1==null)return;
        h.selectionSources.Remove(__1);
        if(h.world.Current is not {} battle||__instance.dataConfig is not DataConfig config||FightPlayer.Instance?.Status is not {} actor||
            !ReferenceEquals(__instance.Self,actor)||RoleTable.Instance?.Id!=actor.InstanceId||
            !config.data.TryGetValue("UseScript",out var body)||!IsRetrieval(body))return;
        string definition=config.data["Id"];
        // Unknown/replaced effects are never authorized for unattended selection.
        bool original=RetrievalLimit(definition,body)>0;
        h.selectionSources.Add(__1,new SelectionSource{Battle=battle,Actor=actor.InstanceId,Definition=definition,Executor=__instance,
            Automatic=original});
    });
    private static void ObserveDeckMenu(DeckUI __instance,int __0,List<IDataConfig> __1,List<IDataConfig> __2)=>Call(h=>
    {
        if(!h.selectionSources.TryGetValue(__2,out var origin))return;
        h.selectionSources.Remove(__2);
        if(!origin.Battle.Equals(h.world.Current)||__0<1||__0>__2.Count||__1.Count!=0||__2.Count>512)return;
        var list=__instance.transform.Find("Window Manager/Windows/新牌堆/Content/List View Custom/Scroll Area/List");
        if(list==null)return;
        var items=list.GetComponentsInChildren<DisplayCard>().Where(x=>x.dataConfig!=null).ToArray();
        var cards=__2.OfType<DataConfig>().ToArray();
        if(cards.Length!=__2.Count||items.Length!=cards.Length||cards.Distinct().Count()!=cards.Length||
            cards.Where((v,i)=>!ReferenceEquals(items[i].dataConfig,v)).Any())return;
        var offer=new NativeDeckOffer(origin.Battle,__instance,origin.Actor,origin.Definition,__0,__1,cards,items,origin.Automatic,
            cards.Select(c=>h.drawSlots.FirstOrDefault(s=>ReferenceEquals(s.Data,c))?.Id??"").ToArray(),origin.Executor);
        if(offer.Live())h.world.OfferReceived?.Invoke(offer);
    });
}
