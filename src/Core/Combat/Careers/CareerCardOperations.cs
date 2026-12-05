using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed partial class Turn : ICareerCardOperations
        {
            public bool DiscardHandCard(string instance)
            {
                Check();if(ActorFrame!=null)return ActorFrame.Move(instance,false);
                var card=Cards().FirstOrDefault(c=>c.Zone==CardZone.Hand&&c.InstanceId==instance);
                if(card==null||host.cards.Source==null)return false;
                var control=FightUI.cardItemList.FirstOrDefault(c=>c!=null&&host.cards.GetBattleCardId(c)==instance);
                if(control==null)return false;
                control.ThrowCard();
                return Cards().Any(c=>c.InstanceId==instance&&c.Zone==CardZone.Discard);
            }
            public IReadOnlyDictionary<string,int> GetUnitBuffs(string unit,CareerBuffPolarity polarity=CareerBuffPolarity.Any)
            {
                var levels=new Dictionary<string,int>(StringComparer.Ordinal);
                var owner=OriginalUnit(unit);
                if(owner!=null)CheckActorResults(new[]{owner});
                if(owner!=null)
                    foreach(var buff in owner.GetBuffs())
                    {
                        var data=buff?.buffConfig;
                        if(data!=null&&data.Level>0&&Matches(data,polarity))levels[data.BuffId]=data.Level;
                    }
                return new ReadOnlyDictionary<string,int>(levels);
            }
            private bool WithUnit(string id,Action effect)
            {
                Check();var unit=OriginalUnit(id);if(unit==null)return false;
                var original=executor.Object.ToArray();var previous=executor.status;
                try{executor.SetStatus(new[]{unit});executor.status=null;effect();return true;}
                finally{executor.Object.Clear();executor.Object.AddRange(original);executor.status=previous;}
            }
            public bool ChangeUnitBuff(string unit,string definition,int amount)=>
                amount!=0&&WithUnit(unit,()=>executor.AddBuff(definition,N(amount)));
            public bool RemoveUnitBuff(string unit,string definition)=>
                RemoveUnitBuffStacks(unit,definition)>0&&GetStacks(unit,definition)==0;
            public int RemoveUnitBuffStacks(string unit,string definition)
            {
                Check();
                int before=GetStacks(unit,definition);
                if(before==0||!WithUnit(unit,()=>executor.RemoveBuff(definition)))return 0;
                return Math.Max(0,before-GetStacks(unit,definition));
            }
            public void SetShieldDisplay(int amount){CheckRead();executor.AddDescription("1","Defence",N(amount));}
        }
    }
}
