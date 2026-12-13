using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed partial class Turn:ICareerWorldTurn,ICareerUnitTargets,ICareerBuffLimits
        {
            private readonly CareerRuleService host;
            private readonly Active active;
            private readonly ScriptExecutor executor;
            private readonly SessionAccess source;
            private readonly Func<bool>? originalWindow;
            private readonly Records.RecordPerformance? metrics=Records.RecordPerformance.Active;
            private readonly long started=Records.RecordPerformance.Active==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
            private bool closed;
            internal bool Closed
            {
                get=>closed;
                set
                {
                    if(value&&!closed)metrics?.Measured("career/"+active.Rule.Spec.Career+"/"+Moment,started);
                    closed=value;
                }
            }
            public CareerMoment Moment { get; }
            public string Definition { get; }
            public int Debit { get; }
            internal bool? OriginalCareer;
            public bool HasCareer=>OriginalCareer??active.OwnCareer;
            public IReadOnlyCollection<string> CardTags { get; }
            internal Turn(CareerRuleService host,Active active,ScriptExecutor executor,CareerMoment moment,string definition,int debit,IReadOnlyCollection<string>? tags,
                SessionAccess source,Func<bool>? originalWindow=null)
            {this.host=host;this.active=active;this.executor=executor;this.source=source;this.originalWindow=originalWindow;Moment=moment;Definition=definition;Debit=debit;CardTags=tags??Array.Empty<string>();}
            private void Check()
            {
                CheckRead();
                if(Moment==CareerMoment.CardPrepared||!ExecutionGuard.CheckControl().IsSuccess)
                    throw new InvalidOperationException("This callback cannot change battle state.");
            }
            private void CheckRead()
            {
                if(Closed||Thread.CurrentThread.ManagedThreadId!=host.scopes.ThreadId||!source.IsActive||
                    (Moment!=CareerMoment.CardPrepared&&!ExecutionGuard.CheckControl().IsSuccess)||!(originalWindow?.Invoke()??host.Live(active)))
                    throw new InvalidOperationException("The original career callback is unavailable.");
            }
            private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
            private readonly Dictionary<string,IStatusManager> selectedUnits=new Dictionary<string,IStatusManager>(StringComparer.Ordinal);
            public IReadOnlyList<string> GetUnits(CareerTargets group)
            {
                string[] ids=Array.Empty<string>();
                Act(group,()=>{var targets=executor.Object.Where(u=>u!=null).Distinct().ToArray();
                    foreach(var unit in targets)selectedUnits[unit.InstanceId]=unit;
                    ids=targets.Select(u=>u.InstanceId).ToArray();},readOnly:true);
                return Array.AsReadOnly(ids);
            }
            private IStatusManager? OriginalUnit(string id)
            {CheckRead();return selectedUnits.TryGetValue(id,out var u)&&FightManager.Instance?.statuses.TryGetValue(id,out var live)==true&&ReferenceEquals(u,live)?u:null;}
            public int GetStacks(string unit,string buff)
            {
                var body=OriginalUnit(unit);if(body==null)return 0;
                CheckActorResults(new[]{body});
                return Math.Max(0,body.GetBuff(buff)?.buffConfig?.Level??0);
            }
            public void DamageUnit(string unit,int amount)
            {
                Check();var target=OriginalUnit(unit);if(target==null||amount<=0)return;
                var prior=executor.Object.ToArray();var status=executor.status;
                try{executor.SetStatus(new[]{target});executor.status=null;executor.Damage(N(amount));}
                finally{executor.Object.Clear();executor.Object.AddRange(prior);executor.status=status;}
            }
            private void Choose(CareerTargets target)
            {
                CheckRead();
                if(target==CareerTargets.Allies)
                {
                    executor.SetStatus("AllTarget");var enemies=new HashSet<string>(executor.Object.Where(x=>x!=null).Select(x=>x.InstanceId),StringComparer.Ordinal);
                    executor.SetStatus("All");executor.Object.RemoveAll(x=>x==null||enemies.Contains(x.InstanceId));
                    if(!executor.Object.Contains(executor.Self))executor.Object.Add(executor.Self);return;
                }
                string filter=target switch {CareerTargets.Self=>"Self",CareerTargets.All=>"All",CareerTargets.Enemies=>"AllTarget",CareerTargets.Selected=>"Target",_=>throw new ArgumentOutOfRangeException(nameof(target))};
                executor.SetStatus(filter);
            }
            private void Act(CareerTargets target,Action effect,bool readOnly=false)
            {
                if(readOnly)CheckRead();else Check();
                var original=executor.Object.ToArray();var prior=executor.status;
                try
                {
                    if(OriginalFieldTargets!=null)
                    {
                        executor.SetStatus(OriginalFieldTargets.Get(target));
                        executor.status=null;
                    }
                    else if(readOnly&&target==CareerTargets.Selected)
                    {
                        executor.Object.Clear();
                        var selected=executor.Target;
                        if(selected!=null&&FightManager.Instance?.statuses.TryGetValue(selected.InstanceId,out var live)==true&&ReferenceEquals(live,selected))
                            executor.Object.Add(selected);
                    }
                    else Choose(target);
                    effect();
                }
                finally{executor.Object.Clear();executor.Object.AddRange(original);executor.status=prior;}
            }
            public int MaxHealth{get{CheckRead();return executor.Self.MaxHp;}}
            public int Buff(string definition,CareerTargets targets=CareerTargets.Self)
            {
                if(Moment==CareerMoment.RoundSnapshot&&targets==CareerTargets.All&&FightManager.Instance is {} fight)
                {
                    CheckRead();
                    if(host.opening?.Snapshot is {} shared&&active.Rule.Spec.OffsetStatus==definition)
                        return shared.Totals.TryGetValue(definition,out int frozen)?frozen:0;
                    return (int)Math.Min(int.MaxValue,fight.statuses.Values.Distinct().Where(body=>Living(fight,body))
                        .Sum(body=>(long)Math.Max(0,body.GetBuff(definition)?.buffConfig?.Level??0)));
                }
                int level=0;Act(targets,()=>{CheckActorResults(executor.Object);level=executor.Object.Sum(x=>Math.Max(0,x?.GetBuff(definition)?.buffConfig?.Level??0));},readOnly:true);return level;}
            public void AddBuff(string definition,int amount,CareerTargets targets=CareerTargets.Self)
            {
                if(amount==0)return;
                var previous=host.grantingTurn;
                host.grantingTurn=this;
                try { Act(targets,()=>executor.AddBuff(definition,N(amount))); }
                finally { host.grantingTurn=previous; }
            }
            public void RemoveBuff(string definition,CareerTargets targets=CareerTargets.Self)=>Act(targets,()=>executor.RemoveBuff(definition));
            public void SetBuffCap(string definition,int maximum)
            {
                Check();if(maximum<1)throw new ArgumentOutOfRangeException(nameof(maximum));
                var b=executor.Self.GetBuff(definition)?.buffConfig;if(b!=null)b.UpperBound=maximum;
            }
            public int BuffCap(string definition)
            {
                CheckRead();
                return executor.Self.GetBuff(definition)?.buffConfig?.UpperBound??0;
            }
            public int ReduceBuffCap(string definition,int amount,int minimum=1)
            {
                Check();
                if(amount<0)throw new ArgumentOutOfRangeException(nameof(amount));
                if(minimum<1)throw new ArgumentOutOfRangeException(nameof(minimum));
                var buff=executor.Self.GetBuff(definition)?.buffConfig;
                if(buff==null)return 0;
                int previous=buff.UpperBound;
                int next=Math.Min(previous,Math.Max(minimum,previous-amount));
                if(next!=previous)buff.UpperBound=next;
                if(buff.Level>buff.UpperBound)buff.Level=buff.UpperBound;
                return buff.UpperBound;
            }
            public void TriggerBuff(string definition,string nativeEvent,CareerTargets targets)=>Act(targets,()=>executor.RunImmediately(definition,nativeEvent));
            public void Heal(int amount){if(amount>0)Act(CareerTargets.Self,()=>executor.ChangeHp(N(amount)));}
            public void ChangeMaxHealth(int amount)=>Act(CareerTargets.Self,()=>executor.ChangeMaxHp(N(amount)));
            public void ChangeDamagePercent(int delta)=>Act(CareerTargets.Self,()=>executor.ChangeDynamicVarPercent("PercentDamage",N(delta)));
            public void Damage(int amount,CareerTargets targets=CareerTargets.Selected,string type="Normal"){if(amount>0)Act(targets,()=>executor.Damage(N(amount),type));}
            public void GainShield(int amount){if(amount>0)Act(CareerTargets.Self,()=>executor.ChangeDefence(N(amount)));}
            public void ChangeEnergy(int amount){if(ActorFrame!=null){Check();ActorFrame.Energy(amount);return;}Act(CareerTargets.Self,()=>executor.ChangePower(N(amount)));}
            public void Draw(int count){if(ActorFrame!=null){Check();ActorFrame.Draw(count);return;}if(count>0)Act(CareerTargets.Self,()=>executor.DrawCount(N(count)));}
            public void GrantCard(string definition,bool applyPartyTags=false)
            {
                Check();
                if(!active.Rule.Spec.Cards.Contains(definition)||GameConfigManager.Instance.GetOne(DataType.Card,definition)==null)
                    throw new InvalidOperationException("The declared native card is unavailable: "+definition);
                if(ActorFrame!=null)
                {
                    ActorFrame.Grant(definition,null,applyPartyTags?active.Rule.Spec.PartyHandTags:null,null,
                        applyPartyTags?active.Rule.Spec.OnceHandTags:null);
                    return;
                }
                var ui=UIManager.Instance.GetUI<FightUI>("FightUI");
                if(ui==null)throw new InvalidOperationException("The native hand is unavailable.");
                var data=new DataConfig(definition,DataType.Card);
                if(applyPartyTags)host.MarkCreated(active,data);
                ui.CreateCardItem(data);
            }
            public Result<Unit> MarkPartyHands(Action<ICareerTurn> committed)
            {
                Check();
                if(ActorFrame==null)return host.RequestMark(active,Moment,Definition,executor,source,committed);
                if(!host.IsFieldAuthority||Moment!=CareerMoment.Skill||!HasCareer||active.Rule.Spec.PartyHandSkill!=Definition||
                    Cooldown(Definition)!=0||committed==null||!ActorFrame.Live()||string.IsNullOrWhiteSpace(ActorFrame.Action))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前行动者无法施放该队伍技能。");
                host.MarkFromSeat(Battle,active.Rule,ActorFrame);
                committed(this);
                return Result<Unit>.Success(Unit.Value);
            }
            public void Notice(string message){Check();if(ActorFrame!=null)return;UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption(message,CaptionStyle.Top,3f,1.5f,3);}
            public int Cooldown(string skill)
            {
                CheckRead();
                if(ActorFrame!=null)return ActorFrame.Clock!=null&&ActorFrame.Clock.TryGetValue(skill,out int n)?n:0;
                return RoleTable.Instance.SkillTime.TryGetValue(skill,out var value)?value:0;
            }
            public void SetCooldown(string skill,int turns)
            {
                Check();if(!active.Rule.Spec.Skills.Contains(skill))throw new InvalidOperationException("This skill belongs to another career.");
                if(ActorFrame!=null)
                {
                    if(ActorFrame.Clock==null||!HasCareer)throw new InvalidOperationException("当前投影的职业冷却不可用。");
                    ActorFrame.Clock[skill]=Math.Max(0,turns);return;
                }
                RoleTable.Instance.SkillTime[skill]=Math.Max(0,turns);executor.UpdateSkillTime();
            }
            public int ReadBattleValue(string key){CheckRead();return active.Values.TryGetValue(key,out var v)?v:0;}
            public void SetBattleValue(string key,int value){Check();active.Values[key]=value;}
            private string PrivateField(string key)
            {
                CheckRead();if(!ValidId(key))throw new ArgumentOutOfRangeException(nameof(key));
                var field="Aura.Career/"+active.Rule.Provider+"/"+key;
                if(RoleTable.Instance.Career.Vars.ContainsKey(field+"/legacy-error"))
                    throw new InvalidOperationException("The original native career field needs reconciliation: "+key);
                return field;
            }
            // RoleTable.Career is serialized with its owning native player when GameServer.CollectRoleTables saves the adventure.
            public int ReadAdventureValue(string key)
            {
                if(ActorFrame!=null)return ReadBattleValue("Seat/"+active.Rule.Spec.Career+"/"+key);
                string field=PrivateField(key);var vars=RoleTable.Instance.Career.Vars;
                if(!vars.TryGetValue(field,out string value))return 0;
                if(!int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out var parsed))
                    throw new InvalidOperationException("Malformed native career field: "+field);
                return parsed;
            }
            public void SetAdventureValue(string key,int value)
            {
                if(ActorFrame!=null){SetBattleValue("Seat/"+active.Rule.Spec.Career+"/"+key,value);return;}
                Check();string field=PrivateField(key);var vars=RoleTable.Instance.Career.Vars;vars[field]=N(value);
                if(active.Battle.HasValue)vars[field+"/last-step"]=host.scopes.LocalPlayer.Id+"/"+active.Battle.Value.InstanceId+"/"+Moment;
            }
            public IReadOnlyList<string> NegativeBuffs()
            {
                CheckRead();return Array.AsReadOnly(executor.Self.GetBuffs().Where(b=>b?.buffConfig!=null&&
                    (b.buffConfig.Type=="负面"||string.Equals(b.buffConfig.Type,"negative",StringComparison.OrdinalIgnoreCase)))
                    .Select(b=>b.buffConfig.BuffId).ToArray());
            }
        }
    }
}
