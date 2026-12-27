using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Witch;

namespace Aura.Core.Adventure.Modes;

// Only a player's explicit collapse suppresses an outstanding decision. A temporary
// map, opening sync or covered native view must not acknowledge it on their behalf.
internal sealed class ExpeditionWindow
{
    private string? collapsed;
    private Action? departure;
    internal bool Departing=>departure!=null;
    internal bool Expanded {get;private set;}
    internal void Reset(){collapsed=null;departure=null;Expanded=false;}
    internal void Resume(){collapsed=null;Expanded=true;}
    internal void BeginDeparture(Action confirm){departure=confirm;Resume();}
    internal Action? Collapse(string decision)
    {
        var callback=departure;
        departure=null;collapsed=decision;Expanded=false;
        return callback;
    }
    internal void Present(ExpeditionPage page,string? decision)
    {
        if(page!=ExpeditionPage.Departure)departure=null;
        if(page is ExpeditionPage.Opening or ExpeditionPage.Map)Expanded=false;
        else if(page is ExpeditionPage.Shock or ExpeditionPage.Milestone)
            Expanded=decision!=null&&decision!=collapsed;
    }
}

internal sealed partial class ExpeditionChoicePanel
{
    private sealed class Binding
    {
        internal readonly IViewApi Host;
        internal readonly IExpeditionPanel Editor;
        internal ViewRegistration? Map,Window;
        internal bool Failed;
        internal Binding(IViewApi host,IExpeditionPanel editor){Host=host;Editor=editor;}
        internal void Refresh()
        {
            if(Map!=null)Host.Refresh(Map);
            if(Window!=null)Host.Refresh(Window);
        }
    }
    private readonly Dictionary<string,Binding> panels=new(StringComparer.Ordinal);
    private Binding? active;
    private ExpeditionPanelState? screen;
    private ExpeditionDecision? boundDecision;
    private string stamp="";
    private readonly ExpeditionWindow window=new();
    internal bool HasMap=>active is {Failed:false};
    internal static ViewDefinition PanelDefinition(string local,bool map)=>
        new((map?"Journey.":"Expedition.")+local,"1",ScopeKind.Adventure,
            new MountSpec(map?ViewSurface.Map:ViewSurface.Overlay,new ViewRect(0,0,1,1)),GuiControls.MapTheme,
            map?GuiWindowKind.Native:GuiWindowKind.MapWindow,map?null:"Close");
    internal Result<Unit> Register(SessionAccess actor,IViewApi host,string mode,string local,IExpeditionPanel editor)
    {
        if(panels.TryGetValue(mode,out var existing))return existing.Editor==editor?AdventureModeService.Ok():
            AdventureModeService.No(CoreErrorCode.Conflict,"此模式已登记地图界面。");
        var binding=new Binding(host,editor);
        foreach(bool map in new[]{true,false})
        {
            var view=host.RegisterView(PanelDefinition(local,map),ctx=>{
                if(active!=binding||binding.Failed||screen==null||!world.ActiveScope.Equals(ctx.Scope)||
                    !map&&!window.Expanded)return Hidden();
                var model=map?editor.RenderMap(screen):editor.Render(screen);
                model.ReplacesMapTitle=map;
                model.PanelUnavailable=()=>{
                    if(active!=binding||!world.ActiveScope.Equals(ctx.Scope))return;
                    binding.Failed=true;window.Reset();binding.Refresh();
                };
                return model;
            },(ctx,input)=>{
                if(active!=binding||binding.Failed||screen==null||!world.ActiveScope.Equals(ctx.Scope)||
                    choices.HasPendingInput||!map&&!window.Expanded)
                    return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原地图窗口已关闭。");
                if(map)Resume();else Handle(editor.Input(input));
                return AdventureModeService.Ok();
            });
            if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);
            if(map)binding.Map=view.Value;else binding.Window=view.Value;
        }
        panels.Add(mode,binding);
        actor.OnClose(()=>{panels.Remove(mode);if(active==binding)ResetPanel();});
        return AdventureModeService.Ok();
    }
    private void ResetPanel()
    {
        var previous=active;
        active=null;screen=null;boundDecision=null;window.Reset();stamp="";
        if(previous!=null)previous.Failed=false;
        previous?.Editor.Reset();previous?.Refresh();
    }
    internal bool Resume()
    {
        if(!HasMap||screen==null||choices.HasPendingInput)return false;
        if(world.LocalPreparationPending(world.ActiveScope)){world.OpenPreparationPanel();return true;}
        if(screen.Page==ExpeditionPage.Map)return false;
        window.Resume();active!.Refresh();return true;
    }
    internal bool Departure(Action confirm)
    {
        if(!HasMap||screen==null||screen.Page!=ExpeditionPage.Map||choices.HasPendingInput)return false;
        window.BeginDeparture(confirm);screen.Page=ExpeditionPage.Departure;
        active!.Refresh();return true;
    }
    private void Handle(ExpeditionPanelChange change)
    {
        if(change.Command is ExpeditionPanelCommand.Collapse or ExpeditionPanelCommand.Depart)
        {
            var callback=window.Collapse(screen!.Decision);
            if(callback!=null)screen!.Page=ExpeditionPage.Map;
            active!.Refresh();
            if(change.Command==ExpeditionPanelCommand.Depart&&screen!.Host)callback?.Invoke();
            return;
        }
        if(change.Command!=ExpeditionPanelCommand.Redraw&&boundDecision!=null&&screen!.CanAct)
        {
            string action=change.Command switch
            {
                ExpeditionPanelCommand.Pick=>"pick",ExpeditionPanelCommand.Refresh=>"refresh",
                ExpeditionPanelCommand.Confirm=>"confirm",ExpeditionPanelCommand.Skip=>"skip",_=>""
            };
            order=boundDecision.Id;
            var submitted=world.ChooseExpedition(boundDecision,action,change.Slot,change.Target);
            message=submitted.IsSuccess?"":submitted.Error.Message;
            screen.CanAct=false;stamp="";
            world.ExpeditionHost?.RefreshExpeditionPanel();
        }
        else if(active?.Window!=null)active.Host.Refresh(active.Window);
    }
    internal void Present(string mode,ExpeditionFloor f,int level,bool endless,ExpeditionProgress progress,ExpeditionDecision[] local)
    {
        if(!panels.TryGetValue(mode,out var binding))return;
        if(binding!=active){ResetPanel();active=binding;}
        if(binding.Failed)return;
        var row=local.FirstOrDefault(d=>d.Accepted&&!d.Proofs.ContainsKey(world.LocalMember))??local.FirstOrDefault();
        var role=RoleTable.Instance;
        if(role==null||role.Id!=world.LocalMember||!role.IsStarted)return;
        bool opening=world.LocalPreparationPending(world.ActiveScope);
        bool pending=progress.Pending||row!=null;
        var kind=opening?ExpeditionPage.Opening:!pending?ExpeditionPage.Map:
            row==null||row.Accepted||row.AwaitingPackOffer||progress.Stage is "opening" or "sync"?ExpeditionPage.Waiting:
            row.Hazard?ExpeditionPage.Shock:ExpeditionPage.Milestone;
        if(kind==ExpeditionPage.Map&&window.Departing)kind=ExpeditionPage.Departure;
        bool selectable=kind is ExpeditionPage.Shock or ExpeditionPage.Milestone;
        if(boundDecision?.Id!=row?.Id){message="";order=row?.Id??"";}
        string inventory=kind==ExpeditionPage.Milestone?ExpeditionGrant.SelectionStamp(role):"";
        var next=OpeningOrder.Hash(new object?[]{f.Run,f.Floor,level,f.Pressure,f.Evolution,kind,progress.Stage,
            progress.Ready,progress.Total,progress.Penalties,row?.Id,row?.Revision,inventory,message,world.ChoicePending,Globals.Language});
        if(stamp==next)return;
        var state=new ExpeditionPanelState{Decision=row?.Id??"",Page=kind,Floor=f.Floor,SourceFloor=row?.Floor??f.Floor,Nodes=level,
            Endless=endless,Host=!world.IsRemote,Ready=progress.Ready,Total=progress.Total,Victory=row?.Position>=0,
            Pressure=f.Pressure,Evolution=f.Evolution,Passive=row?.Passive??0,Notice=message};
        if(kind==ExpeditionPage.Waiting)state.Notice=row?.AwaitingPackOffer==true?"正在核对本人可用的奖励名单。":
            row?.Accepted==true?"正在核对本次选择与实际到账。":progress.Stage switch
            {"opening"=>"等待队友完成主题牌组。","milestone"=>"等待队友领取本层里程碑。","shock"=>"等待队伍完成震荡。",_=>"正在同步本层进度。"};
        if(selectable)BindChoices(state,row!,role,progress);
        window.Present(kind,row?.Id);
        screen=state;boundDecision=row;stamp=next;binding.Refresh();
    }
    private void BindChoices(ExpeditionPanelState state,ExpeditionDecision row,RoleTable role,ExpeditionProgress progress)
    {
        state.CanAct=(!row.Hazard||state.Host)&&!world.ChoicePending&&!progress.Penalties.Contains("?");
        state.Required=row.Required;
        if(progress.Penalties.Contains("?"))state.Notice="正在核对队员的装备与主牌组。";
        var available=row.Pool.ToDictionary(o=>o.Id,o=>row.Hazard||ExpeditionGrant.Available(o,role,true));
        bool replace=row.Pool.Any(o=>!row.Offers.Contains(o.Id)&&available[o.Id]);
        state.Slots=Array.AsReadOnly(row.Offers.Select((id,i)=>new ExpeditionPanelSlot(id,row.Picks.Contains(id),available[id],
            row.Refreshed[i],!row.Refreshed[i]&&replace,progress.Penalties.Contains(id),!ExpeditionGrant.HasRoom(role))).ToArray());
        state.CanSkip=row.CanSkip(id=>available[id]);
        var effects=row.Effects();
        state.NextPressure=checked(state.Pressure+row.Passive+effects.Where(e=>e.Kind==ExpeditionEffect.RaisePressure).Sum(t=>t.Count)+
            row.Picks.Count(progress.Penalties.Contains));
        state.NextEvolution=checked(state.Evolution+effects.Where(e=>e.Kind==ExpeditionEffect.EvolveEnemies).Sum(t=>t.Count));
        if(!row.Hazard&&row.Picks.Count==1)
            state.Targets=Array.AsReadOnly(Targets(row.Pool.Single(o=>o.Id==row.Picks[0]),role));
    }
    private ExpeditionTarget[] Targets(ExpeditionOffer offer,RoleTable role)
    {
        bool relic=offer.Terms.Any(t=>t.Kind==ExpeditionEffect.ChooseRelic);
        var game=GameConfigManager.Instance;
        var display=new OrdinaryStartCatalog.CandidateText(game,world.OpeningProvider);
        if(relic)return ExpeditionGrant.RelicTargets(offer,true).Select(r=>
            new ExpeditionTarget(display.Describe(DataType.Relic,r),r["Id"],0,"","","")).ToArray();
        return ExpeditionGrant.Targets(offer,role,true).Select(t=>{
            var card=role.cardList.Single(c=>c.InstanceID==t.Id);
            var item=display.Describe(DataType.Card,new Dictionary<string,string>(card.data));
            var tags=ExpeditionGrant.Tags(card).Select(display.Tag).Where(s=>!string.IsNullOrWhiteSpace(s));
            string enchant=role.enchasedDict.TryGetValue(t.Id,out var seal)?seal.data.Localize("Name"):"";
            return new ExpeditionTarget(item,t.Id,role.cardList.IndexOf(card)+1,card.Vars.TryGetValue("Expend",out var cost)?cost:item.Cost,
                string.Join(" ",tags),enchant);
        }).ToArray();
    }
}

internal sealed partial class NativeModes
{
    internal void RefreshExpeditionPanel(ExpeditionDecision[]? local=null)
    {
        if(ActiveExpedition()!=this||installedPlan?.Expedition?.Choices==null||!World.HostAccess.HasLocalPlayer||
            boundMap==null||ReadFloor() is not {} floor||LocalFinale()!=null)return;
        World.expeditionChoices?.Present(installedPlan.ModeId,floor,boundMap.Level,floor.Floor>=installedPlan.Expedition.EndlessFloor,
            LocalProgress(floor),local??LocalExpeditionRows());
    }
}
