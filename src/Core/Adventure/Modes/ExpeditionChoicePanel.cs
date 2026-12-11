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
                },c=>c.Scope.Equals(world.ActiveScope)&&world.ExpeditionHost?.LocalChoiceCount>0);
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
        internal void Reset(){visible=null;historyOpen=false;buttons.Clear();order=target=message="";page=0;}
        internal void Result(string original,string detail){if(original==order){message=detail;Notice();}}
        private ViewComponent Render(ViewContext c)
        {
            buttons.Clear();
            if(!visible.Equals(c.Scope)||choices.HasPendingInput)return Hidden();
            var all=Current();var rows=new List<ViewComponent>();
            void Label(string t)=>rows.Add(new ViewComponent("L"+rows.Count,ComponentKind.Text,t));
            void Button(string id,string title,Action click){buttons[id]=click;rows.Add(new ViewComponent(id,ComponentKind.Button,title));}
            var d=all.FirstOrDefault(a=>a.Id==order)??all.FirstOrDefault();
            if(d==null)Label("本层的在途项目均已处理。");
            else
            {
                if(order!=d.Id){order=d.Id;target=message="";page=0;}
                foreach(var other in all.Where(x=>x.Id!=d.Id))
                    Button("Tab"+rows.Count,(other.Hazard?"队伍震荡":"个人里程碑")+" · 第"+other.Floor+"层",()=>{order=other.Id;target=message="";page=0;});
                Label(d.Hazard?"第 "+d.Floor+" 层 · 队伍震荡":"第 "+d.Floor+" 层 · "+d.Owner+" 的个人里程碑");
                bool mayPick=!d.Accepted&&(d.Hazard?!world.IsRemote:d.Owner==world.LocalMember);
                if(d.Accepted)Label("已受理　"+string.Join("、",d.Picks.Select(id=>d.Pool.Single(o=>o.Id==id).Title))+"　正在核对原角色与原物。");
                else if(d.AwaitingPackOffer)Label("正在核对本人启用的卡包。");
                else
                {
                    Label((mayPick?"已选 ":"等待房主选择　")+d.Picks.Count+" / "+d.Required);
                    for(int i=0;i<d.Offers.Length;i++)
                    {
                        int at=i;string option=d.Offers[i];var item=d.Pool.Single(p=>p.Id==option);
                        string title=(d.Picks.Contains(option)?"✓ ":"")+item.Title;
                        if(!mayPick){Label(title);continue;}
                        if(!d.Hazard&&RoleTable.Instance!=null&&!ExpeditionGrant.Available(item,RoleTable.Instance,true))Label(title+"　当前没有可用目标");
                        else Button("Pick"+i,title,()=>{Submit(d,"pick",at,"");page=0;target="";});
                        if(!d.Refreshed[i])Button("Refresh"+i,"刷新这一项（剩余 1 次）",()=>{Submit(d,"refresh",at,"");target="";});
                    }
                    if(mayPick&&d.Picks.Count==d.Required)
                    {
                        var choice=d.Pool.SingleOrDefault(p=>!d.Hazard&&d.Picks.Contains(p.Id));
                        var targets=choice==null||RoleTable.Instance==null?Array.Empty<(string Id,string Name)>():ExpeditionGrant.Targets(choice,RoleTable.Instance,true).ToArray();
                        if(targets.Length>0)
                        {
                            page=Math.Min(page,(targets.Length-1)/8);
                            foreach(var item in targets.Skip(page*8).Take(8))
                                Button("Target"+rows.Count,(target==item.Id?"✓ ":"")+item.Name,()=>target=item.Id);
                            if(page>0)Button("Prev","上一页",()=>page--);
                            if((page+1)*8<targets.Length)Button("Next","下一页",()=>page++);
                        }
                        if(targets.Length==0||targets.Any(t=>t.Id==target))Button("Confirm","确认本次选择",()=>Submit(d,"confirm",-1,target));
                    }
                }
            }
            if(message.Length!=0)Label(message);
            Button("Close","收起",()=>{visible=null;message="";});
            return new ViewComponent("Contents",ComponentKind.Scroll,children:rows);
        }
        private void Submit(ExpeditionDecision d,string action,int slot,string targetId)
        {
            var r=world.ChooseExpedition(d,action,slot,targetId);
            message=r.IsSuccess?(world.IsRemote?"已发给房主，等待本次原单状态。":""):r.Error.Message;
        }
    }
}
