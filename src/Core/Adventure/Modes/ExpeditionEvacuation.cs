using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Mirror;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        internal static void RegisterEvacuation(IGuiApi gui)
        {
            var result=gui.Register(new GuiMapEntry("ExpeditionExit","撤离","",30,ctx=>
            {
                var h=ActiveExpedition();var floor=h?.ReadFloor();
                if(h==null||floor==null)return new GuiEntryState(disabledReason:"当前楼层已改变。");
                var queue=h.World.IsRemote?h.remoteProgress.Deferred:h.ChoiceBook(floor).DeferredFor(h.World.LocalMember);
                return new GuiEntryState("第 "+floor.Floor+" 层　"+(queue.Length>0?"待领赠牌 "+queue.Length+" 张":h.World.IsRemote?"查看撤离条件 · 由房主确认":"撤离"),
                    icon:h.installedPlan!.Spec.EvacuationIcon);
            }),ctx=>{
                var h=ActiveExpedition();var ui=UIManager.Instance;var view=ui?.GetUI<MapSelectUI>("MapSelectUI");
                var floor=h?.ReadFloor();
                if(h==null||ui==null||view==null||floor==null||!h.World.ActiveScope.Equals(ctx.Scope)||!h.OwnsView(view))
                    return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原地图已经改变。");
                int level=h.boundMap!.Level;
                long depth=(long)(floor.Floor-1)*6+level;
                if(depth<0||depth>int.MaxValue)return AdventureModeService.No(CoreErrorCode.InvalidInput,"撤离深度超出原生结算范围。");
                string summary="第 "+floor.Floor+" 层，本层已完成 "+level+" 个节点，累计深度 "+depth+"。";
                h.RefreshExpeditionPanel();
                if(!h.World.CanTravelOpening(true,out _)||h.NeedsDecisions())
                {
                    if(h.World.expeditionChoices?.Resume()!=true)ui.ShowTip("请先完成首图整备、队伍震荡和个人里程碑。");
                    return AdventureModeService.Ok();
                }
                if(h.World.IsRemote)
                {
                    if(h.ShowDeferredConsent(floor))return AdventureModeService.Ok();
                    if(h.World.expeditionChoices?.Departure(()=>{})==true)return AdventureModeService.Ok();
                    ui.ShowTip(summary+" 仅房主可以确认队伍撤离。");
                    return AdventureModeService.Ok();
                }
                var members=h.World.VerifiedFinaleMembers().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                var cards=h.ChoiceBook(floor).Deferred;
                string release=h.DeferredExitKey(floor,cards);
                void Confirm()
                {
                    try
                    {
                        if(!h.World.ActiveScope.Equals(ctx.Scope)||!members.SequenceEqual(h.World.VerifiedFinaleMembers().OrderBy(x=>x,StringComparer.Ordinal)))
                            throw new InvalidOperationException("队伍或冒险已改变，请重新确认撤离。");
                        h.Evacuate(view,floor,level,(int)depth,release);
                    }
                    catch(Exception ex){h.ExpeditionProblem(ex);}
                }
                if(!h.MayLeaveDeferred(floor,members))
                    ui.ShowTip("在场队友还有待领赠牌。请队友腾出空位，或在撤离入口确认本局不再领取。");
                else if(cards?.Count>0)
                    ui.ShowModalWindow("仍有待领赠牌",summary+" 队伍还有 "+cards.Count+" 张待领赠牌，其中本人 "+
                        cards.Count(c=>c.Member==h.World.LocalMember)+" 张。可取消并腾出空位自动补领。撤离后本局结束，待领牌只保留撤离记录。",Confirm,0f,null,true,true,"确认撤离","取消",true);
                else if(h.World.expeditionChoices?.Departure(Confirm)!=true)
                    ui.ShowModalWindow("主动撤离",summary+" 确认后全队将进入成功结算。",Confirm,0f,null,true,true,"撤离","取消",true);
                return AdventureModeService.Ok();
            },ctx=>ActiveExpedition() is {} h&&h.World.ActiveScope.Equals(ctx.Scope)&&h.ReadFloor()!=null);
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
        }
        private void Evacuate(MapSelectUI view,ExpeditionFloor original,int level,int depth,string release)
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
            if(DeferredExitKey(currentFloor,ChoiceBook(currentFloor).Deferred)!=release||!MayLeaveDeferred(currentFloor,members))
                throw new InvalidOperationException("待领赠牌或队友的撤离确认已改变，请重新确认。");
            if(!World.CanTravelOpening(true,out _)||NeedsDecisions())
                throw new InvalidOperationException("请先完成首图整备、队伍震荡与个人里程碑，并等全队实收确认。");
            var state=new FinalePhase{Run=original.Save,Mode=original.Mode,Ending="Evacuation",Stage="Settlement",Floor=original.Floor,
                Node=level,Depth=depth,Members=members.ToList(),Source=Stamp(installedPlan),
                Operation=AtomicFileStore.Key(original.Save+"\n"+original.Mode+"\nEvacuation")};
            PersistFinale(state);OpenSettlement(state);
        }
    }
}
