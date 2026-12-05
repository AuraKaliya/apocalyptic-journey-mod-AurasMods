using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class ShieldOffer
        {
            internal CombatUnitRef Target=null!;internal CareerShieldClaim State=null!;
            internal int Percent;internal bool Settling;
        }
        private readonly Dictionary<(ScopeRef Scope,string Id),ShieldOffer> shieldOffers=new Dictionary<(ScopeRef,string),ShieldOffer>();
        private readonly Dictionary<(ScopeRef Scope,string Id),CareerShieldClaim> knownShields=new Dictionary<(ScopeRef,string),CareerShieldClaim>();
        private IDisposable? shieldProjection;
        private sealed partial class WorldReader
        {
            public Result<IReadOnlyList<CareerShieldClaim>> GetShieldClaims(ScopeRef scope)
            {
                var read=owner.CheckRead(scope);if(!read.IsSuccess)return Result<IReadOnlyList<CareerShieldClaim>>.Failure(read.Error);
                if(scope.Kind!=ScopeKind.Battle)return Result<IReadOnlyList<CareerShieldClaim>>.Failure(CoreErrorCode.InvalidInput,"A battle is required.");
                var source=world.IsFieldAuthority?world.shieldOffers.Select(x=>(x.Key,x.Value.State)):world.knownShields.Select(x=>(x.Key,x.Value));
                return Result<IReadOnlyList<CareerShieldClaim>>.Success(source.Where(x=>x.Key.Scope.Equals(scope)).Select(x=>x.Item2)
                    .OrderBy(x=>x.DueUnixMilliseconds).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray());
            }
            public Result<Unit> ClaimShield(ScopeRef scope,string id)
            {
                var write=owner.CheckControl();if(!write.IsSuccess)return write;
                if(!owner.HasLocalPlayer||!world.scopes.IsLive(scope)||scope.Kind!=ScopeKind.Battle||id==null||id.Length!=64)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"A current local player and original offer are required.");
                if(world.IsFieldAuthority)return world.ClaimNow(scope,owner.LocalPlayer.Id,id);
                var sent=world.commands.SubmitNetworkAction(new NetworkActionRequest<string>(world.system.Provider.Value+"/ClaimCareerShield",1,scope,"shield/"+id,id));
                return sent.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(sent.Error);
            }
        }
        private void ConfigureClaims()
        {
            var command=commands.RegisterNetworkAction<string>(new NetworkActionSpec("ClaimCareerShield",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.Shield.Owner.v1","Career.Shield.Resolve.v1"),c=>ValidateClaim(c.Scope,c.Player.Id,c.Payload),(stage,c)=>
            {
                var queued=transactions.StageNativeStep(system,stage,"career/crystal/"+c.Payload,()=>ValidateClaim(c.Scope,c.Player.Id,c.Payload),()=>
                {var result=ClaimNow(c.Scope,c.Player.Id,c.Payload);if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);});
                return queued.IsSuccess?Result<string>.Success(c.Payload):Result<string>.Failure(queued.Error);
            });
            if(!command.IsSuccess)throw new InvalidOperationException(command.Error.Message);
            shieldProjection=network.RegisterProjection("Combat.CareerShieldClaims.v1",scope=>shieldOffers.Where(k=>k.Key.Scope.Equals(scope)).ToDictionary(k=>k.Key.Id,k=>JsonConvert.SerializeObject(k.Value.State)),
                (scope,changes)=>
                {
                    if(network.CurrentMembership.IsHost)return;
                    foreach(var row in changes)
                    {
                        if(row.Value==null){knownShields.Remove((scope,row.Key));continue;}
                        var offer=JsonConvert.DeserializeObject<CareerShieldClaim>(row.Value);
                        if(offer!=null&&offer.Id==row.Key&&offer.Id.Length==64&&Enum.IsDefined(typeof(ShieldClaimStatus),offer.Status))knownShields[(scope,row.Key)]=offer;
                    }
                    dirtyBoards.Add(scope);
                });
        }
        private void CreateClaim(WorldEffect work,CombatUnitRef target,int percent,int seconds,string step)
        {
            if(!IsFieldAuthority||percent<1||percent>100||seconds<1||seconds>120||!ValidId(step)||!target.Battle.Equals(work.Scope))throw new ArgumentException("Invalid battlefield shield offer.");
            var live=boardEffects!.Bind(system).GetCombatSnapshot(work.Scope).Value.Units.FirstOrDefault(x=>x.InstanceId==target.InstanceId&&x.Unit.Generation==target.Generation&&!x.Dead&&x.CurHp>0);
            if(live==null)return;
            string id=AtomicFileStore.Key(work.Key+"/"+step);if(shieldOffers.ContainsKey((work.Scope,id)))return;
            var state=new CareerShieldClaim(id,work.Rule.Career,live.Name,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+seconds*1000L,ShieldClaimStatus.Available,"",0);
            shieldOffers[(work.Scope,id)]=new ShieldOffer{State=state,Target=target,Percent=percent};dirtyBoards.Add(work.Scope);network.ProjectionsChanged();
        }
        private Result<Unit> ValidateClaim(ScopeRef scope,string player,string id)
        {
            if(!IsFieldAuthority||scope.Kind!=ScopeKind.Battle||!scopes.IsLive(scope)||id==null||!shieldOffers.TryGetValue((scope,id),out var offer))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Original shield offer is unavailable.");
            if(offer.Settling||offer.State.Status!=ShieldClaimStatus.Available||DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()>=offer.State.DueUnixMilliseconds)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The shield has already been issued or has expired.");
            return PlayerBody(scope,player)!=null?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The authenticated combatant is unavailable.");
        }
        private Result<Unit> ClaimNow(ScopeRef scope,string player,string id)
        {
            var ok=ValidateClaim(scope,player,id);if(!ok.IsSuccess)return ok;
            var body=PlayerBody(scope,player);if(body==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Original player left.");
            SettleShield(scope,shieldOffers[(scope,id)],body.Unit,ShieldClaimStatus.Claimed);
            return Result<Unit>.Success(Unit.Value);
        }
        private void SettleShield(ScopeRef scope,ShieldOffer offer,CombatUnitRef target,ShieldClaimStatus status)
        {
            if(offer.Settling||offer.State.Status!=ShieldClaimStatus.Available)return;offer.Settling=true;
            int actual=0;
            try
            {
                var unit=boardEffects!.Bind(system).GetCombatSnapshot(scope).Value.Units.FirstOrDefault(u=>u.InstanceId==target.InstanceId&&u.Unit.Generation==target.Generation&&!u.Dead&&u.CurHp>0);
                if(unit==null||!FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var native))status=ShieldClaimStatus.Cancelled;
                else{int before=native.Defend;int delta=(int)Math.Min(int.MaxValue,Math.Max(1L,(long)unit.MaxHp*offer.Percent/100));native.Defend=(int)Math.Min(int.MaxValue,(long)before+delta);actual=native.Defend-before;}
            }
            catch(Exception e){status=ShieldClaimStatus.NeedsReconciliation;log("event=career.shield-needs-reconciliation id="+offer.State.Id+" reason="+e.GetBaseException().Message);}
            var prior=offer.State;offer.State=new CareerShieldClaim(prior.Id,prior.Career,prior.Target,prior.DueUnixMilliseconds,status,target.InstanceId,actual);
            offer.Settling=false;dirtyBoards.Add(scope);network.ProjectionsChanged();
            log("event=career.shield-settled id="+prior.Id+" unit="+target.InstanceId+" actual="+actual+" status="+status);
        }
        private void TickClaims()
        {
            if(!IsFieldAuthority)return;long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach(var p in shieldOffers.Where(x=>x.Value.State.Status==ShieldClaimStatus.Available&&x.Value.State.DueUnixMilliseconds<=now).ToArray())
                SettleShield(p.Key.Scope,p.Value,p.Value.Target,ShieldClaimStatus.TimedOut);
        }
        private void ReleaseClaims(ScopeRef scope)
        {foreach(var k in shieldOffers.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())shieldOffers.Remove(k);foreach(var k in knownShields.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())knownShields.Remove(k);}
        private void CloseClaims(){shieldProjection?.Dispose();shieldOffers.Clear();knownShields.Clear();}
    }
}
