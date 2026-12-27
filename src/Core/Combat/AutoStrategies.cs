#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Combat;

// Registered at runtime. A single frozen selection is shared by an action and its child requests.
internal sealed class AutoStrategies
{
    internal const string Default="Core/Heuristic";
    internal Tactics.TacticalService? Tactics;
    internal sealed class Choice
    {
        internal readonly SessionAccess? Owner;
        internal readonly Func<AutoDecision,string> Select;
        internal Choice(SessionAccess? owner,Func<AutoDecision,string> select){Owner=owner;Select=select;}
        internal AutoCandidate? Choose(AutoDecision input)
        {
            if(input.Candidates.Count==0)return null;
            if(Owner==null)return Resolve(input,Select(input));
            if(!Owner.IsActive)return null;
            try
            {
                using var guard=ExecutionGuard.Restrict(Owner);
                string id=Select(input);
                return Owner.IsActive?Resolve(input,id):null;
            }
            catch(Exception error){Owner.ReportCallback("combat.auto-strategy",error);return null;}
        }
        private static AutoCandidate? Resolve(AutoDecision query,string id)=>
            query.Candidates.FirstOrDefault(x=>x.Id==id);
    }
    private static readonly Choice builtin=new(null,Heuristic);
    private readonly Dictionary<string,Choice> registered=new(StringComparer.Ordinal);
    private string selected=Default;
    internal Choice Freeze()=>registered.TryGetValue(selected,out var c)&&c.Owner!.IsActive?c:builtin;
    // A retired callback must not undo a different selection made while the action ran.
    internal void Failed(Choice choice)
    {
        if(registered.TryGetValue(selected,out var active)&&ReferenceEquals(choice,active))selected=Default;
    }
    internal IAutoBattleApi Bind(SessionAccess access)=>new Bound(this,access);
    private static string Heuristic(AutoDecision decision)
    {
        // Preserve the producer's order for ties and for choices with no known purpose.
        static int Priority(AutoCandidate x)=>x.Kind switch
        {
            AutoActionKind.EndTurn=>5,
            AutoActionKind.Cancel=>4,
            AutoActionKind.FinishSelection=>0,
            AutoActionKind.Target when x.TargetUse==AutoTargetUse.Offence&&x.Friendly=>2,
            AutoActionKind.Target when x.TargetUse is AutoTargetUse.Healing or AutoTargetUse.Support&&!x.Friendly=>2,
            _ when x.LastEffectSkipped=>3,
            AutoActionKind.UseSkill=>0,
            _=>1
        };
        static double Rank(AutoCandidate x)=>x.Kind switch
        {
            AutoActionKind.Target when x.TargetUse==AutoTargetUse.Healing=>
                x.MaximumHealth>0?(double)x.Health/x.MaximumHealth:1d,
            AutoActionKind.Target when x.TargetUse is AutoTargetUse.Offence or AutoTargetUse.Unspecified=>x.Health,
            AutoActionKind.PlayCard=>x.Cost,
            _=>0
        };
        return decision.Candidates.OrderBy(Priority).ThenBy(Rank).First().Id;
    }
    private sealed class Bound:IAutoBattleApi
    {
        private readonly AutoStrategies host;
        private readonly SessionAccess owner;
        internal Bound(AutoStrategies host,SessionAccess owner)
        {
            this.host=host;this.owner=owner;
            owner.OnClose(()=>{
                foreach(var id in host.registered.Where(x=>x.Value.Owner==owner).Select(x=>x.Key).ToArray())Remove(id);
            });
        }
        private string Key(string local)=>owner.Provider.Value+"/"+local;
        public string Selected=>host.selected;
        public IReadOnlyList<string> Strategies=>host.registered.Keys.Prepend(Default).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        public Result<Unit> Register(string localId,Func<AutoDecision,string> choose)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(string.IsNullOrWhiteSpace(localId)||localId.Contains("/")||choose==null||Key(localId)==Default)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"需要有效的策略标识与选择函数。");
            string key=Key(localId);
            if(host.registered.TryGetValue(key,out var old))
                return old.Owner==owner&&old.Select==choose?ok:Result<Unit>.Failure(CoreErrorCode.Conflict,"已有同名策略。");
            host.registered.Add(key,new Choice(owner,choose));
            return ok;
        }
        public Result<Unit> Select(string strategy)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(!owner.IsAuthority)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"由主机选择自动战斗策略。");
            if(strategy==null||strategy!=Default&&!host.registered.ContainsKey(strategy))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"策略不可用。");
            host.selected=strategy;return ok;
        }
        private void Remove(string key)
        {
            host.registered.Remove(key);
            if(host.selected==key)host.selected=Default;
        }
        public Result<Unit> Unregister(string localId)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            string key=Key(localId);
            if(host.registered.TryGetValue(key,out var old))
            {
                if(old.Owner!=owner)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"只能注销本人注册的策略。");
                Remove(key);
            }
            return ok;
        }
    }
}
