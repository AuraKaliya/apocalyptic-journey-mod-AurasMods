using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.State;

namespace AuraTools.Presentation;

// 预设库列表与文件管理操作。只经 Core 的系统文件管理契约读写本人 "Preset" 文档，自身不接触磁盘。
internal sealed partial class SettingsPanel
{
    private IReadOnlyList<SystemFileEntry> presetEntries=Array.Empty<SystemFileEntry>();
    private ScopeRef? presetDeleteChoice;
    private IDisposable? presetDeleteLifetime;

    private void RenderPresetLibrary(List<ViewComponent> items)
    {
        if(!presets.CanManagePresets){items.Add(Label("PresetManagementUnsupported",PresetFiles.UnsupportedMessage));return;}
        if(!scopes.HasLocalPlayer){items.Add(Label("PresetLibraryNoPlayer","需要本人档案后才能列出预设。"));return;}
        var listed=presets.List(context);
        if(!listed.IsSuccess)
        {
            presetEntries=Array.Empty<SystemFileEntry>();
            items.Add(Label("PresetLibraryUnavailable","预设列表不可用："+PresetError(listed.Error)));
            return;
        }
        // 本次列出的条目同时冻结 Revision 与原件 Digest；后续操作只认这份快照，不重新读取替换凭据。
        presetEntries=listed.Value;
        items.Add(GuiControls.Section("PresetLibraryTitle","本人预设（"+presetEntries.Count.ToString(CultureInfo.InvariantCulture)+"）"));
        if(presetEntries.Count==0){items.Add(Label("PresetLibraryEmpty","还没有保存过预设。填写名称后保存当前设置。"));return;}
        items.Add(Label("PresetLibraryHint","列表中的“改名”和“另存”使用上方预设名称。"));
        foreach(var entry in presetEntries)
        {
            string name=entry.Document;
            string caption=(string.Equals(name,presetName,StringComparison.Ordinal)?"● ":"")+name+
                "　修订 "+entry.Revision.Value.ToString(CultureInfo.InvariantCulture);
            if(!entry.IsReadable)caption+="\n不可读："+Short(entry.Reason);
            var controls=new List<ViewComponent>
            {
                Label("PresetItem/"+name,caption),
                Button("PresetLoad/"+name,"载入",entry.IsReadable),
                Button("PresetRename/"+name,"改名",entry.IsReadable),
                Button("PresetCopy/"+name,"另存",entry.IsReadable),
                Button("PresetDelete/"+name,"删除")
            };
            items.Add(GuiControls.SettingsRow("PresetRow/"+name,controls.ToArray()));
        }
    }

    private Result<Unit> PresetLibraryAction(string key)
    {
        if(detailId!="page:presets")return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"预设库已关闭。");
        if(!tools.On(context,"Presets"))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"预设库已停用。");
        string prefix=key.StartsWith("PresetLoad/",StringComparison.Ordinal)?"PresetLoad/":
            key.StartsWith("PresetRename/",StringComparison.Ordinal)?"PresetRename/":
            key.StartsWith("PresetCopy/",StringComparison.Ordinal)?"PresetCopy/":
            key.StartsWith("PresetDelete/",StringComparison.Ordinal)?"PresetDelete/":"";
        if(prefix.Length==0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知预设操作。");
        string document=key.Substring(prefix.Length);
        // 列表被重新渲染后旧按钮会在这里失效；条目自带的 Revision+Digest 就是玩家看到的冻结凭据。
        var entry=presetEntries.FirstOrDefault(item=>string.Equals(item.Document,document,StringComparison.Ordinal));
        if(entry==null){status="预设列表已更新，请重试。";Refresh();return Result<Unit>.Failure(CoreErrorCode.StaleRevision,status);}
        if(!presets.CanManagePresets)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,PresetFiles.UnsupportedMessage);
        if(prefix=="PresetLoad/")return LoadPresetEntry(entry);
        string? digest=entry.Digest;
        if(string.IsNullOrEmpty(digest))
        {
            // 管理契约只接受带原件摘要的调用；缺少摘要时只能刷新列表重新取证，不能降级成无摘要操作。
            status="此预设缺少原件摘要，请刷新列表后重试。";
            Refresh();
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,status);
        }
        return prefix=="PresetDelete/"?RequestPresetDelete(entry,digest):CopyOrRenamePreset(entry,digest,prefix=="PresetCopy/");
    }

    private Result<Unit> LoadPresetEntry(SystemFileEntry entry)
    {
        if(!entry.IsReadable){status="此预设不可读："+Short(entry.Reason);Refresh();return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion,status);}
        var saved=presets.Load(entry.Document);
        if(!saved.IsSuccess){status="载入失败："+PresetError(saved.Error);Refresh();return Result<Unit>.Failure(saved.Error);}
        var shown=PresentPreset(saved.Value,entry.Document);
        if(!shown.IsSuccess){status="预览失败："+PresetError(shown.Error);Refresh();return Result<Unit>.Failure(shown.Error);}
        presetName=entry.Document;
        status="已载入预设 "+entry.Document+"，请勾选要应用的字段。";
        return Refresh();
    }

    private Result<Unit> CopyOrRenamePreset(SystemFileEntry entry,string sourceDigest,bool copy)
    {
        string target=presetName.Trim();
        if(target.Length==0){status="请先填写预设名称。";Refresh();return Result<Unit>.Failure(CoreErrorCode.InvalidInput,status);}
        if(string.Equals(target,entry.Document,StringComparison.Ordinal))
        {status=copy?"另存名称不能与原名相同。":"新名称不能与原名相同。";Refresh();return Result<Unit>.Failure(CoreErrorCode.InvalidInput,status);}
        // 改名不在这里拦截同名：目标可能是上次中断留下的目标档，交给 Core 判定续作或冲突。
        if(copy&&presetEntries.Any(item=>string.Equals(item.Document,target,StringComparison.Ordinal)))
        {status="已有同名预设，请换一个名称。";Refresh();return Result<Unit>.Failure(CoreErrorCode.Conflict,status);}
        // 只提交列出的 Revision+Digest：原件被重建或改写时 Core 必须拒绝，页面不得改动资产。
        Revision expectedRevision=entry.Revision;
        var changed=copy?presets.Duplicate(context,entry.Document,expectedRevision,sourceDigest,target):
            presets.Rename(context,entry.Document,expectedRevision,sourceDigest,target);
        if(!changed.IsSuccess)
        {
            if(changed.Error.Code==CoreErrorCode.StaleRevision)presetEntries=Array.Empty<SystemFileEntry>();
            status=(copy?"另存":"改名")+"失败："+PresetError(changed.Error);
            Refresh();
            return Result<Unit>.Failure(changed.Error);
        }
        if(!copy)presetName=target;
        status=(copy?"已另存为 ":"已改名为 ")+target;
        return Refresh();
    }

    // 删除必须经选择请求二次确认；取消或页面关闭都不产生副作用。
    private Result<Unit> RequestPresetDelete(SystemFileEntry entry,string sourceDigest)
    {
        if(presetDeleteChoice.HasValue)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前删除确认。");
        if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"需要本人档案后才能删除预设。");
        // 凭据在弹出确认前冻结；确认回调只用这三个值，不重新列出或查找条目替换它们。
        string document=entry.Document;
        Revision expectedRevision=entry.Revision;
        string expectedDigest=sourceDigest;
        var origin=context;long editor=editGeneration;var player=scopes.LocalPlayer;
        var options=new[]{new ChoiceOption("delete","删除"),new ChoiceOption("cancel","取消")};
        var requested=choices.Request(new ChoiceRequest("AuraTools.PresetDelete/"+document,origin,
            "删除预设「"+document+"」？删除后无法恢复。",options),
            selected=>
            {
                EndPresetDeleteChoice();
                if(selected=="cancel"){status="已取消删除";Refresh();return Result<Unit>.Success(Unit.Value);}
                if(selected!="delete")return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知选择。");
                if(!open||!homeVisible||editGeneration!=editor||!context.Equals(origin)||!scopes.HasLocalPlayer||!scopes.LocalPlayer.Equals(player))
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"设置页已关闭。");
                var deleted=presets.Delete(origin,document,expectedRevision,expectedDigest);
                if(!deleted.IsSuccess)
                {
                    // 确认请求已经消费；失败原因留在页面状态里，重新列表后可再次确认。
                    if(deleted.Error.Code==CoreErrorCode.StaleRevision)presetEntries=Array.Empty<SystemFileEntry>();
                    status="删除失败："+PresetError(deleted.Error);
                    Refresh();
                    return Result<Unit>.Success(Unit.Value);
                }
                status="已删除预设 "+document;
                Refresh();
                return Result<Unit>.Success(Unit.Value);
            },
            state=>
            {
                // 选择被取消或作用域关闭时 Core 不会回调提交，这里清除待确认状态。
                if(state.Status!=ChoiceStatus.Cancelled&&state.Status!=ChoiceStatus.Invalidated)return;
                presetDeleteChoice=null;
                if(detailId!="page:presets")return;
                status=state.Status==ChoiceStatus.Cancelled?"已取消删除":"删除确认已失效，请重试。";
                if(open&&homeVisible)Refresh();
            });
        if(!requested.IsSuccess)return Result<Unit>.Failure(requested.Error);
        var lease=((IChoiceViewLifetime)choices).TrackChoice(requested.Value);
        if(!lease.IsSuccess){choices.Cancel(requested.Value);return Result<Unit>.Failure(lease.Error);}
        presetDeleteLifetime?.Dispose();
        presetDeleteChoice=requested.Value;
        presetDeleteLifetime=lease.Value;
        status="请确认是否删除预设 "+document;
        Refresh();
        return Result<Unit>.Success(Unit.Value);
    }

    private void EndPresetDeleteChoice()=>presetDeleteChoice=null;
    private void CancelPresetDelete()
    {
        presetDeleteChoice=null;
        presetDeleteLifetime?.Dispose();
        presetDeleteLifetime=null;
    }

    private static string Short(string reason)
    {
        string text=reason.Replace('\r',' ').Replace('\n',' ').Trim();
        return text.Length<=90?text:text.Substring(0,90)+"…";
    }

    private static string PresetError(CoreError error)=>error.Code switch
    {
        CoreErrorCode.CapabilityUnavailable=>PresetFiles.UnsupportedMessage,
        CoreErrorCode.Conflict=>"目标名称已存在，或预设正被占用。",
        // 摘要含写入代次：同内容重建也是过期凭据；这里只提示并刷新列表，页面不按内容相等放行。
        CoreErrorCode.StaleRevision=>"预设已被修改，原列表已过期，请刷新后重试。",
        CoreErrorCode.NeedsReconciliation=>"上一个预设操作尚未完成，请稍后重试。",
        CoreErrorCode.NotAuthorized=>"没有权限修改此预设。",
        CoreErrorCode.SourceUnavailable=>"预设不存在或存储暂时不可用。",
        CoreErrorCode.UnsupportedVersion=>"预设版本高于当前读取器。",
        CoreErrorCode.ScopeClosed=>"设置页面已关闭。",
        CoreErrorCode.InvalidInput=>"预设名称无效：不能为空、带首尾空格或控制字符，且需与原名称不同。",
        _=>Short(error.Message)
    };
}
