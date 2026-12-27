using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class AuthorityRule
        {
            internal string Career="",Version="",Buff="",Card="",Provider="";internal long Revision;
            internal HashSet<string> OwnerStatuses=new HashSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<SessionAccess,Action<ICareerAuthorityTurn>> Holders=new Dictionary<SessionAccess,Action<ICareerAuthorityTurn>>();
        }
        private sealed class WorldEffect
        {
            internal ScopeRef Scope;internal AuthorityRule Rule=null!;internal string Member="",Action="",Key="",Definition="",Room="";
            internal long Membership;internal int Effect;internal CombatUnitRef Unit=null!;internal CareerAuthorityMoment Moment;internal BattleFieldSnapshot Field=null!;
            internal SessionAccess Owner=null!;internal Action<ICareerAuthorityTurn> Handler=null!;
            internal bool HandCondition;
            internal Action? AfterSource;
            internal ActorCardFrame? Seat;
            internal OriginalOwnerFrame? OriginalOwner;
        }
        private sealed class Benefit
        {
            public string Key="",Actor="",Action="",Career="",Step="",Room="";public long Membership,Sequence;public CareerOwnerBenefit Kind;public int Amount;
            public string? OwnerStatus;
        }
        private readonly Dictionary<string,AuthorityRule> authorityRules=new Dictionary<string,AuthorityRule>(StringComparer.Ordinal);
        private readonly Queue<WorldEffect> worldEffects=new Queue<WorldEffect>();
        private readonly HashSet<(ScopeRef Scope,string Key)> originalEffects=new HashSet<(ScopeRef,string)>();
        private readonly Dictionary<(ScopeRef Scope,string Rule,string Member,long Body,string Name),int> combatValues=new Dictionary<(ScopeRef,string,string,long,string),int>();
        private readonly Dictionary<(ScopeRef Scope,string Key),Benefit> benefits=new Dictionary<(ScopeRef,string),Benefit>();
        private readonly Dictionary<(ScopeRef Scope,string Key),Benefit> benefitInbox=new Dictionary<(ScopeRef,string),Benefit>();
        private readonly HashSet<(ScopeRef Scope,string Key)> deliveredBenefits=new HashSet<(ScopeRef,string)>();
        private readonly Dictionary<(ScopeRef Scope,string Play),(string Actor,IStatusManager Body,string Room,long Generation)> benefitOwners=new Dictionary<(ScopeRef,string),(string,IStatusManager,string,long)>();
        private readonly Dictionary<(ScopeRef Scope,string Play,string Career),FrozenField> benefitExecutors=new Dictionary<(ScopeRef,string,string),FrozenField>();
        private readonly Dictionary<(ScopeRef Scope,string Room,long Generation,string Actor),long> benefitOffered=new Dictionary<(ScopeRef,string,long,string),long>();
        private readonly Dictionary<(ScopeRef Scope,string Room,long Generation,string Actor),long> benefitReceived=new Dictionary<(ScopeRef,string,long,string),long>();
        private bool pumpingWorld;
        private IDisposable? benefitProjection;
        private sealed partial class WorldReader
        {
            public Result<Revision> RegisterAuthorityRules(string career,string version,string buff,string card,Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses)
                =>world.DefineAuthority(owner,career,version,buff,card,null,handler,ownerStatuses);
            public Result<Revision> UpdateAuthorityRules(string career,string version,string buff,string card,Revision expected,Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses)
                =>world.DefineAuthority(owner,career,version,buff,card,expected,handler,ownerStatuses);
            public Result<Unit> WithdrawAuthorityRules(string career,Revision expected)
            {
                var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
                if(!world.authorityRules.TryGetValue(career,out var r)||r.Provider!=owner.Provider.Value)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Missing owned authority rule.");
                if(r.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Original authority declaration changed.");
                world.authorityRules.Remove(career);return Result<Unit>.Success(Unit.Value);
            }
        }
        private Result<Revision> DefineAuthority(SessionAccess owner,string career,string version,string buff,string card,Revision? expected,Action<ICareerAuthorityTurn> handler,string[] statuses)
        {
            var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
            if(handler==null||!ValidId(version)||!declarations.TryGetValue(career,out var d)||!d.Handlers.ContainsKey(owner)||!d.Spec.Buffs.Contains(buff)||
                !d.Spec.Cards.Concat(d.Spec.Skills).Contains(card)||statuses==null||statuses.Length>256||statuses.Distinct().Count()!=statuses.Length||statuses.Any(s=>!d.Spec.Buffs.Contains(s)))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Authority rules require their own registered source card, career and statuses.");
            authorityRules.TryGetValue(career,out var r);
            if(expected.HasValue&&(r==null||r.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"Authority declaration changed.");
            bool same=r!=null&&r.Provider==owner.Provider.Value&&r.Buff==buff&&r.Card==card&&r.Version==version&&r.OwnerStatuses.SetEquals(statuses);
            if(r!=null&&!same&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"Different authority declaration already registered.");
            if(!same)authorityRules[career]=r=new AuthorityRule{Career=career,Version=version,Buff=buff,Card=card,Provider=owner.Provider.Value,Revision=++fieldRegistration,OwnerStatuses=new HashSet<string>(statuses,StringComparer.Ordinal)};
            var rule=r!;
            if(!rule.Holders.ContainsKey(owner)){rule.Holders.Add(owner,handler);owner.OnClose(()=>{rule.Holders.Remove(owner);if(rule.Holders.Count==0&&authorityRules.TryGetValue(career,out var current)&&ReferenceEquals(current,rule))authorityRules.Remove(career);});}
            return Result<Revision>.Success(new Revision(rule.Revision));
        }
        private void RememberBenefitOwner(ScopeRef scope,string action)
        {
            var body=FightPlayer.Instance?.Status;if(body==null||benefitOwners.ContainsKey((scope,action)))return;
            var room=network.CurrentMembership;benefitOwners[(scope,action)]=(scopes.LocalPlayer.Id,body,room.RoomId,room.Generation);
            if(RoleTable.Instance?.Career?.scriptExecutor is not ScriptExecutor native||!ReferenceEquals(native.Self,body))return;
            foreach(var rules in authorityRules.Values)
            {
                if(!declarations.TryGetValue(rules.Career,out var declaration))continue;
                var holder=declaration.Handlers.FirstOrDefault(h=>h.Key.IsActive&&rules.Holders.ContainsKey(h.Key));
                if(holder.Value!=null)benefitExecutors[(scope,action,rules.Career)]=new FrozenField{Source=holder.Key,
                    Active=Ensure(declaration,native),Executor=native,Actor=scopes.LocalPlayer.Id,Room=room.RoomId,Membership=room.Generation};
            }
        }
        private CombatUnitSnapshot? PlayerBody(ScopeRef scope,string member)
        {
            var world=boardEffects!.Bind(system).GetCombatSnapshot(scope);if(!world.IsSuccess||FightManager.Instance?.statuses==null)return null;
            var matches=world.Value.Units.Where(u=>!u.Dead&&u.CurHp>0&&FightManager.Instance.statuses.TryGetValue(u.InstanceId,out var native)&&
                (member==scopes.LocalPlayer.Id&&ReferenceEquals(native,FightPlayer.Instance?.Status)||
                 native.fatherObject is OtherPlayer&&Aura.Core.Companions.NativeCompanions.SeatCareer(native)==null&&
                     (u.Owner?.Id==member||u.InstanceId==member))).ToArray();
            return matches.Length==1?matches[0]:null;
        }
        private void AfterWorldAction(ScopeRef scope,string member,string action)
        {
            foreach(var r in authorityRules.Values.ToArray())AdmitWorld(scope,member,action,0,r.Career,r.Card,CareerAuthorityMoment.AfterAction,FieldSlot(scope).State);
        }
        private void AfterSeatAction(ActorCardFrame seat)
        {
            if(!IsFieldAuthority||!seat.Live())return;
            foreach(var r in authorityRules.Values.ToArray())
                if((seat.Actor.GetBuff(r.Buff)?.buffConfig?.Level??0)>0)
                    AdmitWorld(seat.Battle,seat.Actor.InstanceId,seat.Action,0,r.Career,r.Card,CareerAuthorityMoment.AfterAction,
                        FieldSlot(seat.Battle).State,seat:seat);
            PumpWorldEffects();
        }
        private void AdmitWorld(ScopeRef scope,string member,string action,int step,string career,string definition,CareerAuthorityMoment moment,BattleFieldSnapshot field,bool handCondition=false,ActorCardFrame? seat=null,Action? afterSource=null)
        {
            if(!authorityRules.TryGetValue(career,out var r))return;
            string key=AtomicFileStore.Key(JsonConvert.SerializeObject(new{r.Provider,career,member,action,step,moment}));
            if(originalEffects.Contains((scope,key)))return;
            var holder=r.Holders.FirstOrDefault(h=>h.Key.IsActive);if(holder.Value==null)return;
            var body=seat==null?PlayerBody(scope,member):boardEffects!.Bind(system).GetCombatSnapshot(scope).Value.Units
                .SingleOrDefault(u=>u.InstanceId==seat.Actor.InstanceId&&!u.Dead&&u.CurHp>0);
            if(body==null){Diag.For(log, "career.authority-unavailable")?.Write(("original", key), ("reason", "original-combatant-unavailable"));return;}
            originalEffects.Add((scope,key));var room=network.CurrentMembership;
            worldEffects.Enqueue(new WorldEffect{Scope=scope,Rule=r,Member=member,Action=action,Key=key,Definition=definition,Room=room.RoomId,Membership=room.Generation,
                Effect=step,Unit=body.Unit,Moment=moment,Field=field,Owner=holder.Key,Handler=holder.Value,HandCondition=handCondition,AfterSource=afterSource,
                Seat=seat,OriginalOwner=seat==null?OriginalOwnerAt(scope,member,action):null});
        }
        private void PumpWorldEffects()
        {
            if(pumpingWorld)return;
            pumpingWorld=true;try{SettleWorldEffects();}finally{pumpingWorld=false;}
        }
        private void SettleWorldEffects()
        {
            var room=network.CurrentMembership;
            PumpOwnerReports();
            while(worldEffects.Count>0)
            {
                var row=worldEffects.Dequeue();
                if(!IsFieldAuthority||!scopes.IsLive(row.Scope)||row.Room!=room.RoomId||row.Membership!=room.Generation||!row.Owner.IsActive)continue;
                var turn=new AuthorityTurn(this,row);
                try
                {
                    if(turn.Read(row.Unit) is not CombatUnitSnapshot actor||actor.Dead||actor.CurHp<=0)continue;
                    if(row.Moment==CareerAuthorityMoment.AfterAction&&turn.OwnerStatus(row.Rule.Buff)<=0)continue;
                    row.Handler(turn);
                    row.AfterSource?.Invoke();
                }
                catch(Exception error){Diag.For(log, "career.world-effect-failed")?.Write(("original", row.Key), ("reason", error.GetBaseException()));}
                finally{turn.Closed=true;}
            }
            foreach(var x in benefitInbox.OrderBy(p=>p.Value.Sequence).ToArray())
            {
                var benefit=x.Value;var seat=(x.Key.Scope,benefit.Room,benefit.Membership,benefit.Actor);
                if(room.RoomId!=benefit.Room||room.Generation!=benefit.Membership||!scopes.IsLive(x.Key.Scope)||scopes.LocalPlayer.Id!=benefit.Actor)
                {benefitInbox.Remove(x.Key);Diag.For(log, "career.benefit-cancelled")?.Write(("original", benefit.Key), ("reason", "original-room-or-recipient-ended"));continue;}
                benefitReceived.TryGetValue(seat,out long previous);
                if(benefit.Sequence<=previous){benefitInbox.Remove(x.Key);continue;}
                if(benefit.Sequence!=previous+1||!benefitOwners.ContainsKey((x.Key.Scope,benefit.Action)))continue;
                benefitInbox.Remove(x.Key);benefitReceived[seat]=benefit.Sequence;ApplyBenefit(x.Key.Scope,benefit);
            }
        }
        private sealed partial class AuthorityTurn:ICareerAuthorityTurn,IBoundedShieldClaimTurn,ICareerElementTurn
        {
            private readonly CareerRuleService world;internal readonly WorldEffect Work;internal bool Closed;private int index;
            private readonly ICombatEffectsApi effects;
            internal AuthorityTurn(CareerRuleService world,WorldEffect row){this.world=world;Work=row;effects=world.boardEffects!.Bind(row.Owner);}
            private void Check()
            {
                if(Closed||!world.IsFieldAuthority||!Work.Owner.CheckWrite(Work.Scope).IsSuccess||!world.scopes.IsLive(Work.Scope)||
                    Work.Seat is {} seat&&(!seat.Live()||!FightManager.Instance.statuses.TryGetValue(Work.Member,out var live)||!ReferenceEquals(live,seat.Actor)))
                    throw new InvalidOperationException("The initiating host battle window ended.");
            }
            private int pendingMaximum;
            public int ProjectedMaximumHealth=>(int)Math.Min(int.MaxValue,(long)Actor.MaxHp+pendingMaximum);
            public int Element(Aura.Core.Api.Content.PublishedResourceRef program,CombatUnitRef target,string incoming,int damage,bool wholeSide,string step,
                Action<CombatUnitRef,string,bool,string> reacted)
            {
                Check();
                if(!ValidId(step)||damage<0||!program.Id.Provider.Equals(Work.Owner.Provider)||reacted==null)
                    throw new ArgumentException("无效的原始元素命中或规则来源。");
                return world.companionOrigins.ResolveElement(this,Work.Owner,program,target,incoming,damage,wholeSide,step,reacted);
            }
            public CareerAuthorityMoment Moment=>Work.Moment;
            public string Definition=>Work.Definition;
            public string Action=>Work.Action;
            public bool OriginalHandCondition=>Work.HandCondition;
            public BattleFieldSnapshot Field=>Work.Field;
            public bool HasCareer{get{Check();return (Work.Seat!=null?Work.Seat.Effect?.Invoke()?.Career:world.NativeCareer(Work.Member))==Work.Rule.Career;}}
            public int Magic
            {
                get
                {
                    Check();
                    if(Work.Seat!=null)return Work.Seat.Strength;
                    RoleTable? role=null;if(Work.Member==world.scopes.LocalPlayer.Id)role=RoleTable.Instance;else GameServer.Instance?.RoleTables?.TryGetValue(Work.Member,out role);
                    var vars=Work.Member==world.scopes.LocalPlayer.Id&&FightManager.Instance?.TempVarsMap?.Count>0?FightManager.Instance.TempVarsMap:role?.VarsMap;
                    return vars!=null&&vars.TryGetValue("Strength",out int n)?Math.Max(0,n):0;
                }
            }
            public CombatUnitSnapshot Actor=>Read(Work.Unit)??throw new InvalidOperationException("Original actor has retired.");
            public IReadOnlyList<CombatUnitSnapshot> Enemies(){Check();return effects.GetCombatSnapshot(Work.Scope).Value.Units.Where(u=>u.Team==CombatTeam.Enemies&&!u.Dead&&u.CurHp>0).ToArray();}
            public CombatUnitSnapshot? Read(CombatUnitRef unit){Check();if(!unit.Battle.Equals(Work.Scope))return null;
                return effects.GetCombatSnapshot(Work.Scope).Value.Units.FirstOrDefault(u=>u.InstanceId==unit.InstanceId&&u.Unit.Generation==unit.Generation);}
            internal CombatSettlement Issue(CombatUnitRef target,CombatEffectKind kind,int value,string type,bool all=false)
            {
                Check();if(value<0||Read(target)==null)throw new InvalidOperationException("Original target generation or amount is unavailable.");
                var id="career-world/"+Work.Key+"/"+(++index);
                var request=new CombatEffectRequest(kind,Work.Unit,target,Work.Definition,value,type,Work.Key,all);
                var applied=effects.Submit(Work.Scope,id,new[]{request});
                if(!applied.IsSuccess||!applied.Value.Complete||applied.Value.Segments.Count!=1||applied.Value.Segments[0].Outcome==CombatOutcome.Uncertain)
                    throw new InvalidOperationException(applied.IsSuccess?"The original combat segment requires reconciliation.":applied.Error.Message);
                return applied.Value.Segments[0];
            }
            public void Damage(CombatUnitRef target,int amount,string type="Normal"){if(amount>0)Issue(target,CombatEffectKind.Damage,amount,type);}
            private bool OwnerTarget(CombatUnitRef target,string id)=>target.InstanceId==Work.Unit.InstanceId&&target.Generation==Work.Unit.Generation&&target.Battle.Equals(Work.Scope)&&Work.Rule.OwnerStatuses.Contains(id);
            public int OwnerStatus(string id)
            {
                Check();
                if(Work.Seat!=null)return LiveOwnerStatus(id);
                if(Work.Rule.OwnerStatuses.Contains(id)&&Work.OriginalOwner is OriginalOwnerFrame original)
                {
                    if(original.Values.TryGetValue((Work.Rule.Career,id),out int frozen))return frozen;
                    throw new InvalidOperationException("The initiating card has no matched owner status observation: "+id);
                }
                if(Work.Rule.OwnerStatuses.Contains(id)&&(Work.Moment==CareerAuthorityMoment.AfterAction||Guid.TryParseExact(Work.Action,"N",out _)))
                    throw new InvalidOperationException("The initiating card's original owner status evidence is unavailable.");
                return LiveOwnerStatus(id);
            }
            private int LiveOwnerStatus(string id)
            {
                if(Work.Rule.OwnerStatuses.Contains(id)&&Work.Member!=world.scopes.LocalPlayer.Id&&world.ownerLevels.TryGetValue((Work.Scope,Work.Unit.Generation,Work.Rule.Provider,id),out var state))
                    return world.ObserveOwnerMirror(state,Actor.Buffs.FirstOrDefault(b=>b.Id==id)?.Level??0);
                return Actor.Buffs.FirstOrDefault(b=>b.Id==id)?.Level??0;
            }
            private void ChangeOwner(string id,int delta,bool clear)
            {
                Check();if(!ReadOwnerLimit(id,out int max))throw new InvalidOperationException("The original native status limit is unavailable.");
                int frozen=OwnerStatus(id),originAfter=clear?0:(int)Math.Max(0,Math.Min(max,(long)frozen+delta));
                int adjustment=originAfter-frozen,live=LiveOwnerStatus(id),after=(int)Math.Max(0,Math.Min(max,(long)live+adjustment));
                if(Work.OriginalOwner!=null)Work.OriginalOwner.Values[(Work.Rule.Career,id)]=originAfter;
                if(Work.Seat!=null||Work.Member==world.scopes.LocalPlayer.Id)
                {
                    int actual=after-live;
                    if(actual!=0)Issue(Work.Unit,actual>0?CombatEffectKind.AddBuff:CombatEffectKind.RemoveBuff,Math.Abs(actual),id);
                    return;
                }
                if(after!=live)
                {
                    string step="status."+(++index);var anchor=AtomicFileStore.Key(Work.Key+"/"+step);
                    world.ownerLevels[(Work.Scope,Work.Unit.Generation,Work.Rule.Provider,id)]=new IssuedOwnerStatus{Anchor=anchor,Amount=after,NativeLimit=max,Subject=Work.Member};
                    PushBenefit(CareerOwnerBenefit.Power,after,step,id);
                }
            }
            public void AddBuff(CombatUnitRef target,string id,int amount){if(amount<=0)return;if(OwnerTarget(target,id))ChangeOwner(id,amount,false);else Issue(target,CombatEffectKind.AddBuff,amount,id);}
            public void RemoveBuff(CombatUnitRef target,string id,int amount,bool all=false){if(amount<=0&&!all)return;if(OwnerTarget(target,id))ChangeOwner(id,-Math.Max(0,amount),all);else Issue(target,CombatEffectKind.RemoveBuff,amount,id,all);}
            public int State(string name){Check();return world.combatValues.TryGetValue((Work.Scope,Work.Rule.Career,Work.Member,Work.Unit.Generation,name),out int value)?value:0;}
            public void SetState(string name,int value){Check();if(!ValidId(name))throw new InvalidOperationException("Invalid private battle field.");world.combatValues[(Work.Scope,Work.Rule.Career,Work.Member,Work.Unit.Generation,name)]=value;}
            public string Pick(string name,IReadOnlyList<string> choices)
            {
                Check();if(!ValidId(name)||choices==null||choices.Count==0||choices.Distinct().Count()!=choices.Count)throw new InvalidOperationException("Empty or duplicate original candidate.");
                var owner=OwnerRef.System;var random=world.streams.Bind(Work.Owner);var ops=world.transactions.Bind(Work.Owner);
                string identity=Work.Rule.Career+"/"+name;ulong seed=ulong.Parse(AtomicFileStore.Key(Work.Scope.InstanceId+"/"+identity).Substring(0,16),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                var stream=random.OpenStream(Work.Scope,owner,identity,seed,null).Value;
                var begin=ops.BeginOperation(new OperationRequest(Work.Scope,"career-roll/"+Work.Key+"/"+(++index),owner,"career.world-roll",JsonConvert.SerializeObject(choices))).Value;
                DrawReceipt roll;
                if(begin.Transaction is IWriteTransaction tx)
                {
                    try{var version=random.SetPool(stream,random.Read(stream).Value.PoolRevision,choices.Select(x=>new RandomCandidate(x)).ToArray()).Value;
                        roll=random.Draw(tx,new RandomDrawRequest(stream,version,1,true)).Value;var done=ops.Commit(tx).Value;if(done.Status!=OperationStatus.Committed)throw new InvalidOperationException(done.Reason);}
                    catch{ops.Cancel(tx,CancelReason.PrerequisiteLost);throw;}
                }
                else roll=random.GetReceipt(stream,begin.Operation).Value;
                return roll.Failure==null?roll.Candidates.Single():throw new InvalidOperationException(roll.Failure.Message);
            }
            public void GiveOwner(CareerOwnerBenefit kind,int amount,string step)
            {
                Check();if(amount<1||!ValidId(step)||!Enum.IsDefined(typeof(CareerOwnerBenefit),kind))throw new ArgumentException("Invalid original owner benefit.");
                if(Work.Seat is {} seat)
                {
                    switch(kind)
                    {
                        case CareerOwnerBenefit.Power:seat.Energy(amount);break;
                        case CareerOwnerBenefit.Draw:seat.Draw(amount);break;
                        case CareerOwnerBenefit.AdventureHealth:seat.Actor.MaxHp=(int)Math.Min(int.MaxValue,(long)seat.Actor.MaxHp+amount);break;
                        case CareerOwnerBenefit.Shield:seat.Actor.Defend=(int)Math.Min(int.MaxValue,(long)seat.Actor.Defend+amount);break;
                    }
                    return;
                }
                PushBenefit(kind,amount,step,null);
            }
            private void PushBenefit(CareerOwnerBenefit kind,int amount,string step,string? ownerStatus)
            {
                string key=AtomicFileStore.Key(Work.Key+"/"+step);
                if(world.benefits.ContainsKey((Work.Scope,key)))return;
                var seat=(Work.Scope,Work.Room,Work.Membership,Work.Member);world.benefitOffered.TryGetValue(seat,out long previous);
                if(kind==CareerOwnerBenefit.AdventureHealth)pendingMaximum=(int)Math.Min(int.MaxValue,(long)pendingMaximum+amount);
                var item=new Benefit{Key=key,Action=Work.Action,Actor=Work.Member,Room=Work.Room,Membership=Work.Membership,Sequence=checked(previous+1),Career=Work.Rule.Career,Kind=kind,Amount=amount,Step=step,OwnerStatus=ownerStatus};
                world.benefitOffered[seat]=item.Sequence;
                world.benefits[(Work.Scope,key)]=item;if(item.Actor==world.scopes.LocalPlayer.Id)world.benefitInbox[(Work.Scope,key)]=item;
                world.network.ProjectionsChanged();
            }
            public void OpenShieldClaim(CombatUnitRef target,int percent,int seconds,string step){Check();world.CreateClaim(Work,target,percent,seconds,step);}
            public void OpenShieldClaim(CombatUnitRef target,int percent,int seconds,string step,int pendingLimit)
            {Check();world.CreateClaim(Work,target,percent,seconds,step,pendingLimit);}
        }
    }
}
