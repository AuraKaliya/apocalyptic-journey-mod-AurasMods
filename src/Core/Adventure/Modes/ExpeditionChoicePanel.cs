using System;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class ExpeditionChoicePanel
    {
        private readonly AdventureModeService world;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly Dictionary<string,Action> buttons=new Dictionary<string,Action>(StringComparer.Ordinal);
        private ViewRegistration? overlay;
        private ScopeRef? visible;
        private string order="",target="",message="";
        private int page;
        internal ExpeditionChoicePanel(AdventureModeService world,IViewApi views,IChoiceApi choices)
        {this.world=world;this.views=views;this.choices=choices;}
        internal void Attach()
        {
            RegisterHistory();
            var gui=((IGuiSource)views).Gui;
            NativeModes.RegisterEvacuation(gui);
            var launcher=gui.Register(new GuiMapEntry("ExpeditionChoices","压力与奖励","",20,
                _=>new GuiEntryState("本层压力与个人奖励",world.ExpeditionHost?.LocalChoiceCount??0),GuiArea.MapAction),c=>
                {
                    if(choices.HasPendingInput)return AdventureModeService.No(CoreErrorCode.Conflict,"请先完成当前输入。");
                    if(Current().Length==0)return AdventureModeService.No(CoreErrorCode.StaleRevision,"本层选项已处理。");
                    visible=c.Scope;Notice();return AdventureModeService.Ok();
                },c=>!HasMap&&c.Scope.Equals(world.ActiveScope)&&world.ExpeditionHost?.LocalChoiceCount>0);
            if(!launcher.IsSuccess)throw new InvalidOperationException(launcher.Error.Message);
            var panel=views.RegisterView(new ViewDefinition("ExpeditionDecision","1",ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.17f,.12f,.84f,.88f)),GuiControls.MapTheme,GuiWindowKind.MapWindow,"Close"),Render,(ctx,act)=>
                {
                    if(!visible.Equals(ctx.Scope)||!buttons.TryGetValue(act.Key,out var cb))return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原选择窗口已关闭。");
                    try{cb();}catch(Exception ex){message=ex.GetBaseException().Message;}Notice();return AdventureModeService.Ok();
                });
            if(!panel.IsSuccess)throw new InvalidOperationException(panel.Error.Message);overlay=panel.Value;
        }
        private ExpeditionDecision[] Current()=>world.ExpeditionHost?.LocalExpeditionRows()??Array.Empty<ExpeditionDecision>();
        private static ViewComponent Hidden()=>new ViewComponent("Hidden",ComponentKind.Hidden);
        internal void Notice(){if(overlay!=null)views.Refresh(overlay);}
        internal void Reset(){ResetPanel();visible=null;historyOpen=false;buttons.Clear();order=target=message="";page=0;}
        internal void Result(string original,string detail){if(original==order){message=detail;Notice();}}
        private ViewComponent Render(ViewContext c)
        {
            buttons.Clear();
            if(!visible.Equals(c.Scope)||choices.HasPendingInput)return Hidden();
            ViewComponent Button(string id,string title,Action click,bool enabled=true,GuiActionRole role=GuiActionRole.Standard,bool selected=false)
            {
                if(enabled)buttons[id]=click;
                return role switch
                {
                    GuiActionRole.Primary=>GuiControls.Primary(id,title,enabled),
                    GuiActionRole.Danger=>GuiControls.Danger(id,title,enabled),
                    GuiActionRole.Choice=>GuiControls.Choice(id,title,selected,enabled),
                    _=>GuiControls.Action(id,title,enabled)
                };
            }
            var all=Current();
            var d=all.FirstOrDefault(a=>a.Id==order)??all.FirstOrDefault();
            var headerNodes=new List<ViewComponent>();
            var footerNodes=new List<ViewComponent>{Button("Close","收起",()=>{visible=null;message="";})};
            ViewComponent body;
            if(d==null)
            {
                headerNodes.Add(GuiControls.Heading("Title","压力与个人奖励"));
                if(message.Length!=0)headerNodes.Add(GuiControls.Label("Notice",message));
                body=GuiControls.List("Body",new[]{GuiControls.Label("Empty","本层的在途项目均已处理。")});
            }
            else
            {
                if(order!=d.Id){order=d.Id;target=message="";page=0;}
                string scopeTag=d.Hazard?"队伍":"个人";
                string actorTag=d.Hazard?(world.IsRemote?"房主":"房主 / 本人"):(d.Owner==world.LocalMember?"本人":"所属成员");
                headerNodes.Add(GuiControls.Heading("Title","第 "+d.Floor+" 层 · "+(d.Hazard?"队伍震荡":"个人里程碑")));
                headerNodes.Add(GuiControls.Label("Authority","归属："+scopeTag+"　·　操作方："+actorTag));
                if(message.Length!=0)headerNodes.Add(GuiControls.Label("Notice",message));

                var tabRows=new List<ViewComponent>();
                for(int idx=0;idx<all.Length;idx++)
                {
                    var other=all[idx];
                    string itemScope=other.Hazard?"队伍震荡":"个人里程碑";
                    string itemActor=other.Hazard?(world.IsRemote?"房主":"房主/本人"):(other.Owner==world.LocalMember?"本人":"成员");
                    string itemStatus=other.Accepted?"已受理":other.AwaitingPackOffer?"核对卡包":other.Picks.Count+"/"+other.Required;
                    tabRows.Add(Button("Tab/"+idx,"第 "+other.Floor+" 层 · "+itemScope+" · "+itemActor+"（"+itemStatus+"）",
                        ()=>{order=other.Id;target=message="";page=0;},role:GuiActionRole.Choice,selected:other.Id==d.Id));
                }
                var leftPane=new ViewComponent("DecisionsPane",ComponentKind.Column,children:new[]{
                    GuiControls.Section("DecisionsTitle","本层项目（"+all.Length+"）"),
                    GuiControls.List("DecisionsList",tabRows)});

                var detailRows=new List<ViewComponent>();
                bool mayPick=!d.Accepted&&(d.Hazard?!world.IsRemote:d.Owner==world.LocalMember);
                if(d.Accepted)
                {
                    detailRows.Add(GuiControls.Label("Accepted","已受理　"+string.Join("、",d.Picks.Select(id=>d.Pool.Single(o=>o.Id==id).Title))+"　正在发放。"));
                }
                else if(d.AwaitingPackOffer)
                {
                    detailRows.Add(GuiControls.Label("AwaitingPack","正在核对本人启用的卡包。"));
                }
                else
                {
                    detailRows.Add(GuiControls.Label("Progress",(mayPick?"已选 ":"等待房主选择　")+d.Picks.Count+" / "+d.Required));
                    if(!d.Hazard&&RoleTable.Instance==null)
                        detailRows.Add(GuiControls.Label("RoleMissing","原生角色资料尚未就绪，暂无法核对目标可用性。"));
                    for(int i=0;i<d.Offers.Length;i++)
                    {
                        int at=i;string option=d.Offers[i];var item=d.Pool.Single(p=>p.Id==option);
                        bool picked=d.Picks.Contains(option);
                        bool unavailable=!d.Hazard&&RoleTable.Instance!=null&&!ExpeditionGrant.Available(item,RoleTable.Instance,true);
                        string title=item.Title+(unavailable?"（当前没有可用目标）":"");
                        var pickButton=Button("Pick/"+i,title,()=>{Submit(d,"pick",at,"");page=0;target="";},
                            enabled:mayPick&&(picked||!unavailable),role:GuiActionRole.Choice,selected:picked);
                        var refreshButton=Button("Refresh/"+i,d.Refreshed[i]?"已刷新":"刷新（剩余 1 次）",
                            ()=>{Submit(d,"refresh",at,"");target="";},enabled:mayPick&&!d.Refreshed[i]);
                        detailRows.Add(GuiControls.Row("OfferRow/"+i,pickButton,refreshButton));
                    }
                    bool canConfirm=false;
                    if(mayPick&&d.Picks.Count==d.Required)
                    {
                        // Only one personal milestone can have a secondary target. Party hazards can have several picks.
                        var choice=!d.Hazard&&d.Picks.Count==1?d.Pool.FirstOrDefault(p=>p.Id==d.Picks[0]):null;
                        bool needsTarget=choice!=null&&choice.Terms.Any(s=>s.Kind is Aura.Core.Api.Adventure.Modes.ExpeditionEffect.ChooseRelic or Aura.Core.Api.Adventure.Modes.ExpeditionEffect.RemoveCardTag or Aura.Core.Api.Adventure.Modes.ExpeditionEffect.EnchantCard);
                        bool pickAvailable=d.Hazard||choice!=null&&RoleTable.Instance!=null&&ExpeditionGrant.Available(choice,RoleTable.Instance,true);
                        if(!pickAvailable)
                            detailRows.Add(GuiControls.Label("InvalidPick","当前所选项目已失去可用条件，请改选或刷新候选。"));
                        var targets=choice==null||RoleTable.Instance==null?Array.Empty<(string Id,string Name,string Definition)>():ExpeditionGrant.Targets(choice,RoleTable.Instance,true).ToArray();
                        if(needsTarget&&RoleTable.Instance==null)
                            detailRows.Add(GuiControls.Label("TargetMissingRole","原生角色资料缺失，暂无法选择目标。"));
                        else if(needsTarget&&targets.Length==0)
                            detailRows.Add(GuiControls.Label("TargetEmpty","当前没有可用目标，请改选或刷新候选。"));
                        else if(targets.Length>0)
                        {
                            detailRows.Add(GuiControls.Section("TargetHeader","二级目标选择"+(targets.Any(t=>t.Id==target)?"（已选）":"（请选择一项）")));
                            page=Math.Min(page,(targets.Length-1)/8);
                            int tIndex=0;
                            foreach(var item in targets.Skip(page*8).Take(8))
                            {
                                var pick=Button("Target/"+(tIndex++),item.Name,()=>target=item.Id,role:GuiActionRole.Choice,selected:target==item.Id);
                                var type=choice!.Terms.Any(t=>t.Kind==Api.Adventure.Modes.ExpeditionEffect.ChooseRelic)?Api.Content.ContentKind.Relic:Api.Content.ContentKind.Card;
                                detailRows.Add(string.IsNullOrWhiteSpace(item.Definition)?pick:pick.WithArtwork(new SelectionArtwork(type,item.Definition)));
                            }
                            if(targets.Length>8)
                                detailRows.Add(GuiControls.Row("TargetPages",
                                    Button("Prev","上一页",()=>page--,enabled:page>0),
                                    GuiControls.Label("TargetPageInfo",(page+1)+" / "+((targets.Length-1)/8+1)),
                                    Button("Next","下一页",()=>page++,enabled:(page+1)*8<targets.Length)));
                        }
                        canConfirm=pickAvailable&&(!needsTarget?targets.Length==0||targets.Any(t=>t.Id==target):RoleTable.Instance!=null&&targets.Any(t=>t.Id==target));
                    }
                    if(mayPick&&RoleTable.Instance is {} recipient&&ExpeditionGrant.Identified(recipient)&&
                        d.CanSkip(id=>ExpeditionGrant.Available(d.Pool.Single(item=>item.Id==id),recipient,true)))
                        footerNodes.Add(Button("Skip","无奖励退出",()=>Submit(d,"skip",0,""),role:GuiActionRole.Danger));
                    else footerNodes.Add(Button("Confirm",mayPick?"确认本次选择":"等待房主选择",()=>Submit(d,"confirm",-1,target),
                        enabled:canConfirm,role:GuiActionRole.Primary));
                }
                var rightPane=new ViewComponent("DetailPane",ComponentKind.Column,children:new[]{
                    GuiControls.Section("DetailTitle",d.Hazard?"队伍震荡（"+scopeTag+" · "+actorTag+"）":"个人里程碑（"+scopeTag+" · "+actorTag+"）"),
                    GuiControls.List("DetailList",detailRows)});
                body=GuiControls.SplitColumns("Split",leftPane,rightPane);
            }
            var header=new ViewComponent("Header",ComponentKind.Column,children:headerNodes);
            var footer=GuiControls.Row("Footer",footerNodes.ToArray());
            return GuiControls.Workspace("Expedition",header,body,footer);
        }
        private void Submit(ExpeditionDecision d,string action,int slot,string targetId)
        {
            var r=world.ChooseExpedition(d,action,slot,targetId);
            message=r.IsSuccess?(world.IsRemote?"已发给房主，等待本次原单状态。":""):r.Error.Message;
        }
    }
}
