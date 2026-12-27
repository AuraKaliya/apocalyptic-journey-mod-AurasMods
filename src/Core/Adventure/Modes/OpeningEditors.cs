using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class OpeningPreparationPanel
    {
        private sealed class EditorView
        {
            internal readonly IViewApi Host;
            internal readonly ViewRegistration Registration;
            internal readonly IOpeningPanel Editor;
            internal EditorView(IViewApi host,ViewRegistration registration,IOpeningPanel editor)
            {Host=host;Registration=registration;Editor=editor;}
        }
        private readonly Dictionary<string,EditorView> editors=new(StringComparer.Ordinal);
        private EditorView? current;
        private bool editorUnavailable;
        private OpeningForm? cachedForm;
        private string editorLanguage="";
        internal Result<Unit> Register(SessionAccess actor,IViewApi host,string mode,string local,IOpeningPanel editor)
        {
            if(editors.TryGetValue(mode,out var prior))return ReferenceEquals(editor,prior.Editor)?AdventureModeService.Ok():
                AdventureModeService.No(CoreErrorCode.Conflict,"此模式已有整备界面。");
            // The registration and all artwork leases belong to the mode provider, never to Core's fallback view.
            var registration=host.RegisterView(new ViewDefinition("Opening."+local,"1",ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay,new ViewRect(0,0,1,1)),GuiControls.MapTheme,GuiWindowKind.MapWindow,"Close"),
                ctx=>{
                    if(!editors.TryGetValue(mode,out var binding)||current!=binding||!visible.Equals(ctx.Scope)||
                        world.OpeningIdentity(ctx.Scope)!=mode)return Hidden();
                    if(editorLanguage!=ctx.Language){editorLanguage=ctx.Language;cachedForm=null;}
                    return Render(ctx);
                },(ctx,input)=>EditorInput(mode,ctx,input));
            if(!registration.IsSuccess)return Result<Unit>.Failure(registration.Error);
            var view=new EditorView(host,registration.Value,editor);
            editors.Add(mode,view);
            actor.OnClose(()=>{
                editors.Remove(mode);
                if(current==view)Close();else ResetEditor(editor);
            });
            return AdventureModeService.Ok();
        }
        private Result<Unit> RefreshWindow()=>current!=null?current.Host.Refresh(current.Registration):
            panel==null?AdventureModeService.Ok():views.Refresh(panel);
        private OpeningSelection Draft()=>new(cards,OpeningBaseline.Additions(origins),blessings);
        private void ResetEditor(IOpeningPanel? editor)
        {
            try{editor?.Reset();}
            catch(Exception ex){Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",world.ActiveScope.InstanceId),("reason",ex.GetBaseException()));}
        }
        private ViewComponent? RenderEditor(OpeningForm form)
        {
            bool waiting=world.OpeningWaiting||form.State!=OpeningState.Editing;
            string notice=message.Length!=0?message:form.Detail;
            var state=new OpeningPanelState(form,form.Accepted??Draft(),waiting?3:step,waiting,notice,world.CanQueryOpening);
            var binding=current!;
            cachedForm=form;
            return TryRenderEditor(binding.Editor,state,error=>{
                if(current!=binding||cachedForm!=form)return;
                editorUnavailable=true;lastNotice="";cachedForm=null;
                if(error!=null)Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",world.ActiveScope.InstanceId),("reason",error.GetBaseException()));
            });
        }
        internal static ViewComponent? TryRenderEditor(IOpeningPanel editor,OpeningPanelState state,Action<Exception?> unavailable)
        {
            try
            {
                var page=editor.Render(state);
                if(page?.Panel==null||!page.Children.Any(c=>c.Key=="Close"&&c.Kind==ComponentKind.Button&&c.Enabled)||
                    page.Children.Select(c=>c.Key).Append(page.Key).Distinct(StringComparer.Ordinal).Count()!=page.Children.Count+1)
                    throw new InvalidOperationException("开局整备界面缺少返回入口或控件身份重复。");
                page.PanelUnavailable=()=>unavailable(null);
                return page;
            }
            catch(Exception ex)
            {
                unavailable(ex);
                return null;
            }
        }
        private Result<Unit> EditorInput(string mode,ViewContext context,ViewAction input)
        {
            if(!visible.Equals(context.Scope)||current==null||!context.View.Equals(current.Registration.Id)||world.OpeningIdentity(context.Scope)!=mode)
                return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原整备窗口已关闭。");
            // The generic repair view handles missing definitions and damaged draft files.
            if(cachedForm==null)return Click(context,input);
            var form=cachedForm;
            try
            {
                var change=current.Editor.Input(input);
                switch(change.Command)
                {
                    case OpeningPanelCommand.Collapse:
                        visible=null;cachedForm=null;break;
                    case OpeningPanelCommand.Query:
                        world.QueryOpening(context.Scope);cachedForm=null;message="";break;
                    case OpeningPanelCommand.Edit:
                        if(world.OpeningWaiting||form.State!=OpeningState.Editing||change.Draft==null)
                            return AdventureModeService.No(CoreErrorCode.Conflict,"已提交的整备不能修改。");
                        var draft=change.Draft;
                        if(change.Step<0||change.Step>3||draft.Cards.Count>form.Rules.DeckSize||
                            draft.Blessings.Count>form.Rules.BlessingsPerTier.Values.Sum()||
                            draft.Cards.Except(form.Cards.Select(c=>c.Id)).Any()||
                            draft.Blessings.Except(form.Blessings.Select(c=>c.Id)).Any()||
                            draft.OriginAdds.Count!=4||form.Origins.Any(o=>!draft.OriginAdds.TryGetValue(o.Name,out int value)||value<0||value>o.Room)||
                            draft.OriginAdds.Values.Sum(x=>(long)x)>form.AvailablePoints)
                            return AdventureModeService.No(CoreErrorCode.InvalidInput,"开局选项已变化，请重新选择。");
                        cards.Clear();cards.AddRange(draft.Cards);
                        blessings.Clear();blessings.AddRange(draft.Blessings);
                        for(int i=0;i<4;i++)origins[i]=draft.OriginAdds[OpeningBaseline.Names[i]];
                        step=change.Step;Edit();break;
                    case OpeningPanelCommand.Submit:
                        if(step!=3||world.OpeningWaiting||form.State!=OpeningState.Editing)
                            return AdventureModeService.No(CoreErrorCode.Conflict,"正在核对原整备。");
                        if(intent.Length==0)intent=Guid.NewGuid().ToString("N");
                        Store();
                        var result=api.SubmitOpening(context.Scope,revision,Draft(),intent);
                        cachedForm=null;
                        message=result.IsSuccess?"":result.Error.Message;
                        break;
                }
            }
            catch(Exception error)
            {
                Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",context.Scope.InstanceId),("reason",error.GetBaseException()));
                message="整备未能完成，请检查本地草稿和当前状态。";cachedForm=null;
            }
            return RefreshWindow();
        }
    }
}
