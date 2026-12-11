using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Capabilities;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Cards;

internal enum PhysicalMove { Discard, Burn, Shuffle }

internal interface IHandCapacityHost
{
    void SetCapacity(int value);
}

internal interface IPhysicalCardHost
{
    Result<AdventureDeckSnapshot> AdventureDeck(AdventureDeckInput input);
    Result<Unit> CanMove(PhysicalMove move,CardMoveInput input);
    void ApplyMove(PhysicalMove move,CardMoveInput input);
}

// Bound to the same card service, access and operation coordinator as the original SDK.
internal interface ICardCommands
{
    Result<SelectedCardReceipt> Select(RequestCardChoice requestChoice,CardCommand<SelectCardPlan> input);
    Result<SelectedCardReceipt> SelectionReceipt(ChoiceLookup lookup);
    Result<StepId> ResolveReplacement(IStagingContext stage,OwnerRef owner,OperationId operation,int? line,string? displaced);
    Result<IDisposable> Observe(CardWatch input,CardSignalKind kind);
    Result<AdventureDeckSnapshot> AdventureDeck(AdventureDeckInput input);
    Result<CardSubmission<T>> Submit<TRequest,T>(string kind,CardCommand<TRequest> input,
        Func<IStagingContext,TRequest,Result<StepId>> stage,Func<ScopeRef,OwnerRef,OperationId,Result<T>> read);
    Result<StepId> StageCapacity(IStagingContext stage,OwnerRef owner,HandCapacityChange request);
    Result<HandCapacityReceipt> GetCapacity(ScopeRef battle,OwnerRef owner,OperationId operation);
    Result<StepId> StageMove(IStagingContext stage,OwnerRef owner,PhysicalMove move,CardMoveInput input);
    Result<CardMovement> GetMovement(ScopeRef battle,OwnerRef owner,OperationId operation);
}

internal sealed partial class CombatCardService
{
    private sealed partial class Bound : ICardCommands
    {
        public Result<AdventureDeckSnapshot> AdventureDeck(AdventureDeckInput input)
        {
            var allowed=access.CheckRead(input.Adventure);
            if(!allowed.IsSuccess)return Result<AdventureDeckSnapshot>.Failure(allowed.Error);
            if(input.Adventure.Kind!=ScopeKind.Adventure || world.scopes.OfKind(ScopeKind.Adventure).Count!=1)
                return Result<AdventureDeckSnapshot>.Failure(CoreErrorCode.ScopeClosed,"需要唯一有效的当前冒险。");
            if(!access.HasLocalPlayer || input.Owner.Kind!=OwnerKind.Player || !input.Owner.Equals(access.LocalPlayer))
                return Result<AdventureDeckSnapshot>.Failure(CoreErrorCode.NotAuthorized,"只能读取本人冒险持牌。");
            return world.Source is IPhysicalCardHost host ? host.AdventureDeck(input) :
                Result<AdventureDeckSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"冒险牌组尚不可读。");
        }

        public Result<CardSubmission<T>> Submit<TRequest,T>(string kind,CardCommand<TRequest> input,
            Func<IStagingContext,TRequest,Result<StepId>> stage,Func<ScopeRef,OwnerRef,OperationId,Result<T>> read)
        {
            var context=world.Context(access,input.Battle,input.Owner);
            if(!context.IsSuccess)return Result<CardSubmission<T>>.Failure(context.Error);
            if(input.Request is null)return Result<CardSubmission<T>>.Failure(CoreErrorCode.InvalidInput,"缺少卡牌请求。");
            var ops=world.operations.Bind(access);
            var start=ops.BeginOperation(new OperationRequest(input.Battle,input.Intent,input.Owner,"Cards."+kind,
                JsonConvert.SerializeObject(input.Request,Formatting.None)));
            if(!start.IsSuccess)return Result<CardSubmission<T>>.Failure(start.Error);
            var op=start.Value.Operation;
            Result<Receipt> receipt;
            if(start.Value.Transaction is { } tx)
            {
                Result<StepId> step;
                try { step=stage(tx,input.Request); }
                catch(Exception ex)
                {
                    access.ReportCapability("Core/Action/Cards."+kind,1,ex);
                    step=Result<StepId>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);
                }
                receipt=step.IsSuccess ? ops.Commit(tx) : world.operations.RejectStaging(access,tx,step.Error);
                // Commit may reject on a changed revision or record an uncertain native write.
                if(!receipt.IsSuccess)
                {
                    var saved=ops.GetOperationResult(op);
                    if(saved.IsSuccess)receipt=saved;
                }
            }
            else receipt=ops.GetOperationResult(op);
            if(!receipt.IsSuccess)return Result<CardSubmission<T>>.Failure(receipt.Error);
            var actual=read(input.Battle,input.Owner,op);
            return Result<CardSubmission<T>>.Success(new CardSubmission<T>(receipt.Value,actual));
        }

        public Result<StepId> StageCapacity(IStagingContext stage,OwnerRef owner,HandCapacityChange request)
        {
            if(world.Source is not IHandCapacityHost host)
                return Result<StepId>.Failure(CoreErrorCode.UnsupportedBoundary,"当前宿主没有手牌容量写入入口。");
            return world.Stage(access,stage,owner,request.Expected,"hand-capacity/"+stage.Operation,
                (_,board)=>ReferenceEquals(world.Source,host) && (long)board.Capacity+request.Delta is >=int.MinValue and <=int.MaxValue
                    ? CostLedger.Ok():CostLedger.Fail(CoreErrorCode.InvalidInput,"原宿主失效或容量变化溢出。"),
                (battle,board)=>
                {
                    int before=board.Capacity;
                    host.SetCapacity(before+request.Delta);
                    var after=world.Read(battle);
                    battle.CapacityChanges[stage.Operation]=new HandCapacityReceipt(stage.Operation,before,request.Delta,
                        after.Capacity,new Revision(battle.Revision));
                });
        }

        public Result<HandCapacityReceipt> GetCapacity(ScopeRef battle,OwnerRef owner,OperationId operation)=>
            world.Query(access,battle,owner,(b,_)=>b.CapacityChanges.TryGetValue(operation,out var result)
                ?Result<HandCapacityReceipt>.Success(result)
                :Result<HandCapacityReceipt>.Failure(CoreErrorCode.SourceUnavailable,"没有该操作的容量变更记录。"));

        public Result<StepId> StageMove(IStagingContext stage,OwnerRef owner,PhysicalMove move,CardMoveInput input)
        {
            if(world.Source is not IPhysicalCardHost host)
                return Result<StepId>.Failure(CoreErrorCode.UnsupportedBoundary,"当前宿主没有该实牌操作。");
            Result<Unit> Check(Battle b,CardBoard board)
            {
                if(!ReferenceEquals(world.Source,host))return CostLedger.Fail(CoreErrorCode.ScopeClosed,"原牌区已关闭。");
                if(move!=PhysicalMove.Shuffle)
                {
                    var card=board.Find(input.InstanceId);
                    if(card==null || card.Zone!=input.Source)return CostLedger.Fail(CoreErrorCode.StaleRevision,"原件已移出指定牌区。");
                    if(input.Source!=CardZone.Hand && (move!=PhysicalMove.Burn ||
                        (input.Source!=CardZone.DrawPile && input.Source!=CardZone.Discard)))
                        return CostLedger.Fail(CoreErrorCode.InvalidInput,"弃置仅接受手牌，焚毁另支持抽牌堆和弃牌堆原件。");
                }
                return host.CanMove(move,input);
            }
            return world.Stage(access,stage,owner,input.Expected,"move/"+stage.Operation,Check,(b,board)=>
            {
                host.ApplyMove(move,input);
                var after=world.Read(b);
                bool shuffle=move==PhysicalMove.Shuffle;
                b.Movements[stage.Operation]=new CardMovement(stage.Operation,shuffle?null:input.InstanceId,
                    shuffle?null:input.Source,shuffle?null:after.Cards.Concat(after.BetweenZones).FirstOrDefault(c=>c.Id==input.InstanceId)?.Zone,new Revision(b.Revision));
            });
        }

        public Result<CardMovement> GetMovement(ScopeRef battle,OwnerRef owner,OperationId operation)=>
            world.Query(access,battle,owner,(b,_)=>b.Movements.TryGetValue(operation,out var value)
                ? Result<CardMovement>.Success(value)
                : Result<CardMovement>.Failure(CoreErrorCode.SourceUnavailable,"原操作没有可核实的移动结果。"));
    }
}
