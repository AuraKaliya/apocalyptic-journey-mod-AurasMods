using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;

namespace Aura.Core.Companions
{
    internal interface ICompanionHost
    {
        IReadOnlyDictionary<string,string> Active();
        Result<Unit> CanAdd(OwnerRef player,string definition);
        string Add(OwnerRef player,string definition);
    }

    internal sealed partial class CompanionProjectionService
    {
        private readonly ScopeCatalog scopes;
        private readonly OperationCoordinator operations;
        private readonly Func<ScopeRef,Result<CombatSnapshot>> snapshot;
        private readonly Dictionary<(ScopeRef Battle,string Id,long Generation),CompanionProjection> known=new Dictionary<(ScopeRef,string,long),CompanionProjection>();
        private readonly Dictionary<(ScopeRef Battle,OperationId Operation),CompanionProjection> created=new Dictionary<(ScopeRef,OperationId),CompanionProjection>();
        private ICompanionHost? native;
        internal readonly Aura.Core.Combat.AutoStrategies Strategies=new();

        internal CompanionProjectionService(ScopeCatalog scopes,OperationCoordinator operations,Func<ScopeRef,Result<CombatSnapshot>> snapshot,ICompanionHost? native=null)
        {this.scopes=scopes;this.operations=operations;this.snapshot=snapshot;this.native=native;scopes.Released+=CloseScope;}
        internal void AttachNative(){native??=new NativeCompanions(this,ObserveOwner);EntryCardScript.Current=this;}
        internal ICompanionProjectionApi Bind(SessionAccess access)=>new Api(this,access);
        internal void Close(){if(ReferenceEquals(EntryCardScript.Current,this))EntryCardScript.Current=null;scopes.Released-=CloseScope;CloseDevelopment();(native as IDisposable)?.Dispose();known.Clear();created.Clear();native=null;}
        private void ObserveOwner(string id,string definition,string owner)
        {
            var battles=scopes.OfKind(ScopeKind.Battle);
            if(battles.Count!=1||string.IsNullOrWhiteSpace(owner))return;
            var capture=snapshot(battles[0]);if(!capture.IsSuccess)return;
            var unit=capture.Value.Units.FirstOrDefault(x=>x.InstanceId==id);
            if(unit==null)return;
            var key=(battles[0],id,unit.Unit.Generation);
            if(!known.ContainsKey(key))known[key]=new CompanionProjection(unit.Unit,definition,new OwnerRef(OwnerKind.Player,owner),unit.Owner,null,null);
        }
        private void CloseScope(ScopeRef scope)
        {
            CloseBattleState(scope);
            foreach(var key in known.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())known.Remove(key);
            foreach(var key in created.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())created.Remove(key);
        }
        private Result<IReadOnlyList<CompanionProjection>> Read(SessionAccess access,ScopeRef battle)
        {
            var health=access.CheckRead(battle);if(!health.IsSuccess)return Result<IReadOnlyList<CompanionProjection>>.Failure(health.Error);
            if(battle.Kind!=ScopeKind.Battle||native==null)return Result<IReadOnlyList<CompanionProjection>>.Failure(CoreErrorCode.SourceUnavailable,"No active companion roster.");
            var state=snapshot(battle);if(!state.IsSuccess)return Result<IReadOnlyList<CompanionProjection>>.Failure(state.Error);
            var roster=native.Active();var result=new List<CompanionProjection>();
            foreach(var unit in state.Value.Units)
            {
                if(!roster.TryGetValue(unit.InstanceId,out string definition)&&!HasState(unit.Unit))continue;
                var key=(battle,unit.InstanceId,unit.Unit.Generation);
                known.TryGetValue(key,out var previous);
                var item=Presentation(unit,definition??unit.Name,previous);
                known[key]=item;result.Add(item);
            }
            return Result<IReadOnlyList<CompanionProjection>>.Success(result.AsReadOnly());
        }
        private sealed class Api:ICompanionProjectionApi
        {
            private readonly CompanionProjectionService world;private readonly SessionAccess access;
            internal Api(CompanionProjectionService world,SessionAccess access){this.world=world;this.access=access;}
            public Result<IReadOnlyList<CompanionProjection>> GetUnits(ScopeRef battle)=>world.Read(access,battle);
            public Result<CompanionProjection> GetUnit(CombatUnitRef unit)
            {
                if(unit==null)return Result<CompanionProjection>.Failure(CoreErrorCode.InvalidInput,"A battle unit is required.");
                var rows=GetUnits(unit.Battle);if(!rows.IsSuccess)return Result<CompanionProjection>.Failure(rows.Error);
                var match=rows.Value.FirstOrDefault(x=>x.Unit.InstanceId==unit.InstanceId&&x.Unit.Generation==unit.Generation);
                return match==null?Result<CompanionProjection>.Failure(CoreErrorCode.SourceUnavailable,"The unit has retired."):Result<CompanionProjection>.Success(match);
            }
            public Result<StepId> ProjectUnit(IStagingContext transaction,OwnerRef player,string definition,CompanionOrigin origin)
            {
                if(transaction==null||transaction.Scope.Kind!=ScopeKind.Battle||origin==null||player.Kind!=OwnerKind.Player||string.IsNullOrWhiteSpace(definition))
                    return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Expected a battle transaction, owner, definition and origin.");
                if(!access.IsAuthority)return Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"The host owns the native friendly roster.");
                var host=world.native;if(host==null)return Result<StepId>.Failure(CoreErrorCode.SourceUnavailable,"The native roster is not open.");
                var battle=transaction.Scope;var op=transaction.Operation;
                if(world.authority!=null&&host is NativeCompanions)
                {
                    var play=origin.PlayId??Combat.Cards.CombatCardService.CurrentPlayId;
                    var step=origin.EffectStep??Combat.Cards.CombatCardService.CurrentEffectStep;
                    var declaration=new WireUnit{Owner=player.Id,Controller=player.Id,Team=CombatTeam.Players,Side=CombatTeam.Players,Definition=definition,
                        Play=play??"",Step=step??"",OriginIndividual=origin.IndividualId??""};
                    return world.operations.StageNativeStep(access,transaction,"companion/project",()=>host.CanAdd(player,definition),
                        ()=>world.Spawn(battle,op,player,declaration));
                }
                return world.operations.StageNativeStep(access,transaction,"companion/project",()=>host.CanAdd(player,definition),()=>
                {
                    string id=host.Add(player,definition);
                    var rows=GetUnits(battle);
                    var live=rows.IsSuccess?rows.Value.FirstOrDefault(x=>x.Unit.InstanceId==id):null;
                    if(live==null)throw new InvalidOperationException("Native summon did not return a materialized partner.");
                    var result=new CompanionProjection(live.Unit,live.Definition,player,live.Controller,origin,op);
                    world.known[(battle,id,live.Unit.Generation)]=result;world.created[(battle,op)]=result;
                });
            }
            public Result<CompanionProjection> GetProjectionResult(ScopeRef battle,OperationId operation)
            {
                var ok=access.CheckRead(battle);if(!ok.IsSuccess)return Result<CompanionProjection>.Failure(ok.Error);
                return world.created.TryGetValue((battle,operation),out var row)?Result<CompanionProjection>.Success(row):
                    Result<CompanionProjection>.Failure(CoreErrorCode.SourceUnavailable,"Unknown projection in this battle.");
            }
        }
    }
}
