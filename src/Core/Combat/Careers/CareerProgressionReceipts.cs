using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class RankHistory
        {
            public string Room="",Player="",Track="",Career="",Branch="";public long Members;public RankAdvance Advance=null!;
            internal CareerRankReceipt Public()=>new CareerRankReceipt(Track,new OwnerRef(OwnerKind.Player,Player),Career,Branch,
                Advance.Operation,Advance.Step,Advance.Before,Advance.After,Advance.CapsBefore,Advance.CapsAfter);
        }
        private IDisposable? rankHistoryProjection;
        private readonly Dictionary<(ScopeRef Scope,string Id),RankHistory> rankHistory=new Dictionary<(ScopeRef,string),RankHistory>();
        private static RankAccount? StoredRankAccount(string member,string track)
        {
            var save=Data.Save.GameSaveManager.GetNowSave();
            if(save?.roleTable==null||!save.roleTable.ContainsKey(member)||save.GameVars==null||!save.GameVars.TryGetValue(RankStorage(track,member),out var raw))return null;
            var account=JsonConvert.DeserializeObject<RankAccount>(raw);
            if(account==null||account.Schema!=1||account.Player!=member||account.Track!=track||account.Advances==null||!ValidId(account.Career)||!ValidId(account.Branch))
                throw new FormatException("Invalid original progression account.");
            return account;
        }
        private static bool ValidRankHistory(string id,RankHistory h)=>h.Advance!=null&&Guid.TryParseExact(h.Advance.Operation,"N",out _)&&h.Advance.Step>0&&
            h.Advance.CapsBefore?.Length==3&&h.Advance.CapsAfter?.Length==3&&h.Advance.Before>=0&&h.Advance.After>=h.Advance.Before&&h.Advance.After-h.Advance.Before<=1&&
            id==RankHash(h.Track,h.Player,h.Advance.Operation,h.Advance.Step);
        private RankHistory RankHistoryItem(RankAccount account,RankAdvance proof)
        {
            var room=network.CurrentMembership;
            return new RankHistory{Player=account.Player,Track=account.Track,Career=account.Career,Branch=account.Branch,Advance=proof,Room=room.RoomId,Members=room.Generation};
        }
        private Result<CareerRankReceipt> ReadOwnAdvance(SessionAccess owner,ScopeRef adventure,string provider,string track,string play,int step)
        {
            var check=owner.CheckRead(adventure);if(!check.IsSuccess)return Result<CareerRankReceipt>.Failure(check.Error);
            if(adventure.Kind!=ScopeKind.Adventure||!ValidId(provider)||!ValidId(track)||!Guid.TryParseExact(play,"N",out _)||step<1)
                return Result<CareerRankReceipt>.Failure(CoreErrorCode.InvalidInput,"A current adventure, source and original card step are required.");
            string key=provider+"/"+track, id=RankHash(key,owner.LocalPlayer.Id,play,step);
            try
            {
                if(IsFieldAuthority&&StoredRankAccount(owner.LocalPlayer.Id,key) is RankAccount account&&account.Advances.TryGetValue(id,out var proof))
                {
                    var row=RankHistoryItem(account,proof);
                    if(!ValidRankHistory(id,row))throw new FormatException("The saved advancement is incomplete.");
                    return Result<CareerRankReceipt>.Success(row.Public());
                }
                var room=network.CurrentMembership;
                if(!IsFieldAuthority&&rankHistory.TryGetValue((adventure,id),out var remote)&&remote.Room==room.RoomId&&remote.Members==room.Generation&&
                    remote.Player==owner.LocalPlayer.Id)return Result<CareerRankReceipt>.Success(remote.Public());
                return Result<CareerRankReceipt>.Failure(CoreErrorCode.SourceUnavailable,"No original progression receipt for this player.");
            }
            catch(Exception error){return Result<CareerRankReceipt>.Failure(CoreErrorCode.SourceUnavailable,error.GetBaseException().Message);}
        }
        private void ConfigureRankHistory()
        {
            rankHistoryProjection=network.RegisterMemberProjection("Adventure.ProgressionReceipts.v1",(scope,member)=>{
                var rows=new Dictionary<string,string>();
                if(scope.Kind!=ScopeKind.Adventure||!IsFieldAuthority)return rows;
                foreach(string key in rankTracks.Keys)
                {
                    try
                    {
                        var account=StoredRankAccount(member,key);if(account==null)continue;
                        foreach(var p in account.Advances)
                        {
                            var row=RankHistoryItem(account,p.Value);
                            if(ValidRankHistory(p.Key,row))rows[p.Key]=JsonConvert.SerializeObject(row);
                        }
                    }
                    catch(Exception e){RankWarn(scope,key+"/"+member+" "+e.GetBaseException().Message);}
                }
                return rows;
            },(scope,delta)=>{
                var room=network.CurrentMembership;if(scope.Kind!=ScopeKind.Adventure||!room.Connected||room.IsHost)return;
                foreach(var p in delta)
                {
                    if(p.Value==null){rankHistory.Remove((scope,p.Key));continue;}
                    var row=JsonConvert.DeserializeObject<RankHistory>(p.Value);
                    if(row!=null&&row.Room==room.RoomId&&row.Members==room.Generation&&row.Player==room.LocalMember&&ValidRankHistory(p.Key,row))rankHistory[(scope,p.Key)]=row;
                }
            });
        }
    }
}
