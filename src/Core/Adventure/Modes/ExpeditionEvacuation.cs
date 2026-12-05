using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private static void ExpeditionPanel(MapSelectUI __instance)
        {
            var h=ActiveExpedition();if(h==null||!h.OwnsView(__instance))return;
            try
            {
                var floor=h.ReadFloor();if(floor==null)return;
                var existing=__instance.transform.Find("AuraExpeditionExit");var button=existing!=null?existing.GetComponent<Button>():MakeButton(__instance.transform,"AuraExpeditionExit");
                var rect=(RectTransform)button.transform;
                rect.anchorMin=rect.anchorMax=new Vector2(1,1);rect.pivot=new Vector2(1,1);rect.sizeDelta=new Vector2(224,42);rect.anchoredPosition=new Vector2(-22,-72);
                button.GetComponentInChildren<TextMeshProUGUI>().text="第 "+floor.Floor+" 层　撤离";
                button.onClick.RemoveAllListeners();
                int originalNode=h.boundMap!.Level;
                button.onClick.AddListener(()=>
                {
                    if(!ReferenceEquals(h,ActiveExpedition())||!h.OwnsView(__instance))return;
                    if(h.World.IsRemote){UIManager.Instance?.ShowTip("由当前房主确认队伍撤离。");return;}
                    try
                    {
                        var currentFloor=h.ReadFloor();
                        if(currentFloor==null||currentFloor.Run!=floor.Run||currentFloor.Floor!=floor.Floor||h.boundMap?.Level!=originalNode)return;
                        long depth=(long)(floor.Floor-1)*6+originalNode;
                        if(depth>int.MaxValue)throw new InvalidOperationException("撤离深度超过原生结算范围。");
                        UIManager.Instance?.ShowModalWindow("主动撤离","队伍将按第 "+floor.Floor+" 层、已完成 "+depth+" 个节点进入成功结算。",()=>
                        {
                            try{h.Evacuate(__instance,floor,originalNode,(int)depth);}catch(Exception ex){h.ExpeditionProblem(ex);}
                        },0f,null,true,true,"撤离","取消",true);
                    }
                    catch(Exception ex){h.ExpeditionProblem(ex);}
                });
            }
            catch(Exception ex){h.ExpeditionProblem(ex);}
        }
        private void Evacuate(MapSelectUI view,ExpeditionFloor original,int level,int depth)
        {
            if(ActiveExpedition()!=this||!NetworkServer.active||World.IsRemote||!OwnsView(view)||boundMap?.Level!=level||
                lifetime?.Adventure==null||World.EncounterBattle.HasValue||FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None)
                throw new InvalidOperationException("原地图已经结束或队伍仍有战斗。");
            var currentFloor=ReadFloor();
            if(currentFloor==null||currentFloor.Save!=original.Save||currentFloor.Mode!=original.Mode||currentFloor.Run!=original.Run||
                currentFloor.Floor!=original.Floor||installedPlan==null)throw new InvalidOperationException("本次撤离确认对应的楼层已改变。");
            var existing=AuthorityFinale();
            if(existing!=null){if(existing.Stage=="Settlement")OpenSettlement(existing);return;}
            var members=World.VerifiedFinaleMembers();
            if(members.Length==0)throw new InvalidOperationException("原生房间成员和已认证的房员尚未一致。");
            if(installedPlan.Expedition?.Choices!=null&&ChoiceBook(currentFloor).Rows.Values.Any(d=>d.Accepted&&members.Any(m=>d.Members.Contains(m)&&!d.Proofs.ContainsKey(m))))
                throw new InvalidOperationException("请等已确认的个人资产到账，再撤离原冒险。");
            var state=new FinalePhase{Run=original.Save,Mode=original.Mode,Ending="Evacuation",Stage="Settlement",Floor=original.Floor,
                Node=level,Depth=depth,Members=members.ToList(),Source=Stamp(installedPlan),
                Operation=AtomicFileStore.Key(original.Save+"\n"+original.Mode+"\nEvacuation")};
            PersistFinale(state);OpenSettlement(state);
        }
    }
}
