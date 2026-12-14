using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal sealed partial class OrdinaryStartPanel
{
    private IConfiguredStartSupport support=null!;
    private StartWorkspace workspace=new();
    private StartInterruption? interruption;
    private ViewRegistration fallback=null!;
    private IDisposable? alerts,scopeEvents,preferenceEvents;
    private string? featureState;
    private void WatchFeatures()
    {
        preferenceEvents?.Dispose();featureState=null;
        var watch=settings.ObserveSettings(runtime,rows=>{
            string current=string.Join("|",rows.Where(r=>r.Key is "AuraTools/Tools.StarterDeck" or "AuraTools/Tools.RandomRole")
                .OrderBy(r=>r.Key,StringComparer.Ordinal).Select(r=>r.Key+"="+r.EffectiveJson));
            if(featureState!=null&&featureState!=current)support.InvalidateProfile("CustomStart");
            featureState=current;
        });
        preferenceEvents=watch.IsSuccess?watch.Value:null;
    }
    private bool fixing;
    private (bool Equipment,bool Random) options;
    private readonly Dictionary<string,StartProfile> interruptedDrafts=new(StringComparer.Ordinal);
    private Action? afterDraft,overwrite;
    private string confirmTitle="覆盖预设";
    internal Result<Unit> GuardExit(Func<Result<Unit>> next)
    {
        if(interruption!=null||!Dirty||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))return next();
        overwrite=null;
        ProtectDraft(()=>{var completed=next();if(!completed.IsSuccess)notice=SafeText(completed.Error.Message,"操作未能完成，请重试。");});
        return views.Refresh(panel);
    }
    private void LeaveTool()
    {
        if(interruption!=null)return;
        // Native destruction and account switches cannot wait for a modal dialog.
        if(Dirty&&owner is {} player)interruptedDrafts[player.Id]=draft!;
        Close();
    }
    private void ReconnectDraft()
    {
        if(!interruptedDrafts.TryGetValue(scopes.LocalPlayer.Id,out var model))return;
        interruptedDrafts.Remove(scopes.LocalPlayer.Id);
        ReplaceDraft(model);notice="已恢复上次窗口关闭前未保存的草稿，生效版本保持不变。";
    }
    private void AcceptSource(StartSlot slot,string id,Action select)
    {
        if(!draft!.Reason(slot,id,"").StartsWith("来源已从",StringComparison.Ordinal)){select();return;}
        int count=draft.References().Count(r=>r.Slot==slot&&r.Id==id);
        confirmTitle="确认新来源";
        prompt="「"+DisplayName(slot,id)+"」的来源有变。要将草稿内同一身份的 "+count+" 处引用一并改为当前来源吗？";
        overwrite=()=>{
            draft!.Labels.RemoveAll(x=>x.Kind==slot.ToString()&&x.Id==id);
            select();RefreshCatalog();
        };
    }
    private string prompt="",saved="",problem="";
    private bool Dirty=>draft!=null&&saved!=ConfiguredStartFile.Encode(draft);

    private static IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> EmptyCatalog()=>
        new[]{StartSlot.Career,StartSlot.Familiar,StartSlot.Deck,StartSlot.Relics}
            .ToDictionary(s=>s,_=>(IReadOnlyList<OpeningCandidate>)Array.Empty<OpeningCandidate>());
    private void RefreshLabels(StartProfile model,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> choices)
    {
        model.Problems=new();
        var refs=model.References().Distinct().ToArray();
        var keys=new HashSet<(string,string)>(refs.Select(v=>(v.Slot.ToString(),v.Id)));
        model.Labels.RemoveAll(label=>!keys.Contains((label.Kind,label.Id)));
        foreach(var pair in refs)
        {
            var (slot,id)=pair;
            var item=choices[slot].FirstOrDefault(c=>c.Id==id);
            var info=support.Inspect(slot,id);
            var old=model.Label(slot,id);
            if(!info.IsSuccess)
            {
                model.Problems[pair]="暂时无法核实条目，请重试";
                continue;
            }
            var row=info.Value;
            if(old!=null&&old.Source!=""&&row.Provider!=""&&old.Source!=row.Provider)
            {
                model.Problems[pair]="来源已从 "+old.Source+" 变为 "+row.Provider+"，请重新选择";
                continue;
            }
            if(item==null)model.Problems[pair]=row.Reason!=""?row.Reason:"当前开局不可选，可能为技能或衍生内容";
            if(row.Name==""&&item==null)continue;
            if(old==null){old=new StartLabel{Id=id,Kind=slot.ToString()};model.Labels.Add(old);}
            old.Name=item?.Name??row.Name;
            if(row.Provider!="")old.Source=row.Provider;
            if(row.Pack!="")old.Pack=row.Pack;
        }
    }
    private bool RefreshCatalog()
    {
        var next=setup.ReadCatalog();
        var features=tools.StartOptions(runtime);
        catalogVerified=next.IsSuccess&&features.IsSuccess;catalog=next.IsSuccess?next.Value:EmptyCatalog();
        if(features.IsSuccess)options=features.Value;
        if(!features.IsSuccess)notice=SafeText(features.Error.Message,"未能读取工具选项。");
        if(draft!=null)
        {
            if(catalogVerified)RefreshLabels(draft,catalog);
            validation=CheckDraft();
        }
        return catalogVerified;
    }
    private OrdinaryStartValidation Validate(StartProfile model,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> choices)=>
        OrdinaryStartValidation.Check(model,choices,options.Equipment,options.Random);

    private Result<Unit> PrepareProfile()
    {
        var state=active.Load();
        return state.IsSuccess?Ok():Result<Unit>.Failure(state.Error);
    }
    private Result<ConfiguredOpening?> ReadOwnProfile()
    {
        var data=active.Load();
        if(!data.IsSuccess)return Result<ConfiguredOpening?>.Failure(data.Error);
        var state=data.Value;
        var model=state.Applied;
        if(!model.Enabled)return Result<ConfiguredOpening?>.Success(null);
        var choices=setup.ReadCatalog();
        if(!choices.IsSuccess)return Result<ConfiguredOpening?>.Failure(choices.Error);
        RefreshLabels(model,choices.Value);
        var features=tools.StartOptions(runtime);
        if(!features.IsSuccess)return Result<ConfiguredOpening?>.Failure(features.Error);
        var (equipment,random)=features.Value;
        var issues=OrdinaryStartValidation.Check(model,choices.Value,equipment,random);
        if(issues.Blocked)return Result<ConfiguredOpening?>.Failure(CoreErrorCode.InvalidInput,issues.Detail());
        string? career=model.Career==""||model.Career=="?"&&!random?null:model.Career;
        return Result<ConfiguredOpening?>.Success(new ConfiguredOpening(state.AppliedRevision,career,r=>model.Resolve(r,equipment,random)));
    }
    private void OnScope(ScopeChange change)
    {
        if(change.Scope.Kind!=ScopeKind.Lobby)return;
        if(change.Kind==ScopeChangeKind.Opened){WatchFeatures();return;}
        preferenceEvents?.Dispose();preferenceEvents=null;
        if(interruption?.Lobby.Equals(change.Scope)==true)HideFallback();
    }
    private void Blocked(StartInterruption why)
    {
        if(!scopes.HasLocalPlayer)return;
        interruption=why;owner=scopes.LocalPlayer;fixing=false;problem=SafeProblemText(why.Reason);
        views.Refresh(fallback);
    }
    private void HideFallback()
    {
        if(Dirty&&owner is {} player)interruptedDrafts[player.Id]=draft!;
        interruption=null;fixing=false;Close();views.Refresh(fallback);
    }
    private void EditProblem()
    {
        var loaded=Open();
        if(!loaded.IsSuccess){problem=SafeText(loaded.Error.Message,"未能读取开局记录。");return;}
        fixing=true;
        notice="正在编辑已保存草稿。可载入生效方案检查原问题。处理后返回并重新准备。";
    }
    private void Once()
    {
        var done=interruption!.UseNativeOnce();
        if(done.IsSuccess)HideFallback();else problem=SafeText(done.Error.Message,"沿用备战切换失败，请重试。");
    }
    private bool WriteWorkspace(bool apply=false,bool disable=false)
    {
        if(!disable)RefreshCatalog();
        if(apply&&(!catalogVerified||validation.Blocked||!draft!.Enabled))
        {
            notice=!catalogVerified?"未能核实当前候选，请重试。":!draft!.Enabled?"请先勾选启用，或使用停用方案。":"应用失败，请修正后重试。";
            notice+=" 原生效版本未改变。";
            return false;
        }
        var next=workspace.Update(disable?null:draft,apply,disable);
        var store=active.Save(runtime,next);
        if(!store.IsSuccess){notice=SafeText(store.Error.Message,"保存开局记录失败，请重试。");return false;}
        workspace=next;
        if(apply||disable)support.InvalidateProfile("CustomStart");
        if(!disable)saved=ConfiguredStartFile.Encode(draft!);
        notice=disable?"已停用，草稿和原配置均保留。":apply?"已应用，新建世界推演时生效。":"仅保存了草稿，生效方案未改变。";
        return true;
    }
    private void DisableFromLobby()
    {
        var data=active.Load();
        if(!data.IsSuccess){problem=SafeText(data.Error.Message,"未能读取开局记录。");return;}
        workspace=data.Value;
        if(WriteWorkspace(disable:true))HideFallback();else problem=notice;
    }
    private void ProtectDraft(Action work)
    {
        if(!Dirty){work();return;}
        afterDraft=work;prompt="草稿有未保存的修改。继续前如何处理？";
    }
    private void Continue(bool save)
    {
        if(save&&!WriteWorkspace()){prompt=notice;return;}
        if(!save){draft=ConfiguredStartFile.Copy(workspace.Draft);saved=ConfiguredStartFile.Encode(draft);}
        var next=afterDraft;afterDraft=null;next?.Invoke();
    }
    private void ReplaceDraft(StartProfile next)
    {
        draft=ConfiguredStartFile.Copy(next);role="";selectRole=false;Edit(null);
        RefreshCatalog();notice="仅载入到编辑区。应用后才会用于启程。";
    }
    private void StoreNamed()
    {
        RefreshCatalog();var found=active.ReadPreset(name);
        if(!found.IsSuccess&&found.Error.FieldPath!="systemFile.missing"){notice=SafeText(found.Error.Message,"读取开局预设失败。");return;}
        var revision=found.IsSuccess?found.Value.Revision:0;string target=name;
        void Write()
        {
            var result=active.SavePreset(runtime,draft!,target,revision);
            notice=result.IsSuccess?"已保存预设「"+target+"」，草稿和生效方案未改变。":SafeText(result.Error.Message,"保存预设失败，请重试。");
        }
        if(!found.IsSuccess){Write();return;}
        confirmTitle="覆盖预设";prompt="覆盖已保存的预设「"+name+"」？";overwrite=Write;
    }
    private string SafeError(string? fieldPath,string? message,string missingMessage,string fallback)=>
        fieldPath=="systemFile.missing"?missingMessage:SafeText(message,fallback);
    private string SafeProblemText(string? raw)=>SafeText(raw,"本人开局方案存在需要处理的项目，请编辑修正或暂时沿用备战。");
    private string SafeText(string? raw,string fallback)
    {
        if(string.IsNullOrWhiteSpace(raw))return fallback;
        string text=raw!.Trim();
        if(text.Contains("Exception",StringComparison.OrdinalIgnoreCase)||text.Contains("System.",StringComparison.Ordinal)||
            !text.Any(ch=>ch>='\u4E00'&&ch<='\u9FFF'))return fallback;
        return text;
    }
    private ViewComponent Confirm()
    {
        var options=new List<ViewComponent>();
        if(afterDraft!=null)
        {
            options.Add(PrimaryBtn("Keep","保存草稿并继续",()=>Continue(true)));
            options.Add(DangerBtn("Discard","放弃修改并继续",()=>Continue(false)));
        }
        else options.Add(PrimaryBtn("Confirm",confirmTitle,()=>{var write=overwrite;overwrite=null;write?.Invoke();}));
        options.Add(ActionBtn("Back","返回编辑",()=>{afterDraft=overwrite=null;}));
        var header=new ViewComponent("ConfirmHeader",ComponentKind.Column,children:new[]{
            GuiControls.Heading("ConfirmTitle",afterDraft!=null?"未保存的草稿":confirmTitle)});
        var body=GuiControls.List("ConfirmBody",new[]{GuiControls.Label("Question",prompt)});
        var footer=GuiControls.Row("Answers",options.ToArray());
        return GuiControls.Workspace("ConfirmPage",header,body,footer);
    }

    private ViewComponent RenderFallback(ViewContext context)
    {
        if(interruption==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        if(fixing)return RenderEditor();
        actions.Clear();
        var header=new ViewComponent("BlockedHeader",ComponentKind.Column,children:new[]{
            GuiControls.Heading("Heading","本人开局方案需要处理")});
        var body=GuiControls.List("BlockedBody",new[]{
            GuiControls.Label("Problem",problem),
            GuiControls.Label("Hint","本次沿用备战只对本人这次启程生效。处理后请重新准备。")});
        var footer=new ViewComponent("BlockedFooter",ComponentKind.Column,children:new[]{
            GuiControls.Row("Actions",ActionBtn("Back","返回备战",HideFallback),PrimaryBtn("Edit","编辑方案",EditProblem)),
            GuiControls.Row("Choices",ActionBtn("Once","仅本次沿用备战",Once),DangerBtn("Disable","停用方案",DisableFromLobby))});
        return GuiControls.Workspace("Blocked",header,body,footer);
    }
}
