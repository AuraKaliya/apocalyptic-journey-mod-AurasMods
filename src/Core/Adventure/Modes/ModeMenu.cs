using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Data.Save;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    internal static string DisplayMode(string mode)
    {
        var spec=current?.World.Lookup(mode)?.Spec;
        return spec?.MenuTitle?.Resolve(Globals.Language)??spec?.Title??(mode switch
        {"Normal"=>"世界推演","Sublimation"=>"升华之路","Teach"=>"教程","Story"=>"故事模式","Slot"=>"混沌乐园",_=>mode});
    }
    private ChoiceRequest SaveDialog(string requestId,string mode,SaveInfo save,bool replace)
    {
        string T(string cn,string tw,string en,string ja)=>new GuiText(cn,tw,en,ja).Resolve(Globals.Language);
        var title=replace?T("替换存档","替換存檔","Replace save","セーブを上書き"):T("已有存档","已有存檔","Saved game","セーブデータ");
        var options=replace?new[]{
            new ChoiceOption("Keep",T("保留并返回","保留並返回","Keep and return","残して戻る")),
            new ChoiceOption("Replace",T("替换并新开","替換並新開","Replace and start","上書きして開始"))}:
            new[]{new ChoiceOption("Continue",T("继续游戏","繼續遊戲","Continue","続きから")),
                new ChoiceOption("New",T("新游戏","新遊戲","New game","はじめから"))};
        string progress=save.Level>0?"　·　"+T("地图进度 ","地圖進度 ","Map level ","マップ進行度 ")+save.Level:"";
        string message=DisplayMode(mode)+progress+(string.IsNullOrWhiteSpace(save.CreatedTime)?"":"　·　"+save.CreatedTime)+"\n"+
            (replace?T("开始新冒险会覆盖这份存档，此操作无法撤销。","開始新冒險會覆蓋這份存檔，此操作無法撤銷。",
                "Starting a new adventure permanently replaces this save.","新たな冒険を始めると、このセーブは元に戻せません。"):
                T("要继续上次的冒险吗？","要繼續上次的冒險嗎？","Continue your adventure?","前回の冒険を続けますか？"));
        return new ChoiceRequest(requestId,World.HostAccess.Runtime,title,options,allowReselect:false,allowInspection:false)
            .AsDialog(message,replace);
    }
    private ChoiceRequest IndexedDialog(ModePlan plan,AdventureSaveSummary slot,bool create)
    {
        string T(string cn,string tw,string en,string ja)=>new GuiText(cn,tw,en,ja).Resolve(Globals.Language);
        string start=T("开新档","開新檔","New game","新しく始める");
        var options=create?new[]{
            new ChoiceOption("Keep",T("返回","返回","Back","戻る")),new ChoiceOption("Start",start)}:
            new[]{new ChoiceOption("Continue",T("继续游戏","繼續遊戲","Continue","続きから")),new ChoiceOption("New",start)};
        string message=!create?slot.Status==AdventureSaveStatus.Backup?
            T("主档无法读取。要从备份继续游戏吗？","主檔無法讀取。從備份繼續嗎？","Continue from the backup?","予備のデータから再開しますか？"):
            T("地图进度 ","地圖進度 ","Map level ","マップ進行度 ")+slot.Progress+"\n"+
            T("要继续上次的冒险吗？","要繼續上次的冒險嗎？","Continue your adventure?","前回の冒険を続けますか？"):
            (slot.Status switch{
                AdventureSaveStatus.Incomplete=>T("上次开局未完成。","上次開局未完成。","The last start was interrupted. ","前回の準備が未完了です。"),
                AdventureSaveStatus.Conflict=>T("无法确定当前存档。","無法確定目前存檔。","The current save is ambiguous. ","現在のデータを特定できません。"),
                AdventureSaveStatus.Incompatible=>T("当前版本无法继续此进度。","目前版本無法繼續此進度。","This save is incompatible. ","現在のバージョンで再開できません。"),
                AdventureSaveStatus.Unreadable=>T("存档无法读取。","存檔無法讀取。","This save cannot be read. ","読み込めません。"),
                _=>""
            })+T("原文件会保留，新档保存成功后将成为当前进度。是否开新档？","原檔會保留，新檔儲存成功後將成為目前進度。是否開新檔？",
                "Keep the original and switch to a new game after the first save?","元のデータを残し、初回保存後に新しい冒険に切り替えますか？");
        return new ChoiceRequest("ModeSave."+plan.Spec.LocalId+(create?".New":".Open"),World.HostAccess.Runtime,
            DisplayMode(plan.ModeId),options,allowReselect:false,allowInspection:false).AsDialog(message,create);
    }
    private Result<Unit> ShowModePrompt(ModeChoiceUI ui,ChoiceRequest dialog,Func<string,Result<Unit>> submit)
    {
        var choices=World.MenuChoices!;
        var request=choices.Request(dialog,submit);
        if(!request.IsSuccess)return Result<Unit>.Failure(request.Error);
        modePrompt?.Dispose();promptOwner=ui;
        var lease=((IChoiceViewLifetime)choices).TrackChoice(request.Value);
        if(!lease.IsSuccess){choices.Cancel(request.Value);return Result<Unit>.Failure(lease.Error);}
        modePrompt=lease.Value;return Result<Unit>.Success(Unit.Value);
    }
    private ModeChoiceUI? promptOwner;
    private IDisposable? modePrompt;

    private void CloseModePrompt(ModeChoiceUI? owner)
    {
        if(!ReferenceEquals(owner,promptOwner))return;
        modePrompt?.Dispose();modePrompt=null;promptOwner=null;
    }

    private void ChooseMode(ModeChoiceUI ui,string id)
    {
        var choices=World.MenuChoices;
        var mode=World.Lookup(id);
        if(!ReferenceEquals(current,this)||ui==null||!ui.isActiveAndEnabled||!ui.canClick||mode==null||
            choices==null||choices.HasPendingInput||IsRemote)return;
        if(World.Indexed(mode))
        {
            try{var result=ChooseIndexed(ui,mode);if(!result.IsSuccess)ExplainStart(result.Error.Message);}
            catch(Exception ex){ExplainStart(SelectionFailed(id,ex).Error.Message);}
            return;
        }
        var saves=SavedModes(id);
        if(saves.Count==0){ui.CreateNewSave(id);return;}
        if(saves.Count!=1||!saves[0].Valid)
        {ExplainStart("该模式有重复、损坏或归属待核实的存档，已保留原件。");return;}
        var original=saves[0];
        Result<Unit> Prompt(bool replace)
        {
            var dialog=SaveDialog("ModeSave."+mode.Spec.LocalId+(replace?".Replace":".Open"),id,original.Save,replace);
            return ShowModePrompt(ui,dialog,selected=>{
                if(selected=="Keep")return Result<Unit>.Success(Unit.Value);
                if(ui==null||!ui.isActiveAndEnabled||!ui.canClick||IsRemote||!ReferenceEquals(current,this)||World.Lookup(id)==null)
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"模式选择已关闭。");
                var live=SavedModes(id);
                if(live.Count!=1||!live[0].Valid||live[0].Stamp!=original.Stamp)
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"存档已经改变，请重新选择模式。");
                if(selected=="New")return Prompt(true);
                if(selected=="Continue"){ModeChoiceUI.beforeSave[id]=live[0].Save;ui.ReturnGame(id);}
                else if(replace&&selected=="Replace")
                {replacementStamp=original.Stamp;try{ui.CreateNewSave(id);}finally{replacementStamp=null;}}
                return Result<Unit>.Success(Unit.Value);
            });
        }
        var opened=Prompt(false);if(!opened.IsSuccess)ExplainStart(opened.Error.Message);
    }
}
