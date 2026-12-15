using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private readonly Dictionary<(SessionAccess Owner,string Id),(Func<Result<ConfiguredOpening?>> Read,Subscription Lease)> openingProfiles=new();
    internal sealed class OpeningAttempts
    {
        private readonly Dictionary<string,int> rejected=new(StringComparer.Ordinal);
        internal string Intent(string key)=>rejected.TryGetValue(key,out int n)?
            AtomicFileStore.Key(key+"/retry/"+n.ToString(System.Globalization.CultureInfo.InvariantCulture)):key;
        internal void Finish(string? key,OperationStatus status)
        {
            if(key==null||status is not (OperationStatus.Rejected or OperationStatus.Cancelled))return;
            rejected.TryGetValue(key,out int n);rejected[key]=checked(n+1);
        }
        internal void Clear()=>rejected.Clear();
    }
    private readonly OpeningAttempts attempts=new();
    private bool ordinaryRoleRestored;
    private bool? replicaWorld;
    private static string RandomOpeningSlot(string save,string player,StartSlot slot,IEnumerable<string> roster)
    {
        var options=roster.OrderBy(i=>i,StringComparer.Ordinal).ToArray();
        if(options.Length==0)throw new InvalidOperationException("随机开局没有可用选项。");
        long roll=Convert.ToInt64(AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{save,player,slot.ToString()})).Substring(0,15),16);
        return options[roll%options.Length];
    }
    internal Result<bool> SubmitConfigured(ScopeRef lobby)
    {
        try
        {
            if(openingProfiles.Count==0&&randomOption==null||IsRemote&&(ordinaryRoleRestored||replicaWorld==false)||!IsRemote&&(!NativeModes.ConfirmedWorld||native?.OrdinaryRestored(host.LocalPlayer.Id)==true))return Result<bool>.Success(true);
            if(!host.HasLocalPlayer)return Result<bool>.Failure(CoreErrorCode.SourceUnavailable,"尚未取得本人身份。");
            if(!OrdinaryLobby(lobby)||IsRemote&&(!replicaWorld.HasValue||transport==null||
                ordinaryRoom!=transport.CurrentMembership.RoomId+"/"+transport.CurrentMembership.Generation+"/"+Save))
                return Result<bool>.Success(false);
            CheckChangedProfiles();
            var profiles=openingProfiles.Where(p=>p.Key.Owner.IsActive).Select(p=>
            {
                bool skip=Skipping(lobby,p.Key);
                if(!skip&&notifiers.TryGetValue(p.Key,out var handler))
                {
                    Result<Unit> prepared;
                    try{prepared=handler.Prepare();}
                    catch(Exception error){p.Key.Owner.ReportCallback("opening.prepare",error);throw new ProfileFailure(p.Key,"准备开局方案失败，请重试。");}
                    if(!prepared.IsSuccess)throw new ProfileFailure(p.Key,prepared.Error.Message);
                }
                using var guard=ExecutionGuard.Restrict(p.Key.Owner);
                var read=skip?Result<ConfiguredOpening?>.Success(null):p.Value.Read();
                if(!read.IsSuccess)throw new ProfileFailure(p.Key,read.Error.Message);
                return (p.Key.Owner,p.Key.Id,Profile:read.Value,Source:OrdinaryOrderSource.From(p.Key.Owner,p.Key.Id));
            }).ToArray();
            var enabled=profiles.Where(p=>p.Profile!=null).ToArray();
            if(enabled.Length>1)return Result<bool>.Failure(CoreErrorCode.Conflict,"多个模块提供了启用的本人开局方案。");

            string player=host.LocalPlayer.Id;
            pendingLoadout=enabled.Length==0?null:(enabled[0].Owner,enabled[0].Profile!,player,Save);
            if(randomOption==null||!randomOption.Owner.IsActive)return Result<bool>.Success(true);
            var old=OrdinaryFor(player);
            randomOption.Resume(old);
            var source=OrdinaryOrderSource.From(randomOption.Owner,RandomProfile);
            var choice=randomOption.Enabled(lobby)?randomOption.Choice():new OrdinaryStartChoice();
            bool withdraw=choice.Career==null&&choice.Familiar==null;
            if(withdraw&&old?.OwnedBy(source)!=true)return Result<bool>.Success(true);
            if(IsRemote&&!ordinaryReplicaEditable)return Result<bool>.Success(false);
            string? selection=withdraw?null:randomOption.Identity;
            if(old?.OwnedBy(source)==true&&old.Selection==selection)return Result<bool>.Success(true);
            string intent=AtomicFileStore.Key(JsonConvert.SerializeObject(new object?[]{Save,player,source.Provider,
                source.Module,RandomProfile,selection,withdraw,old?.Revision??0}));
            if(ordinaryPending.HasValue)return Result<bool>.Success(false);
            var result=new OrdinaryBound(this,randomOption.Owner).SubmitOwned(lobby,Save,old?.Revision??0,choice,attempts.Intent(intent),RandomProfile,selection,withdraw,intent);
            return result.IsSuccess?Result<bool>.Success(result.Value==null):Result<bool>.Failure(result.Error);
        }
        catch(ProfileFailure failure)
        {
            if(notifiers.TryGetValue(failure.Key,out var notify)&&host.HasLocalPlayer&&OrdinaryLobby(lobby))
                InformBlocked(lobby,failure,notify.Notify);
            return Result<bool>.Failure(CoreErrorCode.SourceUnavailable,failure.Message);
        }
        catch(Exception ex){return Result<bool>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
    }
    private sealed partial class OrdinaryBound
    {
        public Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>> ReadCatalog()
        {
            var check=access.CheckRead(access.Runtime);if(!check.IsSuccess)return Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>>.Failure(check.Error);
            try{return Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>>.Success(OrdinaryStartCatalog.Read(true));}
            catch(Exception ex){return Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
        }
        public Result<IDisposable> RegisterProfile(string id,Func<Result<ConfiguredOpening?>> readOwnProfile)
        {
            var check=access.CheckControl();if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
            if(!Id(id)||readOwnProfile==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"开局配置来源无效。");
            var key=(access,id);
            if(world.openingProfiles.TryGetValue(key,out var prior))return prior.Read==readOwnProfile?Result<IDisposable>.Success(prior.Lease):Result<IDisposable>.Failure(CoreErrorCode.Conflict,"同一配置来源已经注册。");
            var sub=new Subscription(()=>{
                world.openingProfiles.Remove(key);if(world.notifiers.TryGetValue(key,out var handler))handler.Lease.Dispose();
                if(world.skipOpening is {} exception&&exception.Owner==access&&exception.Id==id)world.skipOpening=null;
            });
            world.openingProfiles.Add(key,(readOwnProfile,sub));access.OnClose(sub.Dispose);
            return Result<IDisposable>.Success(sub);
        }
    }
}
