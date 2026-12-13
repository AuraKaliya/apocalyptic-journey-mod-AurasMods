using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class MoneyCall
        {
            internal RoleTable Owner=null!;
            internal int Before;
            internal MoneyCall? Parent;
            internal bool Notified;
        }
        [ThreadStatic] private static MoneyCall? moneyCall;
        private readonly Dictionary<RoleTable,int> initializingWallets=new Dictionary<RoleTable,int>();
        private readonly HashSet<string> moneyPreviewCards=new HashSet<string>(StringComparer.Ordinal);
        private bool walletChanged;
        private const string TradePatch="Aura.Core.CareerWallet";
        private Harmony? tradeHooks;
        private void AttachWalletRebates()
        {
            tradeHooks=new Harmony(TradePatch);
            HarmonyMethod Patch(string name)=>new HarmonyMethod(typeof(CareerRuleService),name);
            tradeHooks.Patch(AccessTools.PropertySetter(typeof(RoleTable),"Money"),prefix:Patch(nameof(BeginMoney)),finalizer:Patch(nameof(EndMoney)));
            tradeHooks.Patch(AccessTools.Method(typeof(RoleTable),"Init"),prefix:Patch(nameof(BeginWalletInit)),finalizer:Patch(nameof(EndWalletInit)));
            tradeHooks.Patch(AccessTools.Method(typeof(RoleTable),"OnPropertyChanged"),prefix:Patch(nameof(ObserveMoney)));
        }
        private static void BeginWalletInit(RoleTable __instance)
        {
            var h=CareerScriptBridge.Current;if(h==null)return;
            h.initializingWallets.TryGetValue(__instance,out var n);h.initializingWallets[__instance]=n+1;
        }
        private static void EndWalletInit(RoleTable __instance)
        {
            var h=CareerScriptBridge.Current;if(h==null||!h.initializingWallets.TryGetValue(__instance,out var n))return;
            if(n>1)h.initializingWallets[__instance]=n-1;else h.initializingWallets.Remove(__instance);
        }
        private static void BeginMoney(RoleTable __instance,out MoneyCall? __state)
        {
            __state=null;var h=CareerScriptBridge.Current;
            if(h==null||!ReferenceEquals(__instance,RoleTable.Instance)||h.initializingWallets.ContainsKey(__instance)||
                FightManager.Instance?.IsFake==true||!h.scopes.ProfileReady||__instance.Id!=h.scopes.LocalPlayer.Id)return;
            __state=new MoneyCall{Owner=__instance,Before=__instance.Money,Parent=moneyCall};moneyCall=__state;
        }
        private static void EndMoney(MoneyCall? __state){if(__state!=null&&ReferenceEquals(moneyCall,__state))moneyCall=__state.Parent;}
        private static void ObserveMoney(RoleTable __instance,string __0)
        {
            var h=CareerScriptBridge.Current;var call=moneyCall;
            if(h==null||call==null||call.Notified||__0!="Money"||!ReferenceEquals(call.Owner,__instance))return;
            call.Notified=true;h.walletChanged=true;
            int current=__instance.Money;long delta=(long)current-call.Before;
            if(delta==0||__instance.Career?.data==null||!__instance.Career.data.TryGetValue("Id",out var role))return;
            var direction=delta>0?WalletDirection.Income:WalletDirection.Spending;
            var entries=h.reactions.Values.Where(r=>r.Live&&r.Rule.Career==role&&r.Rule is WalletRebate wr&&wr.Direction==direction)
                .OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Rule.LocalId,StringComparer.Ordinal).ToArray();
            foreach(var entry in entries)
            {
                var rule=(WalletRebate)entry.Rule;
                string key="Aura.Wallet.Rebate/"+entry.Provider+"/"+rule.LocalId;
                int rem=0;
                if(__instance.SpecialVarMap.TryGetValue(key,out var value)||rule.LegacyRemainder!=null&&__instance.SpecialVarMap.TryGetValue(rule.LegacyRemainder,out value))
                {
                    if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out rem)||rem<0||rem>=rule.Denominator)
                    {Diag.For(h.log, "wallet.rebate-declined")?.Write(("declaration", rule.LocalId), ("reason", "invalid-remainder"));continue;}
                }
                var (added,remainder)=Rebate(rule,current,delta,rem);
                __instance.SpecialVarMap[key]=remainder.ToString(CultureInfo.InvariantCulture);
                // The original change owns the single property notification. This contribution is never multiplied twice.
                current+=(int)added;__instance.money=current;
                Diag.For(h.log, "wallet.rebate")?.Write(
                    ("player", __instance.Id), ("declaration", rule.LocalId), ("delta", delta),
                    ("added", added));
            }
        }
        internal static (int Added,int Remainder) Rebate(WalletRebate rule,int current,long delta,int remainder)
        {
            long numerator=Math.Abs(delta)*rule.Numerator+Math.Clamp(remainder,0,rule.Denominator-1);
            var added=Math.Min(Math.Max(0,2147483646L-current),numerator/rule.Denominator);
            return ((int)added,(int)(numerator%rule.Denominator));
        }
        private static string SeatRebateKey(ReactionEntry entry)=>"Aura.Wallet.Rebate/"+entry.Provider+"/"+entry.Rule.LocalId;
        internal int SeatGoldAfter(string career,Dictionary<string,int> values,int before,int amount,int multiplier=100)
        {
            long delta=amount>0?(long)amount*multiplier/100:amount;
            int current=(int)Math.Clamp(before+delta,0,int.MaxValue-1L);
            long actual=(long)current-before;
            if(actual==0)return current;
            var direction=actual>0?WalletDirection.Income:WalletDirection.Spending;
            foreach(var entry in reactions.Values.Where(r=>r.Live&&r.Rule.Career==career&&r.Rule is WalletRebate wr&&wr.Direction==direction)
                .OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Rule.LocalId,StringComparer.Ordinal))
            {
                var rule=(WalletRebate)entry.Rule;
                string key=SeatRebateKey(entry);
                values.TryGetValue(key,out int remainder);
                var (added,remaining)=Rebate(rule,current,actual,remainder);
                values[key]=remaining;
                current+=added;
            }
            return current;
        }
        private void UpdateWalletPreviews()
        {
            if(!walletChanged)return;walletChanged=false;
            if(moneyPreviewCards.Count==0||FightUI.cardItemList==null)return;
            foreach(var card in FightUI.cardItemList.ToArray())
                if(card?.dataConfig?.data!=null&&card.dataConfig.data.TryGetValue("Id",out var id)&&moneyPreviewCards.Contains(id))card.DataUpdate();
        }
    }
}
