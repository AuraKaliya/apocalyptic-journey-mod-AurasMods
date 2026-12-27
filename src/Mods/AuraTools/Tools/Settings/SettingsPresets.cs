using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private enum PresetPage { Library, Selected, Save, Rename, Copy, Preview }
    private PresetPage presetPage;
    private IReadOnlyList<SystemFileEntry> presetEntries=Array.Empty<SystemFileEntry>();
    private CoreErrorCode? listError;
    private bool retiredPreview;
    private SystemFileEntry? presetTarget,previewSource;
    private string lastPreset="",presetDraft="",presetFocus="";
    private ScopeRef? presetChoice;
    private IDisposable? presetLifetime;
    private string presetQuery="";
    private int presetIndex;
    private bool NamingPreset=>presetPage is PresetPage.Save or PresetPage.Rename or PresetPage.Copy;
    private string NameInput=>presetPage+"Name";

    private void LeavePresets()
    {
        presetChoice=null;presetLifetime?.Dispose();presetLifetime=null;
        presetQuery="";presetIndex=0;presetPage=PresetPage.Library;presetTarget=null;presetDraft=lastPreset=presetFocus="";
        presetEntries=Array.Empty<SystemFileEntry>();listError=null;
    }

    // Core 没有目录变更通知。进入、返回列表和明确刷新时读取，文字与焦点重绑复用同一份列表。
    private Result<Unit> ReadLibrary()
    {
        var listed=presets.List(context);
        listError=listed.IsSuccess?null:listed.Error.Code;
        presetEntries=listed.IsSuccess?listed.Value:Array.Empty<SystemFileEntry>();
        if(previewSource!=null&&listed.IsSuccess&&!PresetFiles.Matches(presetEntries,previewSource))
            RetirePreview();
        return Result<Unit>.Success(Unit.Value);
    }

    private void RetirePreview()
    {
        // 已受理的申请仍按原计划取回执。撤下旧文件的预览与新提交入口。
        if(sharedTicket!=null)retiredPreview=true;
        else if(!retiredPreview)ResetPlan();
    }

    private Result<Unit> ShowPresetPage(PresetPage next,string focus="",string notice="")
    {
        presetPage=next;presetFocus=focus;status=notice;
        if(!NamingPreset)presetDraft="";
        if(next==PresetPage.Library){presetTarget=null;ReadLibrary();}
        return Refresh();
    }

    private Result<Unit> PresetBack()
    {
        if(presetPage==PresetPage.Preview)
        {
            if(presetTarget==null)return ShowPresetPage(PresetPage.Library,"ResumePreview");
            var check=presets.Verify(context,presetTarget);
            if(!check.IsSuccess)return ShowPresetPage(PresetPage.Library,notice:PresetError(check.Error.Code));
            return ShowPresetPage(PresetPage.Selected,"PresetLoad");
        }
        if(presetPage is PresetPage.Rename or PresetPage.Copy)
            return ShowPresetPage(PresetPage.Selected,"PresetManage");
        return ShowPresetPage(PresetPage.Library,presetPage==PresetPage.Save?"PresetActions":"");
    }

    private void RenderPresetLibrary(List<ViewComponent> items)
    {
        if(!scopes.HasLocalPlayer){items.Add(Label("PresetLibraryNoPlayer",MissingProfile));return;}
        if(NamingPreset)
        {
            var caption=presetPage switch
            {
                PresetPage.Rename=>T("改名","改名","Rename","名前を変更"),
                PresetPage.Copy=>T("另存为","另存為","Save a copy","別名で保存"),
                _=>T("保存当前设置","儲存目前設定","Save current settings","現在の設定を保存")
            };
            items.Add(GuiControls.Section("NameTitle",caption));
            if(presetTarget!=null)items.Add(Label("SourceName",presetTarget.Document));
            var prompt=presetPage==PresetPage.Save?T("预设名称","預設名稱","Preset name","プリセット名"):
                T("新名称","新名稱","New name","新しい名前");
            items.Add(Label("NamePrompt",prompt));
            items.Add(new ViewComponent(NameInput,ComponentKind.Input,presetDraft,accessibleName:prompt));
            items.Add(Row("NameActions",Button("Back",CancelText),GuiControls.Primary("ConfirmName",T("确认","確認","Confirm","決定"))));
            return;
        }
        if(presetPage==PresetPage.Selected&&presetTarget is {} entry)
        {
            DrawPresetList(items);
            var details=new List<ViewComponent>{GuiControls.Section("SelectedName",entry.Document)};
            var delete=GuiControls.Danger("PresetDelete",T("删除预设","刪除預設","Delete preset","プリセットを削除"));
            if(entry.IsReadable)
            {
                details.Add(Label("SelectedHint",T("先核对差异，再按个人和共享设置分别应用。","先核對差異，再按個人與共用設定分別套用。",
                    "Review changes before applying personal and shared settings separately.","個人設定と共有設定の差分を確認してから適用します。")));
                details.Add(GuiControls.Primary("PresetLoad",T("载入并预览","載入並預覽","Load preview","変更点を確認"),sharedTicket==null));
                details.Add(fields.Menu("PresetManage",T("管理预设","管理預設","Manage preset","管理"),()=>new[]{
                    Button("PresetRename",T("改名","改名","Rename","名前を変更")),
                    Button("PresetCopy",T("另存为","另存為","Save a copy","別名で保存")),delete},language:language));
            }
            else
            {
                details.Add(Label("Unreadable",UnreadableReason(entry.Reason)));
                details.Add(delete);
            }
            items.Add(new ViewComponent("Detail/page:presets/Selected",ComponentKind.Scroll,children:details,resource:presetFocus));
            return;
        }

        items.Add(Row("PresetActions",GuiControls.Primary("SavePreset",T("保存当前设置","儲存目前設定","Save current settings","現在の設定を保存")),
            Button("ChoosePreset",ChooseFileText,picker!=null&&fileChoice==null&&sharedTicket==null)));
        if(retiredPreview)
        {
            if(groupResults.TryGetValue(SettingWriter.Personal,out var personal))items.Add(Label("Result/Personal",personal));
            if(groupResults.TryGetValue(SettingWriter.Host,out var result))items.Add(Label("Result/Host",frozenSourceName+" · "+result));
            if(sharedTicket!=null)items.Add(Button("RetryShared",RetryText));
        }
        else if(previewPlan!=null)
            items.Add(Button("ResumePreview",T("继续预览","繼續預覽","Resume preview","変更点の確認に戻る")+" · "+frozenSourceName));
        if(presets.CanManagePresets)
            items.Add(GuiControls.SettingsRow("LibraryHeader",GuiControls.Section("PresetLibraryTitle",T("我的预设","我的預設","My presets","マイプリセット")+" · "+presetEntries.Count),
                Button("RefreshPresets",T("刷新","重新整理","Refresh","更新"))));
        if(listError.HasValue)
        {
            items.Add(Label("PresetLibraryUnavailable",PresetError(listError.Value)));
            if(!presets.CanManagePresets)
            {
                var name=T("预设名称","預設名稱","Preset name","プリセット名");
                items.Add(Label("NamePrompt",name));
                items.Add(new ViewComponent("PresetName",ComponentKind.Input,presetDraft,accessibleName:name));
                items.Add(Button("LoadPreset",T("按名称预览","按名稱預覽","Preview by name","名前で検索"),sharedTicket==null));
            }
            return;
        }
        DrawPresetList(items);
    }

    private void DrawPresetList(List<ViewComponent> items)
    {
        if(presetEntries.Count==0)items.Add(Label("PresetLibraryEmpty",T("还没有保存的预设。","還沒有儲存的預設。","No saved presets yet.","保存したプリセットはありません。")));
        var matches=GuiDirectory.Filter(presetEntries,presetQuery,item=>item.Document);
        const int capacity=12;
        presetIndex=Math.Min(presetIndex,Math.Max(0,matches.Length-1)/capacity);
        if(presetFocus.Length==0&&lastPreset.Length>0)
        {
            int at=Array.FindIndex(matches,x=>x.Document==lastPreset);
            if(at>=0)presetIndex=at/capacity;
        }
        if(matches.Length==0&&presetEntries.Count>0)items.Add(Label("PresetNoMatch",T("没有匹配的预设","沒有相符的預設","No matching presets","該当なし")));
        foreach(var item in matches.Skip(presetIndex*capacity).Take(capacity))
        {
            string key="PresetSelect/"+item.Digest;
            bool selected=item.Document==lastPreset;
            items.Add(GuiControls.DataRow(key,item.Document,item.IsReadable?
                T("个人预设","個人預設","Personal preset","個人プリセット"):UnreadableReason(item.Reason),
                item.IsReadable?"":UnreadableText,selected));
            if(selected&&presetFocus.Length==0)presetFocus=key;
        }
        if(matches.Length>capacity)items.Add(GuiDirectory.Pages("PresetPage",presetIndex,matches.Length,capacity));
        if(presetFocus=="ResumePreview"&&(previewPlan==null||retiredPreview))presetFocus="";
        if(presetFocus.Length==0||presetFocus=="PresetActions")presetFocus="LibraryHeader";
    }

    private ViewComponent PresetBrowser(List<ViewComponent> content)
    {
        var right=content.FirstOrDefault(x=>x.Key=="Detail/page:presets/Selected");
        if(right!=null)content.Remove(right);
        else right=GuiControls.List("PresetInfo",new[]{GuiControls.ResultPanel("PresetHelp",
            T("预设详情","預設詳情","Preset details","プリセット詳細"),presetEntries.Count==0?
            T("保存当前设置或选择文件导入。","儲存目前設定或選擇檔案匯入。","Save current settings or import a file.","設定を保存するかファイルを選択してください。"):
            T("从左侧选择预设以查看差异或管理文件。","從左側選擇預設以檢視差異或管理檔案。",
                "Select a preset to review changes or manage the file.","左側でプリセットを選び、差分の確認や管理ができます。"))});
        string focus=presetPage==PresetPage.Selected&&presetTarget!=null?"PresetSelect/"+presetTarget.Digest:presetFocus;
        return GuiControls.DetailSplit("PresetBrowser",
            new ViewComponent("Detail/page:presets/Library",ComponentKind.Scroll,children:content,resource:focus),right,.48f);
    }

    private string UnreadableReason(string reason)
    {
        if(reason.Contains("版本")||reason.IndexOf("version",StringComparison.OrdinalIgnoreCase)>=0||
           reason.IndexOf("schema",StringComparison.OrdinalIgnoreCase)>=0)return PresetError(CoreErrorCode.UnsupportedVersion);
        if(reason.Contains("未完成"))return PresetError(CoreErrorCode.NeedsReconciliation);
        return T("预设内容不完整或格式不受支持。","預設內容不完整或格式不受支援。","Incomplete or unsupported preset.","データが不完全か、未対応の形式です。");
    }

    private Result<Unit> PresetFailure(CoreErrorCode code,string? message=null)
    {
        status=message??PresetError(code);Refresh();
        return Result<Unit>.Failure(code,status);
    }

    private Result<Unit> PresetLibraryAction(string key,string? value)
    {
        if(!scopes.HasLocalPlayer)return PresetFailure(CoreErrorCode.NotAuthorized,MissingProfile);
        if(!tools.On(context,"Presets"))return PresetFailure(CoreErrorCode.SourceUnavailable,DisabledPresets);
        if(fileChoice!=null)return PresetFailure(CoreErrorCode.Conflict,T("请选择文件或取消。","請選擇檔案或取消。","Choose a file or cancel.","ファイルを選ぶか、キャンセルしてください。"));
        if((presetPage is PresetPage.Library or PresetPage.Selected)&&key is "PresetQuery" or "PresetPage/Prev" or "PresetPage/Next")
        {
            if(key=="PresetQuery"){presetQuery=value??"";presetIndex=0;}
            else presetIndex+=key=="PresetPage/Prev"?-1:1;
            presetTarget=null;presetPage=PresetPage.Library;presetFocus="LibraryHeader";return Refresh();
        }
        if(key=="PresetName"||NamingPreset&&key==NameInput)
        {
            // 输入结束时只更新草稿。立即重绑会让同一次鼠标按下后的确认或取消失效。
            presetDraft=value??"";return Result<Unit>.Success(Unit.Value);
        }
        if(key=="SavePreset")return ShowPresetPage(PresetPage.Save,"SaveName");
        if(key=="RefreshPresets")return ShowPresetPage(PresetPage.Library,"LibraryHeader");
        if(key=="ConfirmName"&&NamingPreset)return ConfirmPresetName();
        if(key=="ResumePreview"&&previewPlan!=null&&!retiredPreview)
        {
            ReadLibrary();
            if(previewPlan==null||retiredPreview||previewSource!=null&&listError.HasValue)
                return PresetFailure(listError??CoreErrorCode.StaleRevision);
            return ShowPresetPage(PresetPage.Preview);
        }
        if(key=="LoadPreset"&&!presets.CanManagePresets)return LoadPresetEntry(presetDraft.Trim(),null);
        if(key.StartsWith("PresetSelect/",StringComparison.Ordinal))
        {
            presetTarget=presetEntries.FirstOrDefault(e=>"PresetSelect/"+e.Digest==key);
            if(presetTarget==null||presetTarget.Digest.Length==0)return PresetFailure(CoreErrorCode.StaleRevision);
            lastPreset=presetTarget.Document;
            return ShowPresetPage(PresetPage.Selected,presetTarget.IsReadable?"PresetLoad":"");
        }
        if(presetPage!=PresetPage.Selected||presetTarget==null)return PresetFailure(CoreErrorCode.ScopeClosed);
        if(key=="PresetDelete")return RequestPresetConfirmation(presetTarget,true);
        if(!presetTarget.IsReadable)return PresetFailure(CoreErrorCode.UnsupportedVersion);
        if(key=="PresetLoad")return LoadPresetEntry(presetTarget.Document,presetTarget);
        if(key=="PresetRename"||key=="PresetCopy")
        {
            bool rename=key=="PresetRename";presetDraft=rename?presetTarget.Document:"";
            return ShowPresetPage(rename?PresetPage.Rename:PresetPage.Copy,rename?"RenameName":"CopyName");
        }
        return PresetFailure(CoreErrorCode.InvalidInput);
    }

    private Result<Unit> LoadPresetEntry(string name,SystemFileEntry? entry)
    {
        var saved=presets.Load(name);
        if(!saved.IsSuccess)return PresetFailure(saved.Error.Code);
        if(entry!=null)
        {
            var check=presets.Verify(context,entry);
            if(!check.IsSuccess)return PresetFailure(check.Error.Code);
        }
        var shown=PresentPreset(saved.Value,name,entry);
        return shown.IsSuccess?shown:PresetFailure(shown.Error.Code);
    }

    private Result<Unit> ConfirmPresetName()
    {
        var name=presetDraft.Trim();
        if(name.Length==0||name.Any(char.IsControl))return PresetFailure(CoreErrorCode.InvalidInput,InvalidName);
        if(presetPage==PresetPage.Save)
        {
            var existing=presetEntries.FirstOrDefault(e=>e.Document==name);
            if(existing==null)return SaveCurrentPreset(name,null);
            if(!existing.IsReadable)return PresetFailure(CoreErrorCode.UnsupportedVersion,UnreadableReason(existing.Reason));
            return RequestPresetConfirmation(existing,false);
        }
        var entry=presetTarget!;
        if(name==entry.Document)return PresetFailure(CoreErrorCode.InvalidInput,T("请换一个名称。","請換一個名稱。","Choose a different name.","別の名前を入力してください。"));
        // 目标已存在时由 Core 区分改名续作和冲突，绝不替换原件凭据。
        bool copy=presetPage==PresetPage.Copy;
        var result=copy?presets.Duplicate(context,entry.Document,entry.Revision,entry.Digest,name):
            presets.Rename(context,entry.Document,entry.Revision,entry.Digest,name);
        if(!result.IsSuccess)return PresetFailure(result.Error.Code);
        if(!copy&&previewSource?.Document==entry.Document)RetirePreview();
        if(GuiDirectory.Filter(new[]{name},presetQuery,x=>x).Length==0){presetQuery="";searchSession++;}
        lastPreset=name;
        return ShowPresetPage(PresetPage.Library,notice:(copy?T("已另存","已另存","Copy saved","コピーを保存しました"):
            T("已改名","已改名","Renamed","名前を変更しました"))+" · "+name);
    }

    private Result<Unit> SaveCurrentPreset(string name,SystemFileEntry? existing)
    {
        var list=settings.ListSettings(context);
        if(!list.IsSuccess)return PresetFailure(list.Error.Code);
        var data=settings.ExportPreset(list.Value.Where(s=>s.DeclarationAvailable&&!SceneTools.IsLayout(s)).Select(s=>s.Key),context);
        if(!data.IsSuccess)return PresetFailure(data.Error.Code);
        var result=presets.Save(name,data.Value,context,existing);
        if(!result.IsSuccess)return PresetFailure(result.Error.Code);
        if(previewSource?.Document==name)RetirePreview();
        if(GuiDirectory.Filter(new[]{name},presetQuery,x=>x).Length==0){presetQuery="";searchSession++;}
        lastPreset=name;
        return ShowPresetPage(PresetPage.Library,notice:T("已保存","已儲存","Saved","保存しました")+" · "+name);
    }

    private Result<Unit> RequestPresetConfirmation(SystemFileEntry entry,bool delete)
    {
        if(presetChoice.HasValue)return PresetFailure(CoreErrorCode.Conflict);
        var origin=context;var player=scopes.LocalPlayer;long editor=editGeneration;
        string name=entry.Document;
        string title=delete?T("删除预设","刪除預設","Delete preset","プリセットを削除"):
            T("更新预设","更新預設","Update preset","プリセットを更新");
        string message=delete?T($"删除「{name}」？删除后无法恢复。",$"刪除「{name}」？刪除後無法復原。",$"Delete “{name}”? This can’t be undone.",$"「{name}」を削除しますか？元には戻せません。"):
            T($"用当前设置更新「{name}」？",$"用目前設定更新「{name}」？",$"Update “{name}” with your current settings?",$"現在の設定で「{name}」を更新しますか？");
        var action=delete?new ChoiceOption("delete",T("删除","刪除","Delete","削除")):new ChoiceOption("update",T("更新","更新","Update","更新"));
        var request=new ChoiceRequest(delete?"AuraTools.PresetDelete":"AuraTools.PresetUpdate",origin,title,
            new[]{new ChoiceOption("cancel",CancelText),action},allowInspection:false,allowReselect:false).AsDialog(message,true);
        var requested=choices.Request(request,chosen=>
        {
            if(chosen=="cancel")return Result<Unit>.Success(Unit.Value);
            if(chosen!=action.Id||!presetChoice.HasValue||!open||!homeVisible||editGeneration!=editor||detailId!="page:presets"||
                !context.Equals(origin)||!scopes.HasLocalPlayer||!player.Equals(scopes.LocalPlayer)||!tools.On(origin,"Presets")||
                (delete?!ReferenceEquals(presetTarget,entry):presetPage!=PresetPage.Save||presetDraft.Trim()!=name))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,ChangedPreset);
            if(!delete)return SaveCurrentPreset(name,entry);
            var deleted=presets.Delete(origin,name,entry.Revision,entry.Digest);
            if(!deleted.IsSuccess)return PresetFailure(deleted.Error.Code);
            if(previewSource?.Document==name)RetirePreview();
            lastPreset="";
            return ShowPresetPage(PresetPage.Library,notice:T("已删除","已刪除","Deleted","削除しました")+" · "+name);
        },state=>
        {
            if(!presetChoice.Equals(state.Request)||state.Status is not (ChoiceStatus.Submitted or ChoiceStatus.Cancelled or ChoiceStatus.Invalidated))return;
            presetChoice=null;presetLifetime?.Dispose();presetLifetime=null;
        });
        if(!requested.IsSuccess)return PresetFailure(requested.Error.Code);
        var lease=((IChoiceViewLifetime)choices).TrackChoice(requested.Value);
        if(!lease.IsSuccess){choices.Cancel(requested.Value);return PresetFailure(lease.Error.Code);}
        presetChoice=requested.Value;presetLifetime=lease.Value;
        return Refresh();
    }
}
