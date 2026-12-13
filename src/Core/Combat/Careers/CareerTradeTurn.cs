using System;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed partial class Turn : ICareerTradeTurn
        {
            private DataConfig? CardData()
            {
                CheckRead();
                if(ActorFrame!=null)return ActorFrame.OriginalData;
                if(OriginalCard is not string card||host.cards.Source is not NativeCombatCards native)return null;
                return native.ProvenOrigin(card) is string id
                    ?RoleTable.Instance.cardList.SingleOrDefault(item=>item.InstanceID==id)
                    :native.OriginalPhysicalCard(card);
            }
            private string CardField(string field)
            {
                if(!ValidId(field))throw new ArgumentException("缺少实牌属性名。");
                return "Aura.Card/"+source.Provider.Value+"/"+field;
            }
            public int ReadOriginalCardValue(string field)
            {
                return CardData() is {} data&&data.Vars.TryGetValue(CardField(field),out var value)&&
                    int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n:0;
            }
            public void SetOriginalCardValue(string field,int value)
            {
                Check();
                var data=CardData()??throw new InvalidOperationException("原实牌已离场。");
                data.Vars[CardField(field)]=N(value);
            }
            public void DiscardEntireHand()
            {
                Check();
                if(ActorFrame!=null){ActorFrame.ForceDiscard();return;}
                foreach(var card in Witch.UI.Window.FightUI.cardItemList.ToArray())
                    if(card!=null&&!card.hasDone&&Witch.UI.Window.FightUI.cardItemList.Contains(card))card.InternalThrow();
            }
            public int AdventureGold
            {
                get
                {
                    CheckRead();
                    if(ActorFrame!=null)return ActorFrame.ReadGold();
                    if(Moment==CareerMoment.CardPrepared)host.moneyPreviewCards.Add(Definition);
                    return Math.Max(0,(int)RoleTable.Instance.Money);
                }
            }
            public void RefreshTradePreviews(){Check();if(ActorFrame==null)host.walletChanged=true;}
            private Func<bool>? originalPlayerTurn;
            public bool IsOriginalPlayerTurn {get{CheckRead();return originalPlayerTurn?.Invoke()??FightManager.Instance?.fightType==FightType.Player;}}
            public string HandArrival(string instance){CheckRead();return ActorFrame!=null?instance:host.cards.HandArrival(Battle,Player,instance);}
            public int Energy {get{CheckRead();return Math.Max(0,ActorFrame!=null?ActorFrame.ReadEnergy():FightPlayer.Instance.CurPowerCount);}}
            public void ClearShield(){Check();executor.Self.Defend=0;}
            public void SetValueDisplay(int value){CheckRead();executor.AddDescription("1","Value",N(value));}
            public void DamageUnit(string unit,int amount,string damageType)
            {
                if(amount>0&&OriginalUnit(unit) is {CurHp:>0} target&&target.state!=IStatusManager.State.Dead)
                    WithUnit(unit,()=>executor.Damage(N(amount),damageType));
            }

            private string TradeIdentity(string step)
            {
                if(!ValidId(step)||FightManager.Instance==null||FightManager.Instance.IsFake)
                    throw new InvalidOperationException("A trade needs an original effect in a real battle.");
                var identity=OriginalAction;
                if(identity.Length==0&&Moment==CareerMoment.RoundDrawn&&host.cards.Source is NativeCombatCards deck)
                    identity=Battle.InstanceId+"/turn/"+deck.NativeTurnNumber.ToString(CultureInfo.InvariantCulture)+"/drawn";
                if(identity.Length==0)throw new InvalidOperationException("The original action or native round is unavailable.");
                var room=host.network.CurrentMembership;
                var slot=host.IsFieldAuthority?host.FieldSlot(Battle):(host.fieldSlots.TryGetValue(Battle,out var known)?known:null);
                if(slot==null||slot.Room!=room.RoomId||slot.Membership!=room.Generation)
                    throw new InvalidOperationException("The native battle and original wallet owner have not been confirmed.");
                return AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{slot.Nonce,Player.Id,
                    source.Provider.Value,active.Rule.Spec.Career,identity,step}));
            }

            public int RollCheckDie(string step)
            {
                Check();
                string key="native-die/"+TradeIdentity(step);
                if(active.Values.TryGetValue(key,out int prior))return prior;
                var die=executor.CheckDice??throw new InvalidOperationException("The original native check die is unavailable.");
                int outcome=RollFromSource(die,null,executor).Value;
                active.Values.Add(key,outcome);
                Diag.For(host.log, "career.native-die")?.Write(("operation", key), ("player", Player.Id), ("outcome", outcome));
                return outcome;
            }

        }
    }
}
