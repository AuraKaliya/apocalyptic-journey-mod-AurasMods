using System;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using System.Linq;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed partial class CardWalletService
    {
        // Both sources use the original actor's native wallet. Only paid cards additionally address a profile when they award truth.
        internal void AdmitSettlementGold(CombatSettlement fact,string member,string provider,string rule,string version,int amount)
        {
            if(!Authority||!scopes.IsLive(fact.Target.Battle)||!cards.Current.Equals(fact.Target.Battle)||
                FightManager.Instance==null||FightManager.Instance.IsFake||fact.Kind!=CombatEffectKind.Damage||
                fact.Outcome!=CombatOutcome.Applied||amount<=0)throw new InvalidOperationException("The original native damage segment is unavailable.");
            var save=WalletNative.CurrentSave()??throw new InvalidOperationException("The original adventure wallet is unavailable.");
            EnsureHost(save);
            var row=new WalletOrder{Save=currentSave,Host=currentHost,Actor=member,Provider=provider,LocalId=rule,Version=version,
                Card=string.IsNullOrEmpty(fact.Source.DefinitionId)?rule:fact.Source.DefinitionId,Gold=amount,
                SettlementOperation=fact.Operation.Value,SettlementStep=fact.Step.Value,Step=1};
            AcceptGoldEntry(row);
        }

        internal Func<string,bool> TradeReady=_=>false;

        internal Func<WalletNativeFile,WalletOrder,bool>? VerifyVictoryGold;
        private void RequireVictoryOrigin(WalletNativeFile disk,WalletOrder order)
        {
            if(order.VictoryPlan!=null&&VerifyVictoryGold?.Invoke(disk,order)!=true)
                throw new InvalidOperationException("原存档尚不能证明这位参战者的胜利与受理金额。");
        }
        internal void AdmitVictoryGold(Data.Save.SaveInfo save,string member,string plan,string choice,string terms,string encounter,int amount)
        {
            if(!Authority||!ReferenceEquals(WalletNative.CurrentSave(),save)||!WalletNative.Digest(terms)||!WalletNative.Digest(encounter)||
                string.IsNullOrWhiteSpace(member)||string.IsNullOrWhiteSpace(plan)||amount<=0||save.roleTable?.ContainsKey(member)!=true)
                throw new InvalidOperationException("胜利分红对应的原冒险或玩家不可用。");
            EnsureHost(save);
            string provider=plan.Split('/')[0];
            var row=new WalletOrder{Save=currentSave,Host=currentHost,Actor=member,Provider=provider,LocalId=plan+"/VictoryGold",
                Version=terms,Card="FamiliarVictoryGold",VictoryPlan=plan,VictoryChoice=choice,SettlementOperation=encounter,SettlementStep="victory/"+plan,Step=1,Gold=amount};
            RequireVictoryOrigin(WalletNative.ReadAdventure(save),row);
            AcceptGoldEntry(row);
        }

        internal void AdmitTrade(ScopeRef battle,string member,string provider,string name,string version,string definition,string origin,string intent,int before,int amount)
        {
            if(!Authority||!scopes.IsLive(battle)||!cards.Current.Equals(battle)||FightManager.Instance?.IsFake!=false||!WalletNative.Digest(intent)||
                before<0||(long)before+amount<0)throw new InvalidOperationException("The original trade and wallet are unavailable.");
            var save=WalletNative.CurrentSave()??throw new InvalidOperationException("The original adventure wallet is unavailable.");
            EnsureHost(save);
            var row=new WalletOrder{Save=currentSave,Host=currentHost,Actor=member,Provider=provider,LocalId=name,Version=version,Card=definition,
                Gold=amount,SettlementOperation=intent+"/"+origin,SettlementStep=name,Trade=intent,TradeBefore=before,Step=1};
            AcceptGoldEntry(row);
        }

        internal (CardWalletStatus State,int Before,int After,string Reason)? OwnTrade(string intent)
        {
            var table=Authority?orders:replica;
            var row=table.Values.FirstOrDefault(x=>x.Trade==intent&&x.Actor==host.LocalPlayer.Id);
            if(row==null)return null;
            string? reason=row.Status==CardWalletStatus.Completed?CheckCompleted(row):null;
            return (reason==null?row.Status:CardWalletStatus.NeedsReconciliation,row.MoneyBefore,row.GoldAfterCallbacks??row.GoldPrimary??row.MoneyBefore,reason??row.Reason);
        }

        private void AcceptGoldEntry(WalletOrder row)
        {
            row.Id=row.Identity();
            if(orders.TryGetValue(row.Id,out var prior)||pendingAdmissions.TryGetValue(row.Id,out prior))
            {
                if(prior.Gold!=row.Gold||prior.Version!=row.Version||prior.Trade!=row.Trade||prior.TradeBefore!=row.TradeBefore)throw new InvalidOperationException("The original damage dividend has different terms.");
                return;
            }
            row.Sequence=++sequence;
            pendingAdmissions.Add(row.Id,row);
            PersistAdmissions();
            next=DateTime.MinValue;
        }
    }
}
