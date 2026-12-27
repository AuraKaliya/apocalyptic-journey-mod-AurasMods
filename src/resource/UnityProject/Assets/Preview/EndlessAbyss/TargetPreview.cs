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
        const int TargetsPerPage=5;
        int tier,pageIndex;
        bool moved;
        object selectedTarget;
        object[] targets;
        CanvasGroup[] behindDetail;
        void ResetTargets()
        {
            moved=false;targets=Array.Empty<object>();selectedTarget=null;tier=1;pageIndex=0;
            if(behindDetail!=null)foreach(var group in behindDetail)group.interactable=true;
        }
        void ConnectTargets()
        {
            behindDetail=new[]{opening,picker,At(stage,"Header")}.Select(p=>p.gameObject.AddComponent<CanvasGroup>()).ToArray();
            var page=At(picker,"Page");
            for(int i=1;i<=3;i++)
            {
                int n=i;
                Click(page,"Tiers/Tier"+i,()=>{
                    tier=n;pageIndex=0;selectedTarget=null;
                    PaintTargets();Focus(At(page,"Tiers/Tier"+n));
                });
            }
            PageActions(page,delta=>{
                pageIndex+=delta;selectedTarget=null;PaintTargets();Focus(At(page,"Slot0/Choose"));
            });
            for(int i=0;i<TargetsPerPage;i++)
            {
                int j=i;
                var slot=At(page,"Slot"+i);
                Observe(At(slot,"Choose"));Observe(At(slot,"Inspect"));
                Click(slot,"Choose",()=>{
                    selectedTarget=targets[pageIndex*TargetsPerPage+j];
                    returnFocus=At(slot,"Choose");PaintTargets();
                });
                Click(slot,"Inspect",()=>ShowTargetDetail(j));
            }
            Click(picker,"Confirm",ConfirmTarget);
        }
        bool InMainDeck(Instance copy)=>!copy.reserve&&(!moved||copy!=data.deck[1]);
        // The displayed order follows the whole remaining main deck. Eligibility and selection use references.
        int PositionOf(Instance copy)=>data.deck.TakeWhile(c=>c!=copy).Count(InMainDeck)+1;
        bool Eligible(Instance copy)=>InMainDeck(copy)&&
            (rewardKind==Purify?copy.burn:string.IsNullOrEmpty(copy.seal));
        void PickTarget(bool example)
        {
            tier=example&&current==View.RelicInfo?2:1;
            pageIndex=0;selectedTarget=null;
            if(example)selectedTarget=rewardKind==Gift?data.relics.First(r=>r.tier==tier):data.deck[1];
            PaintTargets();
            int active=Math.Max(0,Array.IndexOf(targets,selectedTarget));
            string scope=rewardKind switch {
                Gift=>"从本人已解锁的 1 至 3 阶遗物中选择一件",
                Purify=>"选择主牌组中带焚毁的牌　·　只移除这张牌的焚毁",
                _=>"选择主牌组中未附魔的牌　·　为这张牌附加绝灭火漆"
            };
            Enter(Step.Target,At(picker,"Page/Slot"+active+"/Choose"),data.boons[rewardKind].name,scope);
            if(example&&current is View.CardInfo or View.RelicInfo)ShowTargetDetail(active);
            if(example&&current==View.Invalidated)ConfirmTarget();
        }
        string Identity(Instance copy)
        {
            var card=FindCard(copy.key);
            string where="主牌组第 "+PositionOf(copy)+" 张";
            return where+"「"+card.name+"」";
        }
        static string Enchantment(Instance copy)=>string.IsNullOrEmpty(copy.seal)?"未附魔":copy.seal+"火漆";
        void PaintTargets()
        {
            var page=At(picker,"Page");bool gift=rewardKind==Gift;
            targets=gift?data.relics.Where(r=>r.tier==tier).Cast<object>().ToArray():data.deck.Where(Eligible).Cast<object>().ToArray();
            int pages=Math.Max(1,(targets.Length+TargetsPerPage-1)/TargetsPerPage);
            pageIndex=Math.Min(pageIndex,pages-1);
            Pager(page,pageIndex,pages);
            Active(page,"Deck",!gift);Active(page,"Tiers",gift);
            for(int i=1;i<=3;i++)Active(page,"Tiers/Tier"+i+"/Chosen",tier==i);
            Write(page,"Available",gift?"本阶可选 "+targets.Length+" 件":"可选 "+targets.Length+" 张　·　不含备用区");
            int offset=pageIndex*TargetsPerPage;
            for(int i=0;i<TargetsPerPage;i++)
            {
                var slot=At(page,"Slot"+i);
                int count=Math.Min(TargetsPerPage,targets.Length-offset);
                slot.anchoredPosition=new Vector2(57+i*258+(TargetsPerPage-count)*129,-97);
                slot.gameObject.SetActive(i+offset<targets.Length);
                if(!slot.gameObject.activeSelf)continue;
                var button=At(slot,"Choose");
                Active(button,"Card",!gift);Active(button,"Relic",gift);Active(button,"Etching",!gift);
                object target=targets[i+offset];
                Active(button,"Selected",target==selectedTarget);
                if(target is Relic r)
                {
                    Show(button,"Relic/Art",LocalArt(r.icon,"RelicGift"));
                    Write(button,"Relic/Name",r.name);Write(button,"Relic/Effect",r.text);
                }
                else if(target is Instance copy)
                {
                    DrawCard(At(button,"Card"),FindCard(copy.key),copy);
                    Write(button,"Etching","第 "+PositionOf(copy)+" 张　·　"+Enchantment(copy));
                }
            }
            string name=selectedTarget switch {
                Relic r=>r.tier+" 阶「"+r.name+"」",Instance copy=>Identity(copy),_=>""
            };
            Write(picker,"Selection",name==""?(gift?"请选择一件遗物":"请选择一张牌"):"已选　"+name);
            Write(picker,"Confirm/Label",rewardKind switch {Gift=>"确认领取",Purify=>"确认净化",_=>"确认铭刻"});
            SetEnabled(picker,"Confirm",selectedTarget!=null);
            bool lost=moved&&selectedTarget==null&&rewardKind==Purify;
            Write(picker,"Hint",lost?"原先选择的圣疗术已移出主牌组，请重新选择。领取机会已保留。":rewardKind switch {
                Gift=>"只能领取一件遗物，返回可更换本层奖励。",
                Purify=>"同名牌分别选择，其他标签与已有附魔均保留。",
                _=>"绝灭使这张牌的打出次数 +5，使用后彻底销毁。"
            },lost||rewardKind==Etch?Red:Ivory);
        }
        void ConfirmTarget()
        {
            if(selectedTarget==null)return;
            if(current==View.Invalidated&&!moved&&selectedTarget==data.deck[1])moved=true;
            if(selectedTarget is Instance copy&&!Eligible(copy))
            {
                selectedTarget=null;PaintTargets();Focus(At(stage,"Header/Back"));return;
            }
            string result=selectedTarget is Relic relic?"获得 "+relic.tier+" 阶遗物「"+relic.name+"」":
                Identity((Instance)selectedTarget)+(rewardKind==Purify?"已移除焚毁。":"已附加绝灭火漆。");
            ShowProgress("里程碑已领取",result,"本层的个人奖励已领取。",data.boons[rewardKind].sprite,"",()=>FinishStep(),"返回地图");
        }
        void ShowTargetDetail(int i)
        {
            var target=targets[pageIndex*TargetsPerPage+i];
            var from=At(picker,"Page/Slot"+i+"/Inspect");
            if(target is Relic r)Inspect(from,null,null,r,"领取后获得这件遗物");
            else
            {
                var copy=(Instance)target;
                Inspect(from,FindCard(copy.key),copy,null,Identity(copy)+"　·　"+Enchantment(copy));
            }
        }
        void Inspect(Transform source,Card card,Instance copy,Relic relic,string note)
        {
            detailSource=source;
            foreach(var group in behindDetail)group.interactable=false;
            Active(stage,"Detail",true);
            Active(detail,"Card",card!=null);Active(detail,"Orbit",relic!=null);Active(detail,"Art",relic!=null);
            if(card!=null)
            {
                DrawCard(At(detail,"Card"),card,copy);
                Write(detail,"Name",card.name);
                Write(detail,"Property",card.cost+" 费　·　"+Tags(card,copy));
                Write(detail,"Effect",string.IsNullOrEmpty(card.detail)?card.text:card.detail);
            }
            else
            {
                Show(detail,"Art",LocalArt(relic.icon,"RelicGift"));
                Write(detail,"Name",relic.name);
                Write(detail,"Property",relic.tier+" 阶遗物");
                Write(detail,"Effect",relic.text.Replace("\n",""));
            }
            Write(detail,"Note",note);
            Focus(At(detail,"Back"));
        }
        void CloseDetail()
        {
            Active(stage,"Detail",false);
            foreach(var group in behindDetail)group.interactable=true;
            Focus(detailSource);detailSource=null;
        }
    }
}
#endif
