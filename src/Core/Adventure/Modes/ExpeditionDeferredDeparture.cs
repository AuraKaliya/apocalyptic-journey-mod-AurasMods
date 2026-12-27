using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes;

// Consent is local to the present room, player, map position and precise set
// of outstanding cards. It is never carried over to a resumed room.
internal sealed class ExpeditionDeferredConsent
{
    private readonly Dictionary<string,(string Token,bool Allowed,int Revision)> answers=new(StringComparer.Ordinal);
    internal void Clear()=>answers.Clear();
    internal bool Allowed(string member,string token)=>answers.TryGetValue(member,out var current)&&current.Token==token&&current.Allowed;
    internal string Key(string room,string run,int floor,int level,string member,IEnumerable<ExpeditionDeferredCard> cards)
    {
        answers.TryGetValue(member,out var current);
        return OpeningOrder.Hash(new object[]{room,run,floor,level,member,cards.Select(c=>c.Step).ToArray(),current.Revision});
    }
    internal void Set(string room,string run,int floor,int level,string member,ExpeditionDeferredCard[] cards,bool allowed)
    {
        answers.TryGetValue(member,out var current);
        int revision=checked(current.Revision+1);
        answers[member]=("",false,revision);
        answers[member]=(Key(room,run,floor,level,member,cards),allowed,revision);
    }
}

internal sealed partial class AdventureModeService
{
    internal Result<Unit> ConsentToDeferredExit(string order,string token,bool allow)
    {
        if(!IsRemote||choiceChannel==null||ChoicePending)return No(CoreErrorCode.Conflict,"本次选择尚未就绪。");
        var answer=new ExpeditionAnswer{Order=order,Action="deferred-exit",Target=token,Slot=allow?1:0};
        answer.Intent=OpeningOrder.Hash(new object[]{order,LocalMember,token,answer.Slot});
        var result=choiceChannel.SubmitNetworkAction(new NetworkActionRequest<ExpeditionAnswer>("Core/ExpeditionChoice",1,ActiveScope,
            answer.Intent+"."+Guid.NewGuid().ToString("N"),answer));
        if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        choiceOrder=order;choiceTicket=result.Value;
        return Ok();
    }
}

internal sealed partial class NativeModes
{
    private readonly ExpeditionDeferredConsent deferredConsent=new();
    private string DeferredKey(ExpeditionFloor floor,string player,ExpeditionDeferredCard[] cards)=>
        deferredConsent.Key(World.ExpeditionMembership,floor.Run,floor.Floor,boundMap!.Level,player,cards);
    private string DeferredExitKey(ExpeditionFloor floor,List<ExpeditionDeferredCard>? cards)=>
        OpeningOrder.Hash(new object?[]{World.ExpeditionMembership,floor.Run,floor.Floor,boundMap!.Level,cards?.Select(c=>c.Step).ToArray()});
    private bool MayLeaveDeferred(ExpeditionFloor floor,string[] members)
    {
        var book=ChoiceBook(floor);
        foreach(string member in members.Where(id=>id!=World.LocalMember))
        {
            var cards=book.DeferredFor(member);
            if(cards.Length!=0&&!deferredConsent.Allowed(member,DeferredKey(floor,member,cards)))return false;
        }
        return true;
    }
    private Result<Unit> ChangeDeferredConsent(ExpeditionFloor floor,ExpeditionChoiceBook book,string actor,ExpeditionAnswer answer,bool write)
    {
        var cards=book.DeferredFor(actor);
        if(cards.Length==0||cards[0].Decision!=answer.Order||answer.Slot is not (0 or 1)||actor==World.LocalMember||
            answer.Target!=DeferredKey(floor,actor,cards)||answer.Intent!=OpeningOrder.Hash(new object[]{answer.Order,actor,answer.Target,answer.Slot})||
            World.EncounterBattle!=null||Progress(floor,book).Pending)
            return AdventureModeService.No(CoreErrorCode.StaleRevision,"本人的待领赠牌或队伍进度已改变，请重新查看撤离条件。");
        if(write)
        {
            deferredConsent.Set(World.ExpeditionMembership,floor.Run,floor.Floor,boundMap!.Level,actor,cards,answer.Slot==1);
            World.PublishFinale();
        }
        return AdventureModeService.Ok();
    }
    private bool ShowDeferredConsent(ExpeditionFloor floor)
    {
        var p=remoteProgress;
        if(p.Deferred.Length==0)return false;
        var ui=UIManager.Instance;
        var scope=World.ActiveScope;
        bool allow=!p.DeferredAllowed;
        ui.ShowModalWindow("本人的待领赠牌","尚有 "+p.Deferred.Length+" 张赠牌。腾出空位回到地图可自动补领。"+
            (allow?"同意后，房主可在本节点撤离。撤离后本局结束，未领取的牌只保留撤离记录。":"已同意房主在本节点撤离。可在撤离前撤回同意。"),()=>
        {
            if(!scope.Equals(World.ActiveScope)||remoteProgress.Run!=floor.Run||remoteProgress.DeferredKey!=p.DeferredKey)
            {ui.ShowTip("待领赠牌或队伍进度已改变，请重新确认。");return;}
            var result=World.ConsentToDeferredExit(p.Deferred[0].Decision,p.DeferredKey,allow);
            ui.ShowTip(result.IsSuccess?"已提交，正在等候房主核对。":result.Error.Message);
        },0f,null,true,true,allow?"同意撤离":"撤回同意","取消",true);
        return true;
    }
}
