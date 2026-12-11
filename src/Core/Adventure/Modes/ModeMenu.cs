using System;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Data.Save;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    internal static string DisplayMode(string mode)=>current?.World.Lookup(mode)?.Spec.Title??(mode switch
    {"Normal"=>"世界推演","Sublimation"=>"升华之路","Teach"=>"教程","Story"=>"故事模式","Slot"=>"随机模式",_=>mode});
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
        var saves=SavedModes(id);
        if(saves.Count==0){ui.CreateNewSave(id);return;}
        if(saves.Count!=1||!saves[0].Valid)
        {ExplainStart("该模式有重复、损坏或归属待核实的存档，已保留原件。");return;}
        var original=saves[0];
        Result<Unit> Prompt(bool replace)
        {
            var options=replace?new[]{new ChoiceOption("Keep","保留存档，返回"),new ChoiceOption("Replace","替换并新开")}:
                new[]{new ChoiceOption("Continue","继续游戏"),new ChoiceOption("New","新游戏")};
            string title=replace?"替换【"+mode.Spec.Title+"】的现有存档？":mode.Spec.Title+"　已有存档　"+original.Save.CreatedTime;
            var request=choices.Request(new ChoiceRequest("ModeSave."+mode.Spec.LocalId+(replace?".Replace":".Open"),World.HostAccess.Runtime,title,options,
                allowReselect:false,allowInspection:false),selected=>{
                if(ui==null||!ui.isActiveAndEnabled||!ui.canClick||IsRemote||!ReferenceEquals(current,this)||World.Lookup(id)==null)
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"模式选择已关闭。");
                var live=SavedModes(id);
                if(live.Count!=1||!live[0].Valid||live[0].Stamp!=original.Stamp)
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"存档已经改变，请重新选择模式。");
                if(selected=="New"||selected=="Keep")return Prompt(selected=="New");
                if(selected=="Continue"){ModeChoiceUI.beforeSave[id]=live[0].Save;ui.ReturnGame(id);}
                else if(replace&&selected=="Replace")
                {replacementStamp=original.Stamp;try{ui.CreateNewSave(id);}finally{replacementStamp=null;}}
                return Result<Unit>.Success(Unit.Value);
            });
            if(!request.IsSuccess)return Result<Unit>.Failure(request.Error);
            modePrompt?.Dispose();promptOwner=ui;
            var lease=((IChoiceViewLifetime)choices).TrackChoice(request.Value);
            if(!lease.IsSuccess){choices.Cancel(request.Value);return Result<Unit>.Failure(lease.Error);}
            modePrompt=lease.Value;return Result<Unit>.Success(Unit.Value);
        }
        var opened=Prompt(false);if(!opened.IsSuccess)ExplainStart(opened.Error.Message);
    }
}
