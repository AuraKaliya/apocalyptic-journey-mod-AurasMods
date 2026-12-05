using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    private sealed class NativeRoleBatch
    {
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal HashSet<FightObject> Actors=new();
        internal HashSet<Partner> Supplemented=new();
        internal bool RunningSupplement;
    }
    private NativeRoleBatch? roleBatch;
    [ThreadStatic] private static Partner? actingRole;
    private void AttachRoleActions()
    {
        Hook(typeof(FightManager),nameof(FightManager.DOAllAction),post:nameof(WrapRoleBatch));
        Hook(typeof(FightManager),nameof(FightManager.DoAction),post:nameof(WrapActor),args:new[]{typeof(FightObject)});
        Hook(typeof(OtherObj),nameof(OtherObj.DoAction),post:nameof(WrapRole));
        Hook(typeof(OtherObj),"SetActionObj",pre:nameof(AtNativeRoleAction));
        Hook(typeof(FightManager),nameof(FightManager.CmdAnnounceDone),pre:nameof(ConfirmRoleInputs));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.DrawCount),pre:nameof(VirtualDraw));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ChangePower),pre:nameof(VirtualPower));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.SetPower),pre:nameof(VirtualSetPower));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.TagCheck),pre:nameof(VirtualTagCheck));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ComboSc),pre:nameof(VirtualCombo));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ComboCheck),pre:nameof(VirtualComboCheck));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.SetStatusById),pre:nameof(VirtualById));
    }
    private static bool VirtualDraw(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"draw");
    private static bool VirtualPower(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"change");
    private static bool VirtualSetPower(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"set");
    private static bool VirtualTagCheck(ScriptExecutor __instance,IDataConfig __0,string __1,ref bool __result)=>
        !CompanionProjectionService.RoleTagCheck(__instance,__0,__1,out __result);
    private static bool VirtualCombo(ScriptExecutor __instance)=>!CompanionProjectionService.RoleComboCheck(__instance,false,out _);
    private static bool VirtualComboCheck(ScriptExecutor __instance,ref bool __result)=>!CompanionProjectionService.RoleComboCheck(__instance,true,out __result);
    private static bool VirtualById(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RoleById(__instance,__0);
    private static void WrapRoleBatch(FightManager __instance,ref IEnumerator __result)
    {if(active!=null&&__result!=null)__result=active.ObserveBatch(__instance,__result);}
    private IEnumerator ObserveBatch(FightManager fight,IEnumerator original)
    {
        var snapshot=new NativeRoleBatch{Fight=fight,Epoch=fight.TempVarsMap,Actors=new HashSet<FightObject>(fight.ActionQueue)};
        roleBatch=snapshot;
        try{while(original.MoveNext())yield return original.Current;}
        finally{if(ReferenceEquals(roleBatch,snapshot))roleBatch=null;(original as IDisposable)?.Dispose();}
    }
    private static void WrapActor(FightManager __instance,FightObject __0,ref IEnumerator __result)
    {
        if(active?.roleBatch==null||__result==null||__0==null||__0 is FightPlayer)return;
        __result=active.BeforeRosterSlot(__instance,__0,__result);
    }
    private IEnumerator BeforeRosterSlot(FightManager fight,FightObject next,IEnumerator original)
    {
        try
        {
            var batch=roleBatch;
            if(batch!=null&&!batch.RunningSupplement&&ReferenceEquals(batch.Fight,fight)&&ReferenceEquals(batch.Epoch,fight.TempVarsMap)&&!FightUI.IsReset)
            {
                batch.RunningSupplement=true;
                try
                {
                    foreach(var partner in world.FreshRoleBodies().Where(p=>p!=null&&!ReferenceEquals(p,next)&&!batch.Actors.Contains(p)).ToArray())
                        if(batch.Supplemented.Add(partner)&&world.LiveNativeRole(partner))yield return fight.DoAction(partner);
                }
                finally{batch.RunningSupplement=false;}
            }
            while(original.MoveNext())yield return original.Current;
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private static void WrapRole(OtherObj __instance,ref IEnumerator __result)
    {
        if(active==null||__result==null||__instance is not Partner role||!active.world.LiveNativeRole(role))return;
        __result=active.WithOriginalRole(role,__result);
    }
    private IEnumerator WithOriginalRole(Partner role,IEnumerator original)
    {
        var receipt=world.ObserveRoleSeat(role);
        try
        {
            while(true)
            {
                var previous=actingRole;bool next;
                try{actingRole=role;next=original.MoveNext();}finally{actingRole=previous;}
                if(!next)
                {
                    if(receipt!=null)
                    {
                        world.FinishHostSeat(receipt);
                        while(world.WaitForHostSeat(receipt))yield return null;
                    }
                    yield break;
                }
                yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private static void AtNativeRoleAction(OtherObj __instance)
    {
        if(active?.roleBatch==null||actingRole==null||!ReferenceEquals(actingRole,__instance)||FightUI.IsReset)return;
        active.world.PlayNativeRole(actingRole,active.roleBatch);
    }
    private sealed class EndOfTurn
    {
        internal FightManager Fight=null!;internal FightPlayer Player=null!;internal object Epoch=null!;
        internal string Owner="";internal bool Dead;
    }
    private EndOfTurn? delayedEnd;
    private static bool ConfirmRoleInputs(FightManager __instance,string __0,bool __1)
    {
        if(active==null||__1||!active.world.AwaitRolePayments(__instance,__0))return true;
        if(active.delayedEnd!=null&&ReferenceEquals(active.delayedEnd.Fight,__instance)&&ReferenceEquals(active.delayedEnd.Epoch,__instance.TempVarsMap))return false;
        var delay=new EndOfTurn{Fight=__instance,Player=FightPlayer.Instance,Epoch=__instance.TempVarsMap,Owner=__0,Dead=__1};
        active.delayedEnd=delay;__instance.StartCoroutine(active.ResumeRoleEnd(delay));return false;
    }
    private IEnumerator ResumeRoleEnd(EndOfTurn delay)
    {
        bool Same()=>ReferenceEquals(delayedEnd,delay)&&ReferenceEquals(FightManager.Instance,delay.Fight)&&ReferenceEquals(delay.Fight.TempVarsMap,delay.Epoch)&&
            ReferenceEquals(delay.Player,FightPlayer.Instance)&&delay.Player.Status?.InstanceId==delay.Owner&&delay.Fight.fightType==FightType.Player&&!FightUI.IsReset;
        while(Same()&&world.AwaitRolePayments(delay.Fight,delay.Owner))yield return null;
        if(Same()){delayedEnd=null;delay.Fight.CmdAnnounceDone(delay.Owner,delay.Dead);}
        else if(ReferenceEquals(delayedEnd,delay))delayedEnd=null;
    }
}

internal sealed partial class CompanionProjectionService
{
    private readonly Dictionary<Partner,object> observedRoleTurns=new();
    internal IEnumerable<Partner> FreshRoleBodies()=>actors.Values.Where(a=>a.Data.RoleCareer.Length!=0&&!a.Data.Retired&&a.Model is Partner).
        Select(a=>(Partner)a.Model!).Where(p=>!observedRoleTurns.ContainsKey(p)).OrderBy(p=>p.InstanceId,StringComparer.Ordinal);
    internal bool LiveNativeRole(Partner p)=>Battle is ScopeRef b&&actors.TryGetValue((b,p.InstanceId),out var a)&&ReferenceEquals(a.Model,p)&&
        a.Data.RoleCareer.Length!=0&&!a.Data.Retired&&p.Status!=null&&p.Status.CurHp>0&&p.Status.state!=IStatusManager.State.Dead&&
        FightManager.Instance?.patternManager.PatternList.Contains(p)==true&&ReferenceEquals(RoleBody(p.InstanceId),p.Status);
    internal void PlayNativeRole(Partner p,object batch)
    {
        if(!LiveNativeRole(p)||p.Status.state==IStatusManager.State.NoAction||Battle is not ScopeRef battle||
            observedRoleTurns.TryGetValue(p,out var old)&&ReferenceEquals(old,batch))return;
        observedRoleTurns[p]=batch;
        var actor=actors[(battle,p.InstanceId)];
        if(actor.Data.FormSlots>0&&(actor.Data.Traits&Aura.Core.Api.Companions.BorrowedTraits.Actions)!=0||
            !scopes.IsAuthority||!FightManager.Instance.isServer||!roleDecks.TryGetValue((battle,actor.Data.Token),out var deck)||
            !ReferenceEquals(p,deck.Body)||deck.Playing||FightManager.Instance.IsFake)return;
        bool Live()=>LiveNativeRole(p)&&ReferenceEquals(actors[(battle,p.InstanceId)],actor)&&p.Status.state!=IStatusManager.State.NoAction&&!FightUI.IsReset;
        if(actor.Data.RoleWriter!=authority!.LocalPlayer.Id||!NativeCompanions.IsRoleWriter(p.Status))
        {log("event=companion.role-turn-unverified unit="+p.InstanceId+" reason=holder-runs-on-another-endpoint");return;}
        deck.Playing=true;deck.Round++;
        var random=new System.Random(unchecked((int)Convert.ToUInt32(Hash(deck.Token,Invariant(deck.Round)).Substring(0,8),16)));
        int budget=256;
        RoleProgramFrame Frame()
        {
            var units=FightManager.Instance!.statuses.Values.Where(Alive).OrderBy(s=>s.InstanceId,StringComparer.Ordinal).ToArray();
            return new RoleProgramFrame{Actor=p.Status,Deck=deck,Live=Live,Random=random,Draw=Draw,Battle=battle,Move=MoveHand,
                Allies=units.Where(x=>EffectiveSide(x)==actor.Data.Side).Cast<IStatusManager>().ToArray(),
                Opponents=units.Where(x=>EffectiveSide(x)==Opposite(actor.Data.Side)).Cast<IStatusManager>().ToArray()};
        }
        bool Prepare(RoleDeckCard card,RoleProgramFrame frame,bool refresh=false,string pending="init")
        {
            try{return SameSource(card)&&PrepareNativeCard(card,frame,refresh);}
            catch(Exception error) when(error.GetBaseException() is RoleOwnerPending unavailable){Hold(card,unavailable,pending);return false;}
            catch(Exception ex){card.Unavailable=true;log("event=companion.role-card-excluded unit="+p.InstanceId+" card="+card.Id+" reason="+ex.GetBaseException().Message);return false;}
        }
        void Hold(RoleDeckCard card,RoleOwnerPending reason,string phase)
        {
            card.HeldPhase=phase;card.OwnerWaits++;card.Held=true;
            if(reason.Entered||card.OwnerWaits>3)
            {
                card.Unavailable=true;deck.Hand.Remove(card);
                if(!deck.Unresolved.Contains(card))deck.Unresolved.Add(card);
                log("event=companion.role-card-unverified unit="+p.InstanceId+" card="+card.Id+" original="+card.VirtualId+" phase="+phase+
                    " entered="+reason.Entered+" reason="+reason.Message);return;
            }
            card.ReconsiderAfter=deck.Round+1;
            log("event=companion.role-card-pending unit="+p.InstanceId+" card="+card.Id+" original="+card.VirtualId+" phase="+phase+" reason="+reason.Message);
        }
        void Draw(int count)
        {
            while(count-->0&&deck.Hand.Count<64&&budget>0&&Live())
            {
                if(deck.Draw.Count==0){if(deck.Discard.Count==0)break;deck.Draw.AddRange(deck.Discard);deck.Discard.Clear();ShuffleRole(deck);}
                int last=deck.Draw.Count-1;var card=deck.Draw[last];deck.Draw.RemoveAt(last);deck.Hand.Add(card);deck.Revision++;
                var frame=Frame();
                if(!Prepare(card,frame,pending:"draw")){if(!card.Held)deck.Hand.Remove(card);continue;}
                if((card.NativeProgram||card.Draw.Count>0)&&!Lifecycle(card,card.Draw,"draw")&&!card.Held)deck.Hand.Remove(card);
            }
        }
        bool MoveHand(string id,bool burn)
        {
            var other=deck.Hand.FirstOrDefault(c=>c.VirtualId==id);
            if(other==null||other.Held||other.Unavailable||budget<=0||!Live()||!SameSource(other))return false;
            if(!burn)
            {
                var prior=Frame();prior.Card=other;prior.Selected=new[]{p.Status};
                RequireRoleOwners(other,prior,"DropScript");
            }
            deck.Hand.Remove(other);deck.Revision++;budget--;
            if(burn)return true;
            deck.Discard.Add(other);
            if(!Lifecycle(other,other.Drop,"drop"))throw new InvalidOperationException("原虚拟手牌已弃置，其弃牌效果待核。");
            return true;
        }
        bool Lifecycle(RoleDeckCard card,List<RoleEffect> phase,string name)
        {
            try{Invoke(card,phase);return !card.Held&&!card.Unavailable;}
            catch(Exception e) when(e.GetBaseException() is RoleOwnerPending reason){Hold(card,reason,name);return false;}
            catch(Exception ex){card.Unavailable=true;log("event=companion.role-card-excluded unit="+p.InstanceId+" card="+card.Id+" phase="+name+" reason="+ex.GetBaseException().Message);return false;}
        }
        bool SameSource(RoleDeckCard card)
        {
            try{return InstalledCard(card.Id)==card.Source&&(card.Attachment.Length==0||
                GameConfigManager.Instance.GetOne(DataType.EnchTag,card.Attachment) is {} ench&&RowHash(ench)==card.AttachmentSource);}
            catch{return false;}
        }
        void Invoke(RoleDeckCard card,IEnumerable<RoleEffect> commands,bool played=false,RoleProgramFrame? accepted=null)
        {
            if(!SameSource(card))throw new InvalidOperationException("投影原牌或永久附魔已经换版。");
            var frame=accepted??Frame();frame.Card=card;
            if(!Prepare(card,frame,pending:played?"play":ReferenceEquals(commands,card.Draw)?"draw":"drop"))return;
            var config=card.Config??new DataConfig(card.Id,DataType.Card);var e=(ScriptExecutor)config.scriptExecutor;
            if(!card.NativeProgram)e.Self=p.Status;
            var facts=actor.Data;var opposed=Opposite(facts.Side);
            var foes=FightManager.Instance!.statuses.Values.Where(x=>Alive(x)&&EffectiveSide(x)==opposed)
                .OrderBy(x=>x.InstanceId,StringComparer.Ordinal).Cast<IStatusManager>().ToArray();
            if(accepted==null)frame.Selected=played?RoleTargets(card,frame):new[]{p.Status};
            RequireRoleOwners(card,frame,played?"PreUseScript":ReferenceEquals(commands,card.Draw)?"DrawScript":"DropScript",played?"UseScript":"");
            var single=frame.Selected.FirstOrDefault();
            var prior=currentAction;
            var slot=new ActionSlot(actor.Unit,facts.Token,played?++actor.LocalSlots:actor.LocalSlots,Player(facts.Owner),Player(facts.Controller),
                facts.Team,facts.Side,facts.TargetPolicy,facts.Sequence,facts.ControlSlots,facts.FormSlots,activeSlot)
                {ControlLease=facts.ControlLease,FormLease=FormKey(facts)};
            bool completed=false;
            try
            {
            if(played)
            {
                activeSlot=slot;
                var id=Hash(facts.Token,Invariant(slot.Number),card.Id);frame.Action=id;
                currentAction=new Aura.Core.Api.Companions.CompanionActionFact(id,actor.Unit,slot.Owner,slot.Controller,slot.Team,slot.Side,null,card.Id,single?.InstanceId,authority!.LocalPlayer.Id,false)
                    {ControlStep=facts.ControlSlots>0?facts.ControlOrigin:null,BorrowedStep=facts.FormSlots>0?facts.FormOrigin:null};
                actions[(battle,id)]=currentAction;RecordAction(actor,currentAction,slot.Number);OriginalRecordSlot?.Invoke(battle,id);
                EventCenter.Instance.EventTrigger("Action"+p.InstanceId,new ActionData(config,p.InstanceId));
            }
            if(card.NativeProgram)RunRolePhase(card,played?"UseScript":ReferenceEquals(commands,card.Draw)?"DrawScript":"DropScript",frame);
            else foreach(var command in commands)
            {
                if(--budget<0||!Live())return;
                if(command.Method=="DrawCount"){Draw(int.Parse(command.Argument,CultureInfo.InvariantCulture));continue;}
                if(command.Method=="ChangePower"){deck.Energy=(int)Math.Min(deck.MaxEnergy,(long)deck.Energy+int.Parse(command.Argument,CultureInfo.InvariantCulture));continue;}
                var targets=command.Target==RoleTarget.Self?new[]{p.Status}:command.Target==RoleTarget.Enemies?foes:
                    single==null?Array.Empty<IStatusManager>():new[]{single};
                e.status=null;e.SetStatus(targets.Where(x=>ReferenceEquals(RoleBody(x.InstanceId),x)));e.Target=single;
                if(e.Object.Count==0)continue;
                switch(command.Method)
                {
                    case "Damage":e.Damage(command.Argument,command.Extra==""?"Normal":command.Extra);break;
                    case "ChangeDefence":e.ChangeDefence(command.Argument);break;
                    case "Heal":case "ChangeHp":e.ChangeHp(command.Argument);break;
                    case "AddBuff":e.AddBuff(command.Argument,command.Extra);break;
                    case "RemoveBuff":e.RemoveBuff(command.Argument);break;
                }
            }
            if(played&&Live())
            {
                EventCenter.Instance.EventTrigger("ActionAfter"+p.InstanceId,new ActionData(config,p.InstanceId));
                p.Status.CheckAllBuff("ReducePerUse");
                if(card.NativeProgram&&card.Combo)RoleCombo(frame);
                deck.LastPlayed=card;
            }
            completed=true;
            }
            finally{if(played){currentAction=prior;EndActionSlot(slot,completed);}}
        }
        try
        {
            deck.Revision++;deck.Energy=deck.MaxEnergy;
            foreach(var prior in deck.Hand.Where(c=>c.Held&&!c.Unavailable&&c.ReconsiderAfter<=deck.Round).ToArray())
            {
                string phase=prior.HeldPhase;prior.Held=false;
                if(!SameSource(prior)){prior.Unavailable=true;deck.Hand.Remove(prior);deck.Unresolved.Add(prior);continue;}
                var f=Frame();
                if(!Prepare(prior,f,true,phase))continue;
                if(phase=="draw")Lifecycle(prior,prior.Draw,"draw");
                if(phase=="drop"&&Lifecycle(prior,prior.Drop,"drop"))
                {
                    deck.Hand.Remove(prior);deck.Revision++;
                    if(!prior.Burn||prior.Config?.Vars.GetValueOrDefault("NeedRemove","False")!="True")deck.Discard.Add(prior);
                }
            }
            Draw(5);
            while(budget>0&&Live())
            {
                RoleProgramFrame? approved=null;RoleDeckCard? card=null;
                foreach(var candidate in deck.Hand.ToArray())
                {
                    var frame=Frame();frame.Card=candidate;
                    if(candidate.Held||!Prepare(candidate,frame,true)||RolePrice(candidate,p.Status)>deck.Energy||
                        candidate.Config?.Vars.GetValueOrDefault("Usable","True") is "False" or "0")continue;
                    frame.Selected=RoleTargets(candidate,frame);
                    try{RequireRoleOwners(candidate,frame,"PreUseScript","UseScript");}
                    catch(RoleOwnerPending reason){Hold(candidate,reason,"play");continue;}
                    approved=frame;card=candidate;break;
                }
                if(card==null)break;
                deck.Hand.Remove(card);
                if(!SameSource(card)){log("event=companion.role-card-excluded reason=definition-changed card="+card.Id);Draw(1);continue;}
                int price=RolePrice(card,p.Status);budget--;deck.Energy-=price;deck.Revision++;
                try{Invoke(card,card.Use,true,approved);}
                catch(Exception e){card.Unavailable=true;log("event=companion.role-play-partial unit="+p.InstanceId+" card="+card.Id+" reason="+e.GetBaseException().Message);continue;}
                if(card.Recycle)deck.Hand.Add(card);else if(card.Ouroboros&&!card.Burn)deck.Draw.Insert(0,card);else if(!card.Burn)deck.Discard.Add(card);
                log("event=companion.role-played unit="+p.InstanceId+" player="+deck.Owner+" source="+actor.Data.Step+" round="+deck.Round+" card="+card.Id+" debit="+price+" power="+deck.Energy);
            }
            foreach(var card in deck.Hand.Where(x=>!x.Retain&&!x.Held).ToArray())
            {
                bool available=SameSource(card)&&!card.Unavailable&&Lifecycle(card,card.Drop,"drop");
                if(card.Held)continue;
                deck.Hand.Remove(card);deck.Revision++;
                if(available&&(!card.Burn||card.Config?.Vars.GetValueOrDefault("NeedRemove","False")!="True"))deck.Discard.Add(card);
            }
        }
        catch(Exception ex){RoleIssue(actor.Data.Play,ex.GetBaseException().Message);}
        finally{deck.Playing=false;}
    }
}
