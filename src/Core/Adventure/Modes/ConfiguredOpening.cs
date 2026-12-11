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
    private bool ordinaryRoleRestored;
    private bool? replicaWorld;
    private static string RandomOpeningSlot(string save,string player,StartSlot slot,IEnumerable<string> roster)
    {
        var options=roster.OrderBy(i=>i,StringComparer.Ordinal).ToArray();
        if(options.Length==0)throw new InvalidOperationException("随机开局没有可用选项。");
        long roll=Convert.ToInt64(AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{save,player,slot.ToString()})).Substring(0,15),16);
        return options[roll%options.Length];
    }
    internal Result<bool> SubmitConfigured(ScopeRef lobby,string nativeCareer)
    {
        try
        {
            if(openingProfiles.Count==0||IsRemote&&(ordinaryRoleRestored||replicaWorld==false)||!IsRemote&&(!NativeModes.ConfirmedWorld||native?.OrdinaryRestored(host.LocalPlayer.Id)==true))return Result<bool>.Success(true);
            var profiles=openingProfiles.Where(p=>p.Key.Owner.IsActive).Select(p=>
            {
                using var guard=ExecutionGuard.Restrict(p.Key.Owner);
                var read=p.Value.Read();if(!read.IsSuccess)throw new InvalidOperationException(read.Error.Message);
                return (p.Key.Owner,p.Key.Id,Profile:read.Value,Source:OrdinaryOrderSource.From(p.Key.Owner,p.Key.Id));
            }).ToArray();
            var enabled=profiles.Where(p=>p.Profile!=null).ToArray();
            if(enabled.Length>1)return Result<bool>.Failure(CoreErrorCode.Conflict,"多个模块提供了启用的本人开局方案。");
            if(!host.HasLocalPlayer)return Result<bool>.Failure(CoreErrorCode.SourceUnavailable,"尚未取得本人身份。");
            if(!OrdinaryLobby(lobby))return Result<bool>.Success(enabled.Length==0);
            string player=host.LocalPlayer.Id;
            var old=OrdinaryFor(player);
            bool withdraw=enabled.Length==0;
            var source=withdraw?profiles.FirstOrDefault(p=>old?.OwnedBy(p.Source)==true):enabled[0];
            if(source.Owner==null)return Result<bool>.Success(true);
            if(IsRemote&&!ordinaryReplicaEditable)return Result<bool>.Success(false);
            string career=source.Profile?.Career??nativeCareer;
            if(career==OrdinaryStartChoice.Random)career=old?.RandomCareer??RandomOpeningSlot(Save,player,StartSlot.Career,OrdinaryStartCatalog.Read(true)[StartSlot.Career].Select(c=>c.Id));
            OrdinaryStartChoice choice;
            using(ExecutionGuard.Restrict(source.Owner))
                choice=source.Profile?.ForCareer(career)??new OrdinaryStartChoice();
            if(choice.Career!=source.Profile?.Career)return Result<bool>.Failure(CoreErrorCode.InvalidInput,"当前角色与方案不符。");
            string? selection=withdraw?null:AtomicFileStore.Key(JsonConvert.SerializeObject(new object?[]{
                source.Profile!.Revision,choice.Career,choice.Familiar,choice.Deck,choice.Relics}));
            if(!withdraw&&old?.OwnedBy(source.Source)==true&&old.Selection==selection)return Result<bool>.Success(true);
            string intent=AtomicFileStore.Key(JsonConvert.SerializeObject(new object?[]{Save,player,source.Source.Provider,
                source.Source.Module,source.Id,selection,withdraw,old?.Revision??0}));
            if(ordinaryPending.HasValue)return Result<bool>.Success(false);
            var result=new OrdinaryBound(this,source.Owner).SubmitOwned(lobby,Save,old?.Revision??0,choice,intent,source.Id,selection,withdraw);
            return result.IsSuccess?Result<bool>.Success(result.Value==null):Result<bool>.Failure(result.Error);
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
            var sub=new Subscription(()=>world.openingProfiles.Remove(key));
            world.openingProfiles.Add(key,(readOwnProfile,sub));access.OnClose(sub.Dispose);
            return Result<IDisposable>.Success(sub);
        }
    }
}
