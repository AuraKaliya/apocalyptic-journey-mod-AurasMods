using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;

namespace Aura.Core.Combat.Cards;

internal sealed partial class CombatCardService
{
    internal sealed class Contributions
    {
        private readonly Dictionary<string,Dictionary<string,(SessionAccess Owner,CardContributionView Row)>> entries=new(StringComparer.Ordinal);
        internal long Revision {get;private set;}
        internal bool Any=>entries.Count!=0;
        internal bool Has(string id)=>entries.ContainsKey(id);
        internal CardContributionView[] List(string id)=>entries.TryGetValue(id,out var rows)
            ?rows.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value.Row).ToArray():Array.Empty<CardContributionView>();
        private static string Key(SessionAccess owner,string local)=>RegistrationData.StepKey(owner.Provider,local);
        private static bool Same(CardContribution a,CardContribution b)=>a.Kind==b.Kind && a.Source==b.Source &&
            a.Value==b.Value && a.Lifetime==b.Lifetime;
        internal Result<Unit> Check(string id,SessionAccess owner,string local,CardContribution? spec,Revision? expected)
        {
            if(!RegistrationData.IsName(local) || spec!=null && (string.IsNullOrWhiteSpace(spec.Source) ||
                string.IsNullOrWhiteSpace(spec.Value) || !Enum.IsDefined(typeof(CardContributionKind),spec.Kind) ||
                !Enum.IsDefined(typeof(CardContributionLifetime),spec.Lifetime)))
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"贡献需要有效身份、来源、值和期限。");
            if(!entries.TryGetValue(id,out var rows)||!rows.TryGetValue(Key(owner,local),out var old))
                return expected.HasValue||spec==null?CostLedger.Fail(CoreErrorCode.SourceUnavailable,"原贡献不存在。"):CostLedger.Ok();
            if(old.Owner!=owner)return CostLedger.Fail(CoreErrorCode.NotAuthorized,"只允许原登记模块修改。");
            if(expected.HasValue)return expected.Value.Value==old.Row.Revision.Value?CostLedger.Ok():
                CostLedger.Fail(CoreErrorCode.StaleRevision,"贡献已更新。");
            return spec!=null && Same(spec,old.Row.Spec)?CostLedger.Ok():CostLedger.Fail(CoreErrorCode.Conflict,"请按原贡献修订显式更新。");
        }
        internal void Set(string id,SessionAccess owner,string local,CardContribution? spec,OperationId operation)
        {
            if(!entries.TryGetValue(id,out var rows))entries.Add(id,rows=new(StringComparer.Ordinal));
            var key=Key(owner,local);
            if(spec==null){rows.Remove(key);if(rows.Count==0)entries.Remove(id);Revision++;return;}
            if(rows.TryGetValue(key,out var old)&&Same(old.Row.Spec,spec))return;
            rows[key]=(owner,new CardContributionView(owner.Provider,owner.Module,operation,new Revision(++Revision),spec));
        }
        internal string[] Release(Func<SessionAccess,CardContribution,bool> remove)
        {
            var changed=new List<string>();
            foreach(var pair in entries.ToArray())
            {
                var expired=pair.Value.Where(x=>remove(x.Value.Owner,x.Value.Row.Spec)).Select(x=>x.Key).ToArray();
                if(expired.Length==0)continue;
                foreach(var key in expired)pair.Value.Remove(key);
                if(pair.Value.Count==0)entries.Remove(pair.Key);
                Revision++;changed.Add(pair.Key);
            }
            return changed.ToArray();
        }
    }

    private readonly HashSet<SessionAccess> contributionOwners=new();
    private void TrackOwner(SessionAccess owner)
    {
        if(!contributionOwners.Add(owner))return;
        owner.OnClose(()=>
        {
            contributionOwners.Remove(owner);
            foreach(var b in battles.Values.ToArray())
                foreach(var id in b.Properties.Release((o,_)=>o==owner))native?.RefreshProperties(id);
        });
    }
    internal void ExpireTurn()
    {
        if(Current is not ScopeRef scope || !battles.TryGetValue(scope,out var b))return;
        foreach(var id in b.Properties.Release((_,s)=>s.Lifetime==CardContributionLifetime.Turn))native?.RefreshProperties(id);
    }
    internal Contributions? ActiveProperties=>Current is ScopeRef scope && battles.TryGetValue(scope,out var b) && b.Properties.Any?b.Properties:null;

    private sealed partial class Bound : ICardInstanceApi
    {
        public Result<CardIdentity> GetIdentity(BattleCardRef card)=>world.Query(access,card.Battle,card.Owner,(b,board)=>
        {
            var item=board.Cards.Concat(board.BetweenZones).FirstOrDefault(c=>c.Id==card.InstanceId);
            if(item==null)return Result<CardIdentity>.Failure(CoreErrorCode.SourceUnavailable,"本场未找到该原件。");
            var copy=b.Mutations.Values.FirstOrDefault(m=>m.Kind==CardMutationKind.Copy && m.ResultInstance==card.InstanceId);
            var adventures=world.scopes.OfKind(ScopeKind.Adventure);
            string? origin=world.native?.ProvenOrigin(card.InstanceId);
            return Result<CardIdentity>.Success(new CardIdentity(card,item.Definition,
                origin!=null && adventures.Count==1?new AdventureCardRef(adventures[0],card.Owner,origin):null,
                copy!=null?new BattleCardRef(card.Battle,card.Owner,copy.SourceInstance):null,copy?.Operation,new Revision(b.Revision)));
        });

        public Result<IReadOnlyList<CardContributionView>> ListContributions(BattleCardRef card)=>
            world.Query(access,card.Battle,card.Owner,(b,board)=>board.Cards.Concat(board.BetweenZones).Any(c=>c.Id==card.InstanceId)
                ?Result<IReadOnlyList<CardContributionView>>.Success(b.Properties.List(card.InstanceId))
                :Result<IReadOnlyList<CardContributionView>>.Failure(CoreErrorCode.SourceUnavailable,"本场未找到该原件。"));

        public Result<StepId> SetContribution(IStagingContext stage,BattleCardRef card,CardContribution spec,Revision? expected=null)=>
            spec==null?Result<StepId>.Failure(CoreErrorCode.InvalidInput,"缺少贡献声明。"):ChangeProperty(stage,card,spec.LocalId,spec,expected);
        public Result<StepId> RemoveContribution(IStagingContext stage,BattleCardRef card,string localId,Revision expected)=>
            ChangeProperty(stage,card,localId,null,expected);
        private Result<StepId> ChangeProperty(IStagingContext stage,BattleCardRef card,string local,CardContribution? spec,Revision? expected)
        {
            if(stage==null||string.IsNullOrWhiteSpace(card.InstanceId)||!stage.Scope.Equals(card.Battle))return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"原操作与目标战斗不一致。");
            return world.Stage(access,stage,card.Owner,null,"contribution/"+card.InstanceId+"/"+local,
                (b,board)=>board.Find(card.InstanceId) is { Zone:not CardZone.Removed }
                    ?b.Properties.Check(card.InstanceId,access,local,spec,expected)
                    :CostLedger.Fail(CoreErrorCode.SourceUnavailable,"实牌已失效。"),
                (b,_)=>{
                    if(spec!=null)world.native?.EnsurePropertyHooks();
                    world.TrackOwner(access);
                    b.Properties.Set(card.InstanceId,access,local,spec,stage.Operation);
                },()=>world.native?.RefreshProperties(card.InstanceId));
        }
    }
}
