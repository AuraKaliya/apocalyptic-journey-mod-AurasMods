using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class RoundRule
        {
            internal string Buff="",Career="",Provider="",Version="";internal long Revision;
            internal string[] Grants=Array.Empty<string>();
            internal readonly Dictionary<SessionAccess,Action<ICareerNextTurnBuff>> Holders=new Dictionary<SessionAccess,Action<ICareerNextTurnBuff>>();
        }
        private sealed class RoundBuff
        {
            internal ScriptExecutor Script=null!;internal IStatusManager Unit=null!;internal ScopeRef Battle;internal RoundRule Rule=null!;
            internal bool Handled;
        }
        private readonly Dictionary<string,RoundRule> roundRules=new Dictionary<string,RoundRule>(StringComparer.Ordinal);
        private readonly Dictionary<ScriptExecutor,RoundBuff> roundBuffs=new Dictionary<ScriptExecutor,RoundBuff>();
        private sealed partial class WorldReader : ICareerRoundEndBuffApi
        {
            public Result<Revision> RegisterNextTurnBuff(string career,string buff,string version,Action<ICareerNextTurnBuff> callback)
                =>world.DefineRoundBuff(owner,career,buff,version,null,callback);
            public Result<Revision> UpdateNextTurnBuff(string career,string buff,string version,Revision expect,Action<ICareerNextTurnBuff> callback)
                =>world.DefineRoundBuff(owner,career,buff,version,expect,callback);
            public Result<Revision> RegisterRoundEndBuff(string career,string buff,string version,IReadOnlyList<string> grants)
                =>ChangeRoundEndBuff(career,buff,version,null,grants);
            public Result<Revision> UpdateRoundEndBuff(string career,string buff,string version,Revision expected,IReadOnlyList<string> grants)
                =>ChangeRoundEndBuff(career,buff,version,expected,grants);
            private Result<Revision> ChangeRoundEndBuff(string career,string buff,string version,Revision? expected,IReadOnlyList<string> grants)
            {
                if(grants==null||grants.Count==0||grants.Count>32||grants.Any(id=>!ValidId(id))||grants.Distinct(StringComparer.Ordinal).Count()!=grants.Count)
                    return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"A round-end grant needs unique status identities.");
                var original=grants.ToArray();
                return world.DefineRoundBuff(owner,career,buff,version,expected,turn=>
                {
                    int stacks=turn.Stacks;
                    if(stacks>0)foreach(string id in original)((BuffTurn)turn).Give(id,stacks);
                },original);
            }
            public Result<Unit> WithdrawNextTurnBuff(string buff,Revision expected)
            {
                var permitted=owner.CheckControl();if(!permitted.IsSuccess)return permitted;
                if(!world.roundRules.TryGetValue(buff,out var rule)||rule.Provider!=owner.Provider.Value||!rule.Holders.ContainsKey(owner))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Missing owned buff rule.");
                if(rule.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The original buff rule changed.");
                rule.Holders.Remove(owner);
                if(rule.Holders.Count==0){world.roundRules.Remove(buff);world.UnbindRecurring(rule);}
                return Result<Unit>.Success(Unit.Value);
            }
        }
        private Result<Revision> DefineRoundBuff(SessionAccess owner,string career,string id,string version,Revision? expected,Action<ICareerNextTurnBuff> callback,string[]? grants=null)
        {
            var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
            if(callback==null||!ValidId(id)||!ValidId(version)||!declarations.TryGetValue(career,out var d)||!d.Handlers.ContainsKey(owner)||!d.Spec.Buffs.Contains(id))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"The next-turn hook requires an owned registered buff.");
            grants??=Array.Empty<string>();
            roundRules.TryGetValue(id,out var rule);
            if(expected.HasValue&&(rule==null||!rule.Holders.ContainsKey(owner)||rule.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"Buff rule revision changed.");
            if(rule!=null&&(rule.Provider!=owner.Provider.Value||!expected.HasValue&&(rule.Career!=career||rule.Version!=version||!rule.Grants.SequenceEqual(grants))))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"An incompatible original buff declaration exists.");
            if(rule==null||rule.Version!=version||rule.Career!=career||!rule.Grants.SequenceEqual(grants))
            {
                var previous=rule;
                if(previous!=null)UnbindRecurring(previous);
                roundRules[id]=rule=new RoundRule{Buff=id,Provider=owner.Provider.Value,Career=career,Version=version,Revision=++fieldRegistration,Grants=grants};
                if(previous!=null)foreach(var holder in previous.Holders.Keys.Where(x=>x.IsActive))OwnRoundBuff(holder,rule,callback);
            }
            OwnRoundBuff(owner,rule,callback);
            adoptRoundBuffs=true;return Result<Revision>.Success(new Revision(rule.Revision));
        }
        private void OwnRoundBuff(SessionAccess owner,RoundRule rule,Action<ICareerNextTurnBuff> callback)
        {
            if(rule.Holders.ContainsKey(owner))return;
            rule.Holders.Add(owner,callback);
            owner.OnClose(()=>
            {
                rule.Holders.Remove(owner);
                if(rule.Holders.Count==0&&roundRules.TryGetValue(rule.Buff,out var live)&&ReferenceEquals(live,rule))
                {roundRules.Remove(rule.Buff);UnbindRecurring(rule);}
            });
        }
        private void ObserveRoundBuff(ScriptExecutor script,CareerMoment moment)
        {
            if(moment==CareerMoment.BuffCleared){if(roundBuffs.TryGetValue(script,out var previous))DropRoundBuff(previous);return;}
            if(!roundRules.TryGetValue(script.Id,out var rule)||roundBuffs.ContainsKey(script)||cards.Current is not ScopeRef battle||script.Self==null)return;
            var native=script.Self.GetBuff(rule.Buff);
            if(native==null||!ReferenceEquals(native.scriptExecutor,script)||!IsLocalBuffOwner(script.Self)||knownRoundBuffs.TryGetValue(native,out _))return;
            knownRoundBuffs.Add(native,new object());
            var bound=new RoundBuff{Script=script,Unit=script.Self,Battle=battle,Rule=rule};
            roundBuffs.Add(script,bound);
            string point=rule.Grants.Length==0?"StartRound":"EndRound";
            EventCenter.Instance.AddEventListener(point+bound.Unit.InstanceId,(Action)(()=>ConsumeRoundBuff(bound)),bound,EventDispose.OnFightEnd);
        }
        private void ConsumeRoundBuff(RoundBuff bound)
        {
            if(bound.Handled||bound.Rule.Grants.Length>0&&!OwnRoundEnd(bound)||!IsLocalBuffOwner(bound.Unit)||!scopes.IsLive(bound.Battle)||!cards.Current.Equals(bound.Battle)||
                FightManager.Instance?.statuses==null||!FightManager.Instance.statuses.TryGetValue(bound.Unit.InstanceId,out var current)||!ReferenceEquals(current,bound.Unit)||
                !ReferenceEquals(bound.Unit.GetBuff(bound.Rule.Buff)?.scriptExecutor,bound.Script))return;
            var holder=bound.Rule.Holders.FirstOrDefault(x=>x.Key.IsActive);if(holder.Value==null){DropRoundBuff(bound);return;}
            int? due=null;
            if(bound.Rule.Grants.Length==0&&bound.Unit.fatherObject is FightPlayer or OtherPlayer&&
                opening is {} w&&w.Scope.Equals(bound.Battle)&&ReferenceEquals(w.Turn,NativeTurn.GetValue(w.Fight)))
            {
                if(!w.Before.TryGetValue(bound,out int old)||old<=0)return;
                w.Before.Remove(bound);
                due=Math.Min(old,bound.Unit.GetBuff(bound.Rule.Buff).buffConfig.Level);
            }
            bound.Handled=true;var turn=new BuffTurn(this,bound,holder.Key){Due=due};
            try{holder.Value(turn);}catch(Exception error){Diag.For(log, "career.next-buff-failed")?.Write(("unit", bound.Unit.InstanceId), ("buff", bound.Rule.Buff), ("reason", error.GetBaseException()));}
            finally
            {
                turn.Ended=true;
                if(bound.Rule.Grants.Length==0&&!turn.Remainder)DropRoundBuff(bound);
                else bound.Handled=false;
            }
        }
        private sealed class BuffTurn:ICareerNextTurnBuff
        {
            private readonly CareerRuleService world;private readonly RoundBuff original;private readonly SessionAccess owner;internal bool Ended,Remainder;internal int? Due;
            internal BuffTurn(CareerRuleService world,RoundBuff original,SessionAccess owner){this.world=world;this.original=original;this.owner=owner;}
            private void Check()
            {
                if(Ended||!owner.CheckWrite(original.Battle).IsSuccess||!world.IsLocalBuffOwner(original.Unit)||
                    !ReferenceEquals(original.Unit.GetBuff(original.Rule.Buff)?.scriptExecutor,original.Script)||!ReferenceEquals(original.Script.Self,original.Unit))
                    throw new InvalidOperationException("The original next-turn buff or its authority has ended.");
            }
            public int Stacks {get{Check();return Due??(ReferenceEquals(world.deliveringRound,original)?world.deliveringStacks:original.Unit.GetBuff(original.Rule.Buff).buffConfig.Level);}}
            public int MaximumHealth {get{Check();return original.Unit.MaxHp;}}
            private void WithOriginal(Action effect)
            {
                Check();var script=original.Script;var previous=script.Object.ToArray();var status=script.status;
                try{script.SetStatus(new[]{original.Unit});script.status=null;effect();}
                finally{script.Object.Clear();script.Object.AddRange(previous);script.status=status;}
            }
            public void Damage(int amount,string damageType){if(amount>0)WithOriginal(()=>original.Script.Damage(amount.ToString(System.Globalization.CultureInfo.InvariantCulture),damageType));}
            public void SkipTurn(){WithOriginal(()=>original.Script.ChangeRound());}
            internal void Give(string id,int stacks){WithOriginal(()=>original.Script.AddBuff(id,stacks.ToString(System.Globalization.CultureInfo.InvariantCulture)));}
            public void Remove()
            {
                Check();
                var current=original.Unit.GetBuff(original.Rule.Buff).buffConfig;
                if(Due is int n&&current.Level>n){current.Level-=n;Remainder=true;}
                else WithOriginal(()=>original.Script.RemoveBuff(original.Rule.Buff));
            }
        }
        private void UnbindRecurring(RoundRule rule)
        {
            if(rule.Grants.Length==0)return;
            foreach(var binding in roundBuffs.Values.Where(b=>ReferenceEquals(b.Rule,rule)).ToArray())
            {
                var held=binding.Unit.GetBuff(rule.Buff);
                if(held!=null&&ReferenceEquals(held.scriptExecutor,binding.Script))knownRoundBuffs.Remove(held);
                DropRoundBuff(binding);
            }
        }
        private void DropRoundBuff(RoundBuff item){roundBuffs.Remove(item.Script);EventCenter.Instance?.Clear(item);}
        private void ReleaseRoundBuffs(ScopeRef scope){ForgetRoundEnds(scope);foreach(var b in roundBuffs.Values.Where(b=>b.Battle.Equals(scope)).ToArray())DropRoundBuff(b);}
    }
}
