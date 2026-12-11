using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Witch.UI.Window;
using Aura.Core.Api.Records;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed class JournalAction
    {
        internal JourneySession Owner=null!;
        internal JournalAction? Parent;
        internal string Kind="",Title="",Subject="",Choice="",Instance="";
        internal readonly List<AdventureAssetChange> Changes=new();
        internal bool RanScript;
        internal DataConfig? Script;
    }
    private JournalAction? doingJourney;
    private IDisposable? journeyHooks;
    private JournalAction? StartAction(string kind,string title,string subject="",string choice="",DataConfig? exact=null)
    {
        var grant=journeyRewards?.JournalGrant;
        if(grant!=null && (kind=="RewardCard"&&grant.Instance==exact?.InstanceID ||
            kind=="RewardMoney"&&grant.Kind==Aura.Core.Api.Rewards.RewardGrantKind.Money ||
            kind=="RewardRelic"&&grant.Kind==Aura.Core.Api.Rewards.RewardGrantKind.Relic ||
            kind=="RewardConverted"&&grant.Kind==Aura.Core.Api.Rewards.RewardGrantKind.ExitConversion))return null;
        if(journey==null)PollJourney();
        var session=journey;
        if(session==null||!OriginalJournalBody(session.Book,session.Role)||!JourneyEnabled())return null;
        session.LastSeen=clock.ElapsedMilliseconds;
        var parent=doingJourney;
        CheckpointJourney(session,"Assets","","本人资产变化");
        return doingJourney=new JournalAction{Owner=session,Parent=parent,Kind=kind,Title=title,Subject=subject,Choice=choice,
            Instance=exact?.InstanceID??"",Script=exact};
    }
    private void EndAction(JournalAction action,Exception? error)
    {
        if(!ReferenceEquals(doingJourney,action))return;
        doingJourney=action.Parent;
        var session=action.Owner;
        if(!ReferenceEquals(journey,session)||!OriginalJournalBody(session.Book,session.Role)||!JourneyEnabled())return;
        session.LastSeen=clock.ElapsedMilliseconds;
        action.Changes.AddRange(ReadJourneyChanges(session));
        var changes=action.Changes.ToArray();
        bool proved=action.Kind switch {
            "EventChoice"=>action.RanScript,"EventOpened"=>action.RanScript,
            "RewardCard"=>changes.Any(c=>c.Instance==action.Instance&&c.After>c.Before),
            "Purchase"=>action.Instance.Length!=0 ? changes.Any(c=>c.Instance==action.Instance&&c.After>c.Before) :
                changes.Any(c=>c.Container=="Shop"&&c.Definition=="Divinations"&&c.After>c.Before || c.Container=="Wallet"&&c.After<c.Before),
            "Sale"=>changes.Any(c=>c.Instance==action.Instance&&c.After<c.Before),
            "PurchasedEnchantment"=>changes.Any(c=>c.Container=="Enchantment"&&c.After>c.Before),
            "RewardBlessing"=>changes.Any(c=>c.Container=="Blessing"&&c.After>c.Before),
            "RewardMoney" or "RewardConverted"=>changes.Any(c=>c.Container=="Wallet"&&c.After>c.Before),
            "RewardRelic"=>changes.Any(c=> (c.Container=="Relic"||c.Container=="StoredRelic") && c.After>c.Before),
            _=>changes.Length>0 };
        if(proved||changes.Length>0)
        {
            string label=error!=null?action.Title+"（原流程中断）":proved?action.Title:"观察到资产变化，原操作结果未证实";
            EmitJourney(session,proved?action.Kind:"Assets",action.Subject,label,action.Choice,changes);
        }

    }
    private sealed class JourneyHooks : IDisposable
    {
        private const string Id="Aura.Core.Records.PersonalJourney";
        private static AdventureRecordService? installed;
        private readonly AdventureRecordService service;
        private readonly Harmony patches=new Harmony(Id);
        internal JourneyHooks(AdventureRecordService service)
        {
            this.service=service;installed=service;
            void Attach(MethodBase? target,string before,bool finish=true)
            {
                if(target==null){Diag.For(service.log, "records.journal-hook-unavailable")?.Write(("reason", before));return;}
                try { patches.Patch(target,new HarmonyMethod(typeof(JourneyHooks),before),finalizer:finish?new HarmonyMethod(typeof(JourneyHooks),nameof(Finish)):null); }
                catch(Exception ex){Diag.For(service.log, "records.journal-hook-unavailable")?.Write(("cause", before), ("reason", ex.GetBaseException()));}
            }
            MethodInfo? Original(Type owner,string name)=>AccessTools.Method(owner,"$Rougamo_"+name);
            Attach(Original(typeof(EventUI),"Init"),nameof(OpenEvent));
            Attach(Original(typeof(EventUI),"Chicked"),nameof(ChooseEvent));
            Attach(AccessTools.Method(typeof(ScriptExecutor),"RunScript",new[]{typeof(string)}),nameof(RunningScript),false);
            Attach(Original(typeof(ShopItem),"TryBuy"),nameof(Buy));
            Attach(Original(typeof(SellItem),"TrySell"),nameof(Sell));
            Attach(Original(typeof(CardChoiceUI),"Select"),nameof(Card));
            Attach(Original(typeof(BattleRewardsUI),"OnDestroy"),nameof(ConvertRewards));
            MethodInfo? Closure(Type type,string action,string evidenceField)
            {
                return type.GetNestedTypes(BindingFlags.NonPublic|BindingFlags.Public)
                    .Where(t=>AccessTools.Field(t,evidenceField)!=null)
                    .SelectMany(t=>t.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
                    .SingleOrDefault(m=>m.Name.StartsWith("<"+action+">b__",StringComparison.Ordinal)&&m.ReturnType==typeof(void)&&m.GetParameters().Length==0);
            }
            Attach(Closure(typeof(BlessingChoiceGenerator),"CreateBlessUI","index"),nameof(RewardBlessing));
            Attach(Closure(typeof(CardEnchUI),"ShowCardToEnch","enchItem"),nameof(Enchanted));
            foreach(string method in new[]{"<SetMoney>b__0","<RandomSetRelic>b__0"})
            {
                var original=typeof(BattleRewardsUI).GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic)
                    .SelectMany(t=>t.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly))
                    .FirstOrDefault(m=>m.Name==method&&m.GetParameters().Length==0);
                Attach(original,method=="<SetMoney>b__0"?nameof(RewardMoney):nameof(RewardRelic));
            }
        }
        private static JournalAction? Start(string kind,string title,string subject="",string choice="",DataConfig? data=null)
        {
            try{return installed?.StartAction(kind,title,subject,choice,data);}
            catch(Exception ex){Diag.For(installed?.log, "records.journal-entry-unavailable")?.Write(("reason", ex.GetBaseException()));return null;}
        }
        private static string Definition(DataConfig? item)=>item?.data?.TryGetValue("Id",out var id)==true?id:"";
        private static string Name(DataConfig? item)=>item?.data?.TryGetValue("Name",out var title)==true?title:Definition(item);
        private static void OpenEvent(string __0,out JournalAction? __state)=>__state=Start("EventOpened","进入事件",__0);
        private static void ChooseEvent(string __1,DataConfig ___dataConfig,out JournalAction? __state)=>
            __state=Start("EventChoice",Name(___dataConfig),Definition(___dataConfig),__1,___dataConfig);
        private static void RunningScript(ScriptExecutor __instance,string __0)
        {
            var action=installed?.doingJourney;if(action==null)return;
            if(action.Kind=="EventChoice" && ReferenceEquals(action.Script,__instance.dataConfig)&&__0==action.Choice+"Script" ||
                action.Kind=="EventOpened" && __0=="InitScript" && Definition(__instance.dataConfig as DataConfig)==action.Subject)action.RanScript=true;
        }
        private static void Buy(ShopItem __instance,out JournalAction? __state)=>
            __state=ReferenceEquals(installed?.journeyShop?.JournalNativeItem,__instance)?null:Start("Purchase","购买 "+(string.IsNullOrEmpty(__instance.itemName)?__instance.ItemType:__instance.itemName),
                Definition(__instance.dataConfig as DataConfig),__instance.itemPrice.ToString(System.Globalization.CultureInfo.InvariantCulture),
                __instance.ItemType is "Card" or "Relic" or "Bless"?__instance.dataConfig as DataConfig:null);
        private static void Sell(SellItem __instance,out JournalAction? __state)=>
            __state=ReferenceEquals(installed?.journeyShop?.JournalNativeItem,__instance)?null:Start("Sale","出售 "+Name(__instance.dataConfig as DataConfig),Definition(__instance.dataConfig as DataConfig),"",__instance.dataConfig as DataConfig);
        private static void Card(DataConfig __1,out JournalAction? __state)=>__state=Start("RewardCard","领取 "+Name(__1),Definition(__1),"",__1);
        private static void RewardBlessing(int ___index,out JournalAction? __state)=>
            __state=Start("RewardBlessing","领取祝福组合","BlessingChoice",(___index+1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        private static void Enchanted(ShopItem ___enchItem,out JournalAction? __state)=>
            __state=Start("PurchasedEnchantment","购买卡牌附魔",Definition(___enchItem.dataConfig as DataConfig));
        private static void RewardMoney(out JournalAction? __state)=>__state=Start("RewardMoney","领取战后金币","Money");
        private static void RewardRelic(out JournalAction? __state)=>__state=Start("RewardRelic","领取战后遗物","Relic");
        private static void ConvertRewards(out JournalAction? __state)=>__state=Start("RewardConverted","未领奖励折算","BattleRewardsUI");
        private static Exception? Finish(Exception? __exception,JournalAction? __state)
        {
            if(__state!=null)try{installed?.EndAction(__state,__exception);}
            catch(Exception ex){Diag.For(installed?.log, "records.journal-result-unavailable")?.Write(("reason", ex.GetBaseException()));}
            return __exception;
        }
        public void Dispose(){if(ReferenceEquals(installed,service)){installed=null;patches.UnpatchAll(Id);}}
    }
}
