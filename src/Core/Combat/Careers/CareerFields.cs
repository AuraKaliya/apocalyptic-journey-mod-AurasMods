using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class FieldRule
        {
            internal CareerFieldDefinition Spec=null!;internal string Provider="",Signature="";internal long Version;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
        }
        private sealed class Slot
        {
            public string Nonce="",Room="",AdventureId="";public long Membership;
            public OpeningFacts? Opening;
            public long Activation;
            public FieldFeedback Feedback;
            public FieldDisplayValues Display;
            internal void Change(BattleFieldSnapshot next)
            {
                if(next.Revision!=State.Revision)
                {
                    if(next.Field!=State.Field)Activation=next.Revision;
                    Feedback=new FieldFeedback{Round=Feedback.Round,Revision=next.Revision};
                }
                State=next;
            }
            // The snapshot is immutable. Populating an existing empty instance would silently discard the host values.
            [JsonProperty(ObjectCreationHandling=ObjectCreationHandling.Replace)]
            public BattleFieldSnapshot State=null!;
        }
        private sealed class FieldFact
        {
            public string Id="",Actor="",Room="",Career="",Signature="";public long Membership,Ordinal;
            public FieldApplication Application=null!;
        }
        private sealed class FrozenField
        {
            internal Active Active=null!;internal ScriptExecutor Executor=null!;internal SessionAccess Source=null!;internal Action<ICareerTurn> Reaction=null!;
            internal string Actor="",Room="",Signature="",Definition="";internal long Membership;internal bool RequiresOriginalCardTargets;internal bool HandCondition;
        }
        private readonly Dictionary<string,FieldRule> fieldRules=new Dictionary<string,FieldRule>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeRef,Slot> fieldSlots=new Dictionary<ScopeRef,Slot>();
        private readonly Dictionary<(ScopeRef Scope,string Key),FieldFact> appliedFields=new Dictionary<(ScopeRef,string),FieldFact>();
        private readonly Dictionary<(ScopeRef Scope,string Actor,string Action),(FieldRule Rule,CareerFieldTrigger Trigger)> fieldAdmissions=new Dictionary<(ScopeRef,string,string),(FieldRule,CareerFieldTrigger)>();
        private readonly Dictionary<(ScopeRef Scope,string Action),FrozenField> fieldOwners=new Dictionary<(ScopeRef,string),FrozenField>();
        private readonly Dictionary<(ScopeRef Scope,string Key),FieldFact> fieldInbox=new Dictionary<(ScopeRef,string),FieldFact>();
        private readonly HashSet<(ScopeRef Scope,string Key)> fieldDelivered=new HashSet<(ScopeRef,string)>();
        private readonly Dictionary<(ScopeRef Scope,string Room,long Members,string Member),long> fieldOffered=new Dictionary<(ScopeRef,string,long,string),long>();
        private readonly Dictionary<(ScopeRef Scope,string Room,long Members,string Member),long> fieldReceived=new Dictionary<(ScopeRef,string,long,string),long>();
        private readonly HashSet<ScopeRef> fieldDirty=new HashSet<ScopeRef>();
        private event Action<ScopeRef>? FieldChanged;
        private FieldApplication? fieldDelivery;
        private IDisposable? fieldProjection;
        private long fieldRegistration;
        private static readonly BattleFieldSnapshot NoField=new BattleFieldSnapshot("","",0,0);
        internal ICareerWorldApi BindWorld(SessionAccess actor)=>new WorldReader(this,actor);
        internal FieldDisplayValues FieldDisplay(string field)=>
            fieldRules.TryGetValue(field,out var rule)?new FieldDisplayValues{Provider=rule.Provider,Maximum=rule.Spec.Maximum,
                Percent=rule.Spec.Effects?.HealPercentPerStack??0,Bonus=rule.Spec.Effects?.AtMaximumAmount??0}:default;
        private sealed partial class WorldReader:ICareerWorldApi
        {
            private readonly CareerRuleService world;private readonly SessionAccess owner;
            internal WorldReader(CareerRuleService world,SessionAccess owner){this.world=world;this.owner=owner;}
            public Result<Revision> RegisterField(CareerFieldDefinition spec)=>world.DefineField(owner,spec,null);
            public Result<Revision> UpdateField(CareerFieldDefinition spec,Revision expected)=>world.DefineField(owner,spec,expected);
            public Result<Unit> WithdrawField(string id,Revision expected)
            {
                var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
                if(!world.fieldRules.TryGetValue(id,out var field)||field.Spec.Career==""||field.Provider!=owner.Provider.Value||!field.Holders.Contains(owner))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The native field belongs to another declaration.");
                if(field.Version!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Field definition changed.");
                field.Holders.Remove(owner);if(field.Holders.Count==0)world.RemoveField(field);return Result<Unit>.Success(Unit.Value);
            }
            public Result<BattleFieldSnapshot> ReadField(ScopeRef scope)=>world.ReadField(owner,scope);
            public Result<IDisposable> ObserveField(ScopeRef scope,Action<BattleFieldSnapshot> callback)
            {
                var ok=owner.CheckRead(scope);if(!ok.IsSuccess)return Result<IDisposable>.Failure(ok.Error);
                if(scope.Kind!=ScopeKind.Battle||callback==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"A live battle field observer is required.");
                void Read(ScopeRef current){if(!current.Equals(scope))return;var result=world.ReadField(owner,scope);if(result.IsSuccess)using(ExecutionGuard.Restrict(owner))callback(result.Value);}
                BoardListener? lease=null;void Left(ScopeRef current){if(current.Equals(scope))lease?.Dispose();}
                lease=new BoardListener(owner,()=>{world.FieldChanged-=Read;world.scopes.Released-=Left;});
                world.FieldChanged+=Read;world.scopes.Released+=Left;owner.OnClose(lease.Dispose);
                try{Read(scope);}catch{lease.Dispose();throw;}
                return Result<IDisposable>.Success(lease);
            }
        }
        private Result<Revision> DefineField(SessionAccess owner,CareerFieldDefinition spec,Revision? expected)
        {
            var access=owner.CheckContentControl();if(!access.IsSuccess)return Result<Revision>.Failure(access.Error);
            if(spec==null||!ValidFieldEffects(spec.Effects)||!ValidId(spec.Field)||!ValidId(spec.Version)||spec.Maximum<1||spec.Maximum>100000||
                !declarations.TryGetValue(spec.Career,out var career)||career.Provider!=owner.Provider.Value||!career.Handlers.ContainsKey(owner)||
                !career.Spec.Buffs.Contains(spec.Field))return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"A battle field must match an owned native career and buff.");
            var triggers=spec.Cards.Concat(spec.Skills).Concat(spec.OpeningRelics).ToArray();
            if(triggers.Length==0||triggers.Length>256||triggers.Any(t=>t==null||!ValidId(t.Definition)||t.Amount<0||t.Amount>spec.Maximum||
                t.Mode!=FieldTriggerMode.Observe&&t.Amount==0||!Enum.IsDefined(typeof(FieldTriggerMode),t.Mode))||
                triggers.Select(t=>t.Definition).Distinct().Count()!=triggers.Length||spec.Cards.Any(t=>!career.Spec.Cards.Contains(t.Definition))||
                spec.Cards.Any(t=>t.HandCondition!=null&&!career.Spec.Cards.Contains(t.HandCondition))||spec.Skills.Any(t=>!career.Spec.Skills.Contains(t.Definition)||t.HandCondition!=null)||
                spec.OpeningRelics.Any(t=>!career.Spec.Equipment.Contains(t.Definition)||t.HandCondition!=null||t.Mode!=FieldTriggerMode.Add))return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Field triggers must have unique, declared card and skill identities.");
            if(fieldRules.Values.Any(r=>r.Spec.Field!=spec.Field&&r.Spec.Skills.Concat(r.Spec.Cards).Concat(r.Spec.OpeningRelics).Select(t=>t.Definition).Intersect(triggers.Select(t=>t.Definition)).Any()))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"This field source already has a battlefield transition.");
            string signature=AtomicFileStore.Key(JsonConvert.SerializeObject(new{owner=owner.Provider.Value,spec.Field,spec.Career,spec.Maximum,spec.Version,
                cards=spec.Cards.OrderBy(c=>c.Definition,StringComparer.Ordinal),skills=spec.Skills.OrderBy(c=>c.Definition,StringComparer.Ordinal)}));
            signature=FieldSignature(signature,spec);
            if(spec.OpeningRelics.Count>0)signature=AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{signature,spec.OpeningRelics.OrderBy(r=>r.Definition,StringComparer.Ordinal)}));
            fieldRules.TryGetValue(spec.Field,out var old);
            if(old?.Spec.Career=="")return Result<Revision>.Failure(CoreErrorCode.Conflict,"The original field is held by an ambient declaration.");
            if(expected.HasValue&&(old==null||old.Version!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"Field declaration changed.");
            if(old!=null&&(old.Provider!=owner.Provider.Value||old.Signature!=signature&&!expected.HasValue))return Result<Revision>.Failure(CoreErrorCode.Conflict,"Field declaration differs. Use an explicit update.");
            if(old==null||old.Signature!=signature)fieldRules[spec.Field]=old=new FieldRule{Spec=spec,Provider=owner.Provider.Value,Signature=signature,Version=++fieldRegistration};
            if(expected.HasValue&&IsFieldAuthority)sendFieldFeedback=true;
            if(old.Holders.Add(owner))
            {
                var registered=old;
                owner.OnClose(()=>{registered.Holders.Remove(owner);if(registered.Holders.Count==0&&fieldRules.TryGetValue(spec.Field,out var live)&&ReferenceEquals(live,registered))RemoveField(registered);});
            }
            return Result<Revision>.Success(new Revision(old.Version));
        }
        private void RemoveField(FieldRule field)
        {
            fieldRules.Remove(field.Spec.Field);
            if(!IsFieldAuthority)return;
            foreach(var s in fieldSlots.Where(k=>k.Value.State.Field==field.Spec.Field).ToArray())
            {s.Value.Change(new BattleFieldSnapshot("","",0,s.Value.State.Revision+1));fieldDirty.Add(s.Key);}
            network.ProjectionsChanged();
        }
        private bool IsFieldAuthority=>network.CurrentMembership.Connected?network.CurrentMembership.IsHost:system.IsAuthority;
        private Slot FieldSlot(ScopeRef scope)
        {
            var room=network.CurrentMembership;
            if(!fieldSlots.TryGetValue(scope,out var slot)||slot.Room!=room.RoomId||slot.Membership!=room.Generation)
            {
                var keep=slot!=null&&slot.Room==room.RoomId?slot.State:NoField;
                fieldSlots[scope]=slot=new Slot{Room=room.RoomId,Membership=room.Generation,Nonce=Guid.NewGuid().ToString("N"),State=keep,
                    AdventureId=IsFieldAuthority?RecordAdventureId(Data.Save.GameSaveManager.GetNowSave()):""};
            }
            if(IsFieldAuthority&&slot.AdventureId.Length==0)slot.AdventureId=RecordAdventureId(Data.Save.GameSaveManager.GetNowSave());
            return slot;
        }
        private Result<BattleFieldSnapshot> ReadField(SessionAccess owner,ScopeRef scope)
        {
            var access=owner.CheckRead(scope);if(!access.IsSuccess)return Result<BattleFieldSnapshot>.Failure(access.Error);
            if(scope.Kind!=ScopeKind.Battle)return Result<BattleFieldSnapshot>.Failure(CoreErrorCode.InvalidInput,"Expect a battle.");
            if(IsFieldAuthority)return Result<BattleFieldSnapshot>.Success(FieldSlot(scope).State);
            var room=network.CurrentMembership;
            return fieldSlots.TryGetValue(scope,out var s)&&s.Room==room.RoomId&&s.Membership==room.Generation?Result<BattleFieldSnapshot>.Success(s.State):
                Result<BattleFieldSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the original host battlefield.");
        }
        private static string FieldKey(string actor,string action,int step)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new{actor,action,step}));
        internal static bool ValidFieldProjection(BattleFieldSnapshot? state)=>
            state is {Field:not null,Source:not null,Revision:>=0}&&
            (state.Field.Length==0?state.Stacks==0:state.Stacks is >=1 and <=100000);
        private void ConfigureFields()
        {
            cards.NativeActionBegan+=CaptureFieldCard;cards.RecordPayment+=OnPublicFieldCard;cards.RecordPayment+=GearPayment;cards.NativeHandEntered+=ActualHandEntry;cards.NativePileReceived+=ActualPileEntry;ConfirmedMediaSkill+=OnFieldSkill;
            cards.ReadOriginalHandCondition=(battle,play)=>fieldOwners.TryGetValue((battle,play),out var original)&&original.HandCondition;
            ConfigureFieldWrites();ConfigureFieldSkills();ConfigureBenefits();ConfigureClaims();ConfigureRanks();ConfigureOriginEvidence();ConfigureGearFrames();ConfigureForms();ConfigurePersonalRecords();
            fieldProjection=network.RegisterMemberProjection(FieldChannel,(scope,member)=>
            {
                if(scope.Kind!=ScopeKind.Battle)return new Dictionary<string,string>();
                var slot=FieldSlot(scope);var rows=appliedFields.Where(x=>x.Key.Scope.Equals(scope)&&x.Value.Actor==member&&x.Value.Room==slot.Room&&x.Value.Membership==slot.Membership)
                    .ToDictionary(x=>x.Key.Key,x=>JsonConvert.SerializeObject(x.Value),StringComparer.Ordinal);
                slot.Display=FieldDisplay(slot.State.Field);
                rows["current"]=JsonConvert.SerializeObject(slot);return rows;
            },(scope,delta)=>
            {
                var room=network.CurrentMembership;if(scope.Kind!=ScopeKind.Battle||!room.Connected||room.IsHost)return;
                foreach(var p in delta.Where(p=>p.Value!=null))
                {
                    if(p.Key=="current")
                    {
                        var value=JsonConvert.DeserializeObject<Slot>(p.Value!);
                        if(value!=null&&ValidFieldProjection(value.State)&&value.Room==room.RoomId&&value.Membership==room.Generation&&Guid.TryParseExact(value.Nonce,"N",out _)&&
                            (!fieldSlots.TryGetValue(scope,out var old)||old.Nonce!=value.Nonce||old.State.Revision<value.State.Revision||
                             old.State.Revision==value.State.Revision&&old.Feedback.Sequence<=value.Feedback.Sequence))
                        {
                            fieldSlots[scope]=value;
                            if(old==null||old.Nonce!=value.Nonce||old.State.Revision!=value.State.Revision)fieldDirty.Add(scope);
                            else if(value.Feedback.Sequence!=old.Feedback.Sequence||value.Display.Maximum!=old.Display.Maximum||
                                value.Display.Provider!=old.Display.Provider||value.Display.Percent!=old.Display.Percent||
                                value.Display.Bonus!=old.Display.Bonus)FieldFeedbackVersion++;
                        }
                    }
                    else
                    {
                        var fact=JsonConvert.DeserializeObject<FieldFact>(p.Value!);
                        if(fact?.Application==null||fact.Ordinal<1||fact.Application.Sequence!=fact.Ordinal||fact.Id!=p.Key||fact.Room!=room.RoomId||fact.Membership!=room.Generation||fact.Actor!=room.LocalMember||
                            FieldKey(fact.Actor,fact.Application.Action,fact.Application.Step)!=fact.Id)continue;
                        if(!fieldDelivered.Contains((scope,fact.Id)))fieldInbox[(scope,fact.Id)]=fact;
                    }
                }
            });
        }
        private (FieldRule Rule,CareerFieldTrigger Trigger)? FindTrigger(string id,bool skill)
        {
            foreach(var rule in fieldRules.Values)
            {
                var trigger=(skill?rule.Spec.Skills:rule.Spec.Cards).FirstOrDefault(x=>x.Definition==id);
                if(trigger!=null)return(rule,trigger);
            }
            return null;
        }
        private void CaptureFieldCard(ScopeRef scope,OwnerRef owner,string play,string physical,string definition,int cost,IReadOnlyCollection<string> tags)
        {
            if(!owner.Equals(scopes.LocalPlayer))return;
            RememberBenefitOwner(scope,play);FreezeOwnerObservations(scope,play);
            if(fieldOwners.ContainsKey((scope,play)))return;
            var found=FindTrigger(definition,false);if(!found.HasValue)return;
            CaptureFieldOwner(scope,play,definition,found.Value.Rule);
            if(found.Value.Trigger.HandCondition is string required&&fieldOwners.TryGetValue((scope,play),out var frozen))
            {
                var hand=cards.Bind(frozen.Source).GetCardZones(scope,owner);
                if(hand.IsSuccess)frozen.HandCondition=hand.Value.Cards.Any(c=>c.Zone==CardZone.Hand&&c.NativeId==required);
            }
        }
        private void CaptureFieldOwner(ScopeRef scope,string action,string definition,FieldRule rule)
        {
            if(fieldOwners.ContainsKey((scope,action))||!declarations.TryGetValue(rule.Spec.Career,out var d)||RoleTable.Instance?.Career?.scriptExecutor is not ScriptExecutor career)return;
            var original=Ensure(d,career);var holder=d.Handlers.FirstOrDefault(h=>h.Key.IsActive);if(holder.Value==null)return;
            var room=network.CurrentMembership;fieldOwners[(scope,action)]=new FrozenField{Active=original,Source=holder.Key,Reaction=holder.Value,Executor=career,
                Actor=scopes.LocalPlayer.Id,Room=room.RoomId,Membership=room.Generation,Definition=definition,Signature=rule.Signature,RequiresOriginalCardTargets=rule.Spec.Effects!=null&&rule.Spec.Cards.Any(c=>c.Definition==definition)};
        }
        private void OnPublicFieldCard(ScopeRef scope,PublicCardPlay play)
        {
            if(!IsFieldAuthority||!scopes.IsLive(scope))return;
            var key=(scope,play.Player.Id,play.PlayId);
            if(!fieldAdmissions.TryGetValue(key,out var found))
            {var resolved=FindTrigger(play.Definition,false);if(resolved.HasValue)fieldAdmissions[key]=found=resolved.Value;}
            if(found.Rule!=null)for(int step=1;step<=play.ExecutedEffects;step++)ApplyField(scope,play.Player.Id,play.PlayId,step,found.Rule,found.Trigger,handCondition:found.Trigger.HandCondition!=null&&play.OriginalHandCondition);
            if(play.ExecutedEffects>0){AfterWorldAction(scope,play.Player.Id,play.PlayId);PumpWorldEffects();}
        }
        private static FieldDisposition FieldChange(BattleFieldSnapshot before,FieldRule rule,CareerFieldTrigger trigger,out BattleFieldSnapshot after)
        {
            after=before;FieldDisposition outcome;
            if(trigger.Mode==FieldTriggerMode.Observe)outcome=FieldDisposition.Observed;
            else if(trigger.Mode==FieldTriggerMode.IfDifferent&&before.Field==rule.Spec.Field)outcome=FieldDisposition.AlreadyActive;
            else
            {
                outcome=FieldDisposition.Applied;
                int amount=(int)Math.Min(rule.Spec.Maximum,(long)trigger.Amount+(before.Field==rule.Spec.Field?before.Stacks:0));
                if(before.Field!=rule.Spec.Field||before.Stacks!=amount)after=new BattleFieldSnapshot(rule.Spec.Field,trigger.Definition,amount,before.Revision+1);
            }
            return outcome;
        }
        private void ApplyField(ScopeRef scope,string actor,string action,int step,FieldRule rule,CareerFieldTrigger trigger,bool notify=true,bool handCondition=false,ActorCardFrame? seat=null)
        {
            var key=FieldKey(actor,action,step);
            if(appliedFields.ContainsKey((scope,key)))return;
            var slot=FieldSlot(scope);var before=slot.State;
            if(trigger.Mode==FieldTriggerMode.AfterSource)
            {
                // 先完成原场地上的权威步骤，再提交新场地，连带效果也能读到正确的场地。
                AdmitWorld(scope,actor,action,step,rule.Spec.Career,trigger.Definition,CareerAuthorityMoment.FieldSource,before,handCondition,seat,
                    ()=>CommitField(scope,actor,action,step,rule,trigger,seat,true));
                return;
            }
            CommitField(scope,actor,action,step,rule,trigger,seat,notify);
            AdmitWorld(scope,actor,action,step,rule.Spec.Career,trigger.Definition,CareerAuthorityMoment.FieldSource,before,handCondition,seat);
        }
        private void CommitField(ScopeRef scope,string actor,string action,int step,FieldRule rule,CareerFieldTrigger trigger,ActorCardFrame? seat,bool notify)
        {
            var key=FieldKey(actor,action,step);
            if(appliedFields.ContainsKey((scope,key)))return;
            var slot=FieldSlot(scope);var before=slot.State;
            var outcome=FieldChange(before,rule,trigger,out var after);
            var recipient=(scope,slot.Room,slot.Membership,actor);fieldOffered.TryGetValue(recipient,out long previous);
            long sequence=checked(previous+1);
            slot.Change(after);var application=new FieldApplication(action,step,trigger.Definition,before,after,outcome,sequence);
            var fact=new FieldFact{Actor=actor,Room=slot.Room,Membership=slot.Membership,Ordinal=sequence,Id=key,Career=rule.Spec.Career,Signature=rule.Signature,Application=application};
            fieldOffered[recipient]=fact.Ordinal;
            appliedFields[(scope,key)]=fact;if(actor==scopes.LocalPlayer.Id)fieldInbox[(scope,key)]=fact;
            if(seat!=null)seat.Field=application;
            fieldDirty.Add(scope);if(notify)network.ProjectionsChanged();
            Diag.For(log, "career.field-applied")?.Write(
                ("source", trigger.Definition), ("player", actor), ("action", action),
                ("step", step), ("sequence", sequence), ("field", after.Field),
                ("before", before.Revision), ("after", after.Revision), ("result", outcome));
        }
        private void TickFields()
        {
            PumpFieldWrites();PumpFieldSkills();PumpWorldChoices();PumpWorldEffects();TickClaims();
            foreach(var item in fieldInbox.OrderBy(p=>p.Value.Ordinal).ToArray())
            {
                var fact=item.Value;var app=fact.Application;var room=network.CurrentMembership;
                var seat=(item.Key.Scope,fact.Room,fact.Membership,fact.Actor);
                if(!scopes.IsLive(item.Key.Scope)||room.RoomId!=fact.Room||room.Generation!=fact.Membership||scopes.LocalPlayer.Id!=fact.Actor)
                {fieldInbox.Remove(item.Key);Diag.For(log, "career.field-cancelled")?.Write(("ordinal", fact.Ordinal), ("action", app.Action), ("reason", "original-room-or-recipient-ended"));continue;}
                fieldReceived.TryGetValue(seat,out long prev);
                if(fact.Ordinal<=prev){fieldInbox.Remove(item.Key);continue;}
                if(fact.Ordinal!=prev+1)continue;
                bool captured=fieldOwners.TryGetValue((item.Key.Scope,app.Action),out var owner);
                if(!captured&&!benefitOwners.ContainsKey((item.Key.Scope,app.Action)))continue;
                fieldInbox.Remove(item.Key);fieldReceived[seat]=fact.Ordinal;fieldDelivered.Add(item.Key);
                if(!captured||owner!.Signature!=fact.Signature||owner.Actor!=fact.Actor||owner.Room!=room.RoomId||owner.Membership!=room.Generation||!owner.Source.IsActive||
                    !ReferenceEquals(owner.Executor.dataConfig,RoleTable.Instance?.Career)||!ReferenceEquals(owner.Active.Unit,FightPlayer.Instance?.Status))
                {Diag.For(log, "career.field-original-unavailable")?.Write(("ordinal", fact.Ordinal), ("action", app.Action), ("step", app.Step));continue;}
                var old=fieldDelivery;fieldDelivery=app;
                var targets=TakeFieldTargets(item.Key.Scope,app);
                bool LiveOriginal()=>owner.Source.IsActive&&scopes.IsLive(item.Key.Scope)&&ReferenceEquals(owner.Active.Unit,FightPlayer.Instance?.Status)&&owner.Actor==scopes.LocalPlayer.Id&&
                    (targets==null||ReferenceEquals(targets.Card.Self,targets.Source)&&ReferenceEquals(owner.Active.Unit,targets.Source));
                if(owner.RequiresOriginalCardTargets&&(targets==null||!ReferenceEquals(targets.Card.Self,targets.Source)||!ReferenceEquals(targets.Source,owner.Active.Unit)))
                {fieldDelivery=old;Diag.For(log, "career.field-original-targets-unavailable")?.Write(("action", app.Action), ("step", app.Step));continue;}
                var turn=new Turn(this,owner.Active,targets?.Card??owner.Executor,CareerMoment.FieldResolved,owner.Definition,0,null,owner.Source,LiveOriginal){OriginalFieldTargets=targets};
                try{owner.Reaction(turn);}catch(Exception e){Diag.For(log, "career.field-completion-failed")?.Write(("action", app.Action), ("reason", e.GetBaseException()));}
                finally{turn.Closed=true;fieldDelivery=old;}
            }
            if(sendFieldFeedback)
            {
                sendFieldFeedback=false;
                network.ProjectionChanged(FieldChannel);
            }
            foreach(var scope in fieldDirty.ToArray())
            {
                fieldDirty.Remove(scope);
                dirtyBoards.Add(scope);
                foreach(Action<ScopeRef> callback in FieldChanged?.GetInvocationList()??Array.Empty<Delegate>())
                    try{callback(scope);}catch(Exception e){Diag.For(log, "career.field-observer-failed")?.Write(("reason", e.GetBaseException()));}
            }
        }
        private void ReleaseFields(ScopeRef scope)
        {
            if(opening?.Scope.Equals(scope)==true)opening=null;
            equipmentOpenings.Remove(scope);
            ClearGearRound(scope);
            originalEquipment.RemoveWhere(k=>k.Scope.Equals(scope));
            foreach(var k in knownGear.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())knownGear.Remove(k);
            foreach(var k in priorGearRules.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())priorGearRules.Remove(k);
            foreach(var k in equipmentCounts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())equipmentCounts.Remove(k);
            ReleaseFieldTargets(scope);ReleaseFieldWrites(scope);ReleaseFieldSkills(scope);ReleaseRoundBuffs(scope);ReleaseWorldEffects(scope);ReleaseClaims(scope);fieldSlots.Remove(scope);fieldDirty.Remove(scope);
            deferredChoices.RemoveAll(c=>c.Scope.Equals(scope));
            foreach(var k in fieldOwners.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldOwners.Remove(k);
            foreach(var k in appliedFields.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())appliedFields.Remove(k);
            foreach(var k in fieldInbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
            {Diag.For(log, "career.field-cancelled")?.Write(
                ("ordinal", fieldInbox[k].Ordinal), ("action", fieldInbox[k].Application.Action), ("reason", "original-scope-ended"));fieldInbox.Remove(k);}
            foreach(var k in fieldOffered.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldOffered.Remove(k);
            foreach(var k in fieldReceived.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldReceived.Remove(k);
            foreach(var k in fieldAdmissions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldAdmissions.Remove(k);
            fieldDelivered.RemoveWhere(k=>k.Scope.Equals(scope));
        }
        private void CloseFields()
        {
            opening=null;
            foreach(var scope in fieldSlots.Keys.Concat(fieldOwners.Keys.Select(x=>x.Scope)).Concat(fieldOutbox.Keys.Select(x=>x.Scope)).Distinct().ToArray())ReleaseFields(scope);
            foreach(var scope in extraPower.Keys.Select(x=>x.Item1).Distinct().ToArray())ReleasePower(scope);
            cards.NativeActionBegan-=CaptureFieldCard;cards.RecordPayment-=OnPublicFieldCard;cards.RecordPayment-=GearPayment;cards.NativeHandEntered-=ActualHandEntry;cards.NativePileReceived-=ActualPileEntry;ConfirmedMediaSkill-=OnFieldSkill;
            fieldWriteProjection?.Dispose();fieldProjection?.Dispose();fieldRules.Clear();FieldChanged=null;cards.ReadOriginalHandCondition=null;
            deferredChoices.Clear();
            foreach(var b in roundBuffs.Values.ToArray())DropRoundBuff(b);
            roundRules.Clear();CloseWorldEffects();CloseClaims();
        }
    }
}
