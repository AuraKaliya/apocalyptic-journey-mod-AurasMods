#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class EndlessAbyssPreview
    {
        [Serializable] sealed class Boon { public string name,effect,scope,hint,sprite; }
        const int Gift=0,Visitor=1,Purify=2,Etch=3;
        readonly int[] rewards=new int[3];
        readonly bool[] used=new bool[3];
        readonly RectTransform[] offers=new RectTransform[3];
        int chosenSlot,lastOffer;
        int rewardKind=>chosenSlot>=0?rewards[chosenSlot]:-1;
        bool Empty=>current==View.Unavailable;
        bool AwaitingList=>current==View.Pending;
        bool Available(int kind)=>!Empty&&(!AwaitingList||kind!=Visitor);
        int Replacement=>Enumerable.Range(0,4).Where(n=>!rewards.Contains(n)&&Available(n)).DefaultIfEmpty(-1).First();
        void ResetRewards()
        {
            for(int i=0;i<3;i++){rewards[i]=i;used[i]=false;}
            chosenSlot=current switch {
                View.Milestone or View.Relic or View.RelicInfo=>Gift,
                View.Visitor=>Visitor,View.Purify or View.CardInfo or View.Invalidated or View.Etching or View.EtchingOffer=>2,_=>-1
            };
            if(current is View.Etching or View.EtchingOffer){rewards[2]=Etch;used[2]=true;}
            if(current==View.Pending)
            {
                rewards[1]=Etch;
                chosenSlot=-1;
            }
            lastOffer=Math.Max(0,chosenSlot);
            ResetTargets();
        }
        void ConnectRewards()
        {
            for(int i=0;i<3;i++)
            {
                int j=i;
                var slot=offers[i]=At(milestone,"Slot"+i);
                Click(slot,"Choose",()=>{
                    if(!Available(rewards[j]))return;
                    lastOffer=j;chosenSlot=chosenSlot==j?-1:j;
                    returnFocus=At(slot,"Choose");PaintRewards();
                });
                Click(slot,"Refresh",()=>{
                    int next=Replacement;
                    if(used[j]||next<0)return;
                    lastOffer=j;used[j]=true;rewards[j]=next;
                    if(chosenSlot==j)chosenSlot=-1;
                    PaintRewards();Focus(At(slot,"Choose"));
                });
                var button=At(slot,"Choose").GetComponent<Button>();
                var colors=button.colors;colors.disabledColor=new Color(.48f,.48f,.48f,.8f);button.colors=colors;
                Observe(At(slot,"Choose"));
                Observe(At(slot,"Refresh"));
            }
            Click(milestone,"Confirm",()=>{
                if(Empty){FinishStep();return;}
                if(rewardKind<0||!Available(rewardKind))return;
                if(rewardKind==Visitor)
                {
                    VisitorResult(current==View.Visitor);
                    return;
                }
                PickTarget(false);
            });
        }
        void VisitorResult(bool reserve)
        {
            string area=reserve?"备用区":"主牌组";
            ShowProgress("已领取异界来客","「命星」已加入"+area+"，附带焚毁。",
                "本次赠牌不会改变【更多的次元】的启用设置。","Visitor","",()=>FinishStep(),"返回地图");
        }
        void EnterRewards()
        {
            PaintRewards();
            Enter(Step.Milestone,Empty?At(stage,"Header/Fold"):At(offers[lastOffer],"Choose"),
                "深渊里程碑","第 "+floor+" 层　·　从三项奖励中为自己选择一项");
            if(current is View.Relic or View.RelicInfo or View.Purify or View.Etching or View.Invalidated or View.CardInfo)
                PickTarget(true);
        }
        void PaintRewards()
        {
            bool replace=Replacement>=0;
            for(int i=0;i<3;i++)
            {
                var p=offers[i];int k=rewards[i];
                var reward=data.boons[k];
                bool available=Available(k),selected=i==chosenSlot;
                Show(p,"Art",ArtAt(reward.sprite)).color=available?Color.white:Hue("898895");
                Write(p,"Name",reward.name);
                Write(p,"Effect",reward.effect);
                Write(p,"Scope",reward.scope);
                string reason=k switch {Gift=>"没有可领取的遗物",Visitor=>"主牌组和备用区均已满",Purify=>"主牌组没有焚毁牌",_=>"主牌组没有未附魔牌"};
                Write(p,"Hint",available?reward.hint:reason,available?Hue("D4D3DE"):Red);
                Active(p,"Selected",selected);Active(p,"Halo",selected);
                SetEnabled(p,"Choose",available);
                Show(p,"Refresh/Face",ArtAt(used[i]?"Spent":"Refresh"));
                Active(p,"Refresh/Label",!used[i]);Active(p,"Refresh/Count",!used[i]);
                Active(p,"Refresh/Spent",used[i]);
                SetEnabled(p,"Refresh",!used[i]&&replace);
            }
            Write(milestone,"Selection",Empty?"所有奖励均不可用":chosenSlot<0?"尚未选择":"已选「"+data.boons[rewardKind].name+"」");
            Write(milestone,"Confirm/Label",Empty?"无奖励退出":rewardKind switch {
                Gift=>"选择遗物",Visitor=>"确认领取",Purify or Etch=>"选择卡牌",_=>"确认选择"
            });
            SetEnabled(milestone,"Confirm",Empty||chosenSlot>=0);
            string hint=Empty?"没有可替换的奖励。退出后，本层不再领取。":
                AwaitingList?"尚未收到次元牌名单，暂时无法刷新。刷新次数已保留。":
                current==View.Visitor&&rewardKind==Visitor?"主牌组已满，新牌将进入备用区并附带焚毁。":"每个位置可免费刷新一次，只替换该位置的奖励。";
            Write(milestone,"Explanation",hint,Empty?Red:Ivory);
        }
        void BackToRewards()
        {
            lastOffer=chosenSlot;
            PaintRewards();
            Enter(Step.Milestone,At(offers[lastOffer],"Choose"),"深渊里程碑","第 "+floor+" 层　·　从三项奖励中为自己选择一项");
        }
    }
}
#endif
