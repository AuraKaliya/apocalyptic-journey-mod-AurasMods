using System;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    internal Func<DataType,string,string> OpeningProvider=(_,_)=>"";
    internal Func<string,bool> RetiredOpeningCard=_=>false;
    private readonly Dictionary<(SessionAccess Owner,string Id),(Func<Result<Unit>> Prepare,Action<StartInterruption> Notify,Subscription Lease)> notifiers=new();
    private readonly HashSet<(SessionAccess Owner,string Id)> changedProfiles=new();
    private void CheckChangedProfiles()
    {
        if(changedProfiles.Count==0)return;
        bool changed=false;
        foreach(var key in changedProfiles)
        {
            if(!key.Owner.IsActive||!notifiers.ContainsKey(key))continue;
            if(skipOpening is {} s&&s.Owner==key.Owner&&s.Id==key.Id)skipOpening=null;
            changed=true;
        }
        changedProfiles.Clear();
        if(changed)native?.RecheckOwnReady("本人的开局方案已变化，请重新准备。");
    }
    private (ScopeRef Lobby,string Save,string Player,SessionAccess Owner,string Id)? skipOpening;
    private sealed class ProfileFailure : Exception
    {
        internal readonly (SessionAccess Owner,string Id) Key;
        internal ProfileFailure((SessionAccess,string) key,string reason):base(reason){Key=key;}
    }
    private bool Skipping(ScopeRef room,(SessionAccess Owner,string Id) key)=>skipOpening is {} s&&
        s.Lobby.Equals(room)&&s.Save==Save&&s.Player==host.LocalPlayer.Id&&s.Owner==key.Owner&&s.Id==key.Id;
    private void InformBlocked(ScopeRef room,ProfileFailure failure,Action<StartInterruption> notify)
    {
        var player=host.LocalPlayer.Id;string save=Save;
        var key=failure.Key;
        Result<Unit> Once()
        {
            var access=key.Owner.CheckControl();if(!access.IsSuccess)return access;
            if(!host.HasLocalPlayer||player!=host.LocalPlayer.Id||Save!=save||!OrdinaryLobby(room)||
                !ConfigurationLobby.Equals(room)||!openingProfiles.ContainsKey(key)||!notifiers.ContainsKey(key))
                return No(CoreErrorCode.ScopeClosed,"原备战房间或本人身份已改变。");
            skipOpening=(room,save,player,key.Owner,key.Id);
            return Ok();
        }
        try{notify(new StartInterruption(room,failure.Message,Once));}
        catch(Exception error){key.Owner.ReportCallback("opening.blocked",error);}
    }

    private sealed partial class OrdinaryBound:IConfiguredStartSupport
    {
        public Result<IDisposable> RegisterPreparation(string profile,Func<Result<Unit>> prepare,Action<StartInterruption> notify)
        {
            var guard=access.CheckControl();if(!guard.IsSuccess)return Result<IDisposable>.Failure(guard.Error);
            var key=(access,profile);
            if(prepare==null||notify==null||!world.openingProfiles.ContainsKey(key))
                return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"开局来源未登记。");
            if(world.notifiers.TryGetValue(key,out var prior))
                return prior.Prepare==prepare&&prior.Notify==notify?Result<IDisposable>.Success(prior.Lease):
                    Result<IDisposable>.Failure(CoreErrorCode.Conflict,"开局来源已有其他监听。");
            var lease=new Subscription(()=>{
                world.notifiers.Remove(key);world.changedProfiles.Remove(key);
                if(world.skipOpening is {} s&&s.Owner==access&&s.Id==profile)world.skipOpening=null;
            });
            world.notifiers[key]=(prepare,notify,lease);
            access.OnClose(lease.Dispose);return Result<IDisposable>.Success(lease);
        }
        public Result<Unit> InvalidateProfile(string profile)
        {
            var check=access.CheckRead(access.Runtime);if(!check.IsSuccess)return check;
            if(!world.notifiers.ContainsKey((access,profile)))return No(CoreErrorCode.SourceUnavailable,"此来源未登记。");
            // An observer only marks its own projection dirty. Native writes run on the next host tick.
            world.changedProfiles.Add((access,profile));return Ok();
        }
        public Result<StartReference> Inspect(StartSlot slot,string id)
        {
            var guard=access.CheckRead(access.Runtime);if(!guard.IsSuccess)return Result<StartReference>.Failure(guard.Error);
            try
            {
                var game=Singleton<GameConfigManager>.Instance;
                var user=Singleton<GameRuntimeData>.Instance;
                if(game==null||user?.UnLockDataConfigs==null||user.UseCardPack==null)
                    return Result<StartReference>.Failure(CoreErrorCode.SourceUnavailable,"目录暂不可读，请稍后核对。");
                var type=slot switch{StartSlot.Career=>DataType.Career,StartSlot.Familiar=>DataType.Partner,
                    StartSlot.Deck=>DataType.Card,StartSlot.Relics=>DataType.Relic,_=>throw new ArgumentOutOfRangeException(nameof(slot))};
                var source=world.OpeningProvider(type,id);
                var row=game.GetTable(type).GetOneById(id);
                if(row==null||!row.TryGetValue("Id",out var actual)||actual!=id)
                    return Result<StartReference>.Success(new StartReference("",source,"",
                        slot==StartSlot.Deck&&world.RetiredOpeningCard(id)?"内容已下架，请替换或移除":"来源未加载或条目已移除，请检查模组"));
                string pack=slot is StartSlot.Deck or StartSlot.Relics?game.GetPackBelong(row):"";
                string reason=user.IsLocked(id)?"尚未解锁":pack!=""&&!GameContentBoundary.EffectivePacks(user).Contains(pack)?
                    "备战未启用卡包 "+pack:"";
                return Result<StartReference>.Success(new StartReference(row.Localize("Name")??id,source,pack,reason));
            }
            catch(Exception ex){return Result<StartReference>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
        }
    }
}
