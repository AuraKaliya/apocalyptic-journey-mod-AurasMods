using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using HarmonyLib;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class VisualForm
    {
        public string Player="",Role="",Career="",Carrier="",Template="",Action="",Room="",Seat="",OriginalForm="";
        public long Epoch,Sequence;public int Birth,Step;public bool Returning;
    }
    private sealed class PendingForm
    {
        internal ScopeRef Scope;internal VisualForm Row=null!;internal NetworkTicket? Ticket;internal double Retry;
    }
    private readonly Dictionary<(ScopeRef Scope,string Player),VisualForm> formViews=new();
    // A grant can reach the host after a later form (or restoration). Keep the
    // authenticated action separate from the one current visual per player.
    private readonly Dictionary<(ScopeRef Scope,string Player,string Origin),VisualForm> formOrigins=new();
    private static string FormOrigin(string play,int step)=>play+"/"+step.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal string? SeatFormOrigin(ScopeRef scope,string player,string career)=>
        personalForm is {} f&&f.Battle.Equals(scope)&&f.Role.Id==player&&f.ActiveId==career&&career!=f.OriginalId&&
        ReferenceEquals(f.Body,FightPlayer.Instance?.Status)&&ReferenceEquals(f.Role,RoleTable.Instance)&&OwnsDisplayedFace(f)?
        FormOrigin(f.Play,f.Step):null;
    internal bool HasSeatForm(ScopeRef scope,string player,string career,string origin)=>
        formOrigins.TryGetValue((scope,player,origin),out var row)&&row.Role==career&&
        row.Room==network.CurrentMembership.RoomId&&row.Epoch==network.CurrentMembership.Generation&&
        RankSeat(scope,row.Seat,row.Room,row.Epoch)&&fieldBodies.TryGetValue((scope,player),out var body)&&body.Birth==row.Birth;
    private readonly Dictionary<(ScopeRef Scope,string Player,string Action),PublicCardPlay> formPaid=new();
    private readonly Dictionary<(ScopeRef Scope,string Player,string Seat),long> formNumbers=new();
    private sealed class VisualLease
    {
        internal StatusManager Body=null!;internal FightManager.RoleData Actor=null!;
        internal DataConfig Original=null!,Displayed=null!;
        internal string Version="";
    }
    private readonly Dictionary<(ScopeRef Scope,string Player),VisualLease> appliedForms=new();
    internal DataConfig? DisplayedForm(ScopeRef scope,string player)
    {
        if(FightManager.Instance is not {} fight||!fight.statuses.TryGetValue(player,out var body)||body==null)return null;
        if(personalForm is {} f&&f.Battle.Equals(scope)&&f.Role.Id==player&&ReferenceEquals(f.Role,RoleTable.Instance)&&
            ReferenceEquals(f.Body,body)&&f.ActiveId!=f.OriginalId&&OwnsDisplayedFace(f))return f.Role.Career;
        return appliedForms.TryGetValue((scope,player),out var view)&&ReferenceEquals(view.Body,body)&&
            ReferenceEquals(view.Actor.career,view.Displayed)&&fight.roleQueue.Contains(view.Actor)?view.Displayed:null;
    }
    private readonly List<PendingForm> pendingForms=new();
    private sealed class DeferredVisual
    {
        internal FormSession Original=null!;internal string Role="",Play="",Template="",Selected="",Declaration="";internal int Step;
    }
    private readonly List<DeferredVisual> deferredForms=new();
    private IDisposable? formProjection;
    private Harmony? formSerialization;
    private readonly Dictionary<Type,FieldInfo> nativeFormProviders=new();
    private void ConfigureForms()
    {
        Result<Unit> Valid(NetworkActionContext<VisualForm> c)
        {
            var row=c.Payload;var room=network.CurrentMembership;
            if(row==null||row.Player!=c.Player.Id||!IsFieldAuthority||row.Room!=room.RoomId||row.Epoch!=room.Generation||!RankSeat(c.Scope,row.Seat,row.Room,row.Epoch)||
                !ValidId(row.Role)||!ValidId(row.OriginalForm)||row.Birth<1||row.Step<1||row.Sequence<1||!Guid.TryParseExact(row.Action,"N",out _)||
                GameConfigManager.Instance.AllowedRow(DataType.Career,row.Role)==null)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original form owner, career or battle is unavailable.");
            formViews.TryGetValue((c.Scope,row.Player),out var old);
            bool returning=old!=null&&row.Returning&&old.Career==row.Career&&old.Carrier==row.Carrier&&old.Seat==row.Seat&&old.Birth==row.Birth;
            if(!returning&&(!declarations.TryGetValue(row.Career,out var rule)||!rule.Spec.Cards.Contains(row.Template)||!rule.Spec.Buffs.Contains(row.Carrier)||!rule.Handlers.Keys.Any(h=>h.IsActive)))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This career no longer owns the original form template and carrier.");
            if(!formPaid.TryGetValue((c.Scope,row.Player,row.Action),out var play)||!play.NativeAdventure||!play.SuccessfulEffectSteps.Contains(row.Step))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the original successful paid form card.");
            if(play.Definition!=row.Template||play.OriginalFormTarget!=row.OriginalForm||!row.Returning&&row.Role!=row.OriginalForm)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"The accepted physical template points to a different career.");
            if(!fieldBodies.TryGetValue((c.Scope,row.Player),out var body))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the original authenticated player body.");
            if(body.Birth!=row.Birth)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The original form body retired.");
            if(old!=null&&old.Seat==row.Seat&&old.Sequence==row.Sequence&&!SameVisual(old,row))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The form sequence already has another owner.");
            var original=GameServer.Instance?.RoleTables!=null&&GameServer.Instance.RoleTables.TryGetValue(row.Player,out var role)?CareerId(role.Career):null;
            if(row.Returning&&(original==null||visualOriginal(c.Scope,row.Player)!=row.Role))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"Restoration must address the original native role.");
            return Result<Unit>.Success(Unit.Value);
        }
        string? visualOriginal(ScopeRef s,string p)
        {
            if(personalForm is FormSession f&&f.Battle.Equals(s)&&f.Role.Id==p)return f.OriginalId;
            if(GameServer.Instance?.RoleTables?.TryGetValue(p,out var r)==true)return CareerId(r.Career);
            return null;
        }
        var register=commands.RegisterNetworkAction<VisualForm>(new NetworkActionSpec("ReportNativeCareerForm",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Career.OriginalForm.v1","Career.BindNativeForm.v1","Career.FormReceipt.v1"),Valid,(stage,c)=>{
                var row=c.Payload;var key=(c.Scope,row.Player);
                var saved=transactions.StageMemory(system,stage,"form/"+row.Player,()=>Valid(c),()=>
                {
                    if(!row.Returning)formOrigins[(c.Scope,row.Player,FormOrigin(row.Action,row.Step))]=row;
                    if(!formViews.TryGetValue(key,out var last)||last.Seat!=row.Seat||last.Sequence<row.Sequence)
                        formViews[key]=row;
                },()=>
                {
                    if(formViews.TryGetValue(key,out var current)&&ReferenceEquals(current,row))
                    {ApplyVisual(c.Scope,row);network.ProjectionsChanged();}
                });
                return saved.IsSuccess?NetworkCommandWire.TextReceipt(row.Role):Result<string>.Failure(saved.Error);
            });
        if(!register.IsSuccess)throw new InvalidOperationException(register.Error.Message);
        formProjection=network.RegisterMemberProjection("Career.FormView.v1",(scope,_)=>{
            var room=network.CurrentMembership;
            return formViews.Where(x=>x.Key.Scope.Equals(scope)&&x.Value.Room==room.RoomId&&x.Value.Epoch==room.Generation)
                .ToDictionary(x=>x.Key.Player,x=>JsonConvert.SerializeObject(x.Value),StringComparer.Ordinal);
        },(scope,delta)=>{
            if(IsFieldAuthority)return;var room=network.CurrentMembership;
            foreach(var pair in delta)
            {
                if(pair.Value==null){formViews.Remove((scope,pair.Key));RestoreVisual((scope,pair.Key));continue;}
                var row=JsonConvert.DeserializeObject<VisualForm>(pair.Value);
                if(row==null||row.Player!=pair.Key||row.Room!=room.RoomId||row.Epoch!=room.Generation||!room.Members.Contains(row.Player))continue;
                if(!formViews.TryGetValue((scope,row.Player),out var old)||old.Seat!=row.Seat||old.Sequence<row.Sequence)formViews[(scope,row.Player)]=row;
            }
        });
        cards.CapturePhysicalForm=CaptureFormTarget;cards.LocalFormPayment+=CompleteFormPayment;
        cards.RecordPayment+=RememberFormPayment;InstallFormSerialization();
    }
    private static bool SameVisual(VisualForm a,VisualForm b)=>a.Action==b.Action&&a.Step==b.Step&&a.Role==b.Role&&a.Returning==b.Returning&&a.Career==b.Career&&a.Birth==b.Birth&&
        a.OriginalForm==b.OriginalForm&&a.Template==b.Template&&a.Carrier==b.Carrier;
    private void RememberFormPayment(ScopeRef scope,PublicCardPlay play){if(play.NativeAdventure&&play.OriginalFormTarget!=null&&play.SuccessfulEffectSteps.Count>0)formPaid[(scope,play.Player.Id,play.PlayId)]=play;}
    internal sealed class FormSkillUse
    {
        internal DifficultySkill? Difficulty;
        internal ScopeRef Battle;internal int Round;internal long RoleReset;internal RoleTable Role=null!;internal StatusManager Body=null!;
        internal string Actor="",Career="",Skill="";
    }
    private readonly Dictionary<(ScopeRef Battle,string Actor),FormSkillUse> usedFormSkills=new();
    private long formRoleReset;
    internal FormSkillUse? OriginalFormSkill(ScopeRef battle,string actor,string skill)
    {
        var role=RoleTable.Instance;var body=FightPlayer.Instance?.Status as StatusManager;
        if(!scopes.IsLive(battle)||!scopes.ProfileReady||scopes.LocalPlayer.Id!=actor||role==null||role.Id!=actor||body==null||
            !SkillIds(role.Career).Contains(skill))return null;
        return new FormSkillUse{Battle=battle,Round=TurnNumber(battle),RoleReset=formRoleReset,Role=role,Body=body,Actor=actor,Career=CareerId(role.Career),Skill=skill,
            Difficulty=FreezeDifficultySkill(battle,role,skill)};
    }
    internal void ConfirmedFormSkill(FormSkillUse? use)
    {
        if(use==null||use.RoleReset!=formRoleReset||!scopes.IsLive(use.Battle)||!ReferenceEquals(RoleTable.Instance,use.Role)||!ReferenceEquals(FightPlayer.Instance?.Status,use.Body)||
            scopes.LocalPlayer.Id!=use.Actor||TurnNumber(use.Battle)!=use.Round)return;
        ResolveDifficultySkill(use);
        usedFormSkills[(use.Battle,use.Actor)]=use;
        if(personalForm is not FormSession f||!f.Battle.Equals(use.Battle)||!ReferenceEquals(f.Body,use.Body)||!ReferenceEquals(f.Role,use.Role))return;
        f.UsedForm=use.Career;f.UsedRound=use.Round;
        if(f.Faces.TryGetValue(use.Career,out var original))original.Synthetic.Remove(use.Skill);
        if(f.ActiveId!=use.Career)LinkFormCooldown(f,f.ActiveId,f.Faces[f.ActiveId]);
    }
    private void PublishForm(FormSession f,string id)
    {
        if(!scopes.IsLive(f.Battle)||f.Play.Length==0||!network.CurrentMembership.Connected)return;
        var fact=new DeferredVisual{Original=f,Role=id,Play=f.Play,Template=f.Template,Selected=f.OriginalForm,Declaration=f.Declaration,Step=f.Step};
        if(!PublishOriginal(fact))deferredForms.Add(fact);
    }
    private bool PublishOriginal(DeferredVisual fact)
    {
        var f=fact.Original;
        if(!scopes.IsLive(f.Battle)||!ReferenceEquals(FightPlayer.Instance?.Status,f.Body)||!ReferenceEquals(RoleTable.Instance,f.Role))return true;
        var current=network.CurrentMembership;if(current.RoomId!=f.Room||current.Generation!=f.Epoch||!current.Connected)return true;
        if(!fieldSlots.TryGetValue(f.Battle,out var slot)||!RankSeat(f.Battle,slot.Nonce,f.Room,f.Epoch))return false;
        ObserveFieldBody(f.Body);if(!fieldBodies.TryGetValue((f.Battle,f.Role.Id),out var born))return false;
        var room=network.CurrentMembership;var sequence=(f.Battle,f.Role.Id,slot.Nonce);formNumbers.TryGetValue(sequence,out long n);
        var row=new VisualForm{Player=f.Role.Id,Role=fact.Role,Career=fact.Declaration,Template=fact.Template,Carrier=f.Carrier,Action=fact.Play,Seat=slot.Nonce,OriginalForm=fact.Selected,Step=fact.Step,
            Birth=born.Birth,Room=room.RoomId,Epoch=room.Generation,Sequence=checked(n+1),Returning=fact.Role==f.OriginalId};formNumbers[sequence]=row.Sequence;
        pendingForms.Add(new PendingForm{Row=row,Scope=f.Battle});return true;
    }
    private void TickForms()
    {
        if(personalForm==null&&deferredForms.Count==0&&formViews.Count==0&&pendingForms.Count==0)return;
        var room=network.CurrentMembership;
        if(personalForm is FormSession f&&(!OwnsDisplayedFace(f)||!f.Owner.IsActive||!scopes.IsLive(f.Battle)||room.RoomId!=f.Room||room.Generation!=f.Epoch||!ReferenceEquals(RoleTable.Instance,f.Role)||
            !ReferenceEquals(FightPlayer.Instance?.Status,f.Body)||FightManager.Instance==null||
            FightManager.Instance.fightType==FightType.Win||FightManager.Instance.fightType==FightType.Loss||FightManager.Instance.fightType==FightType.Escape||f.Body.GetBuff(f.Carrier)==null))
            RestorePersonalForm(f,scopes.IsLive(f.Battle)&&ReferenceEquals(RoleTable.Instance,f.Role));
        foreach(var fact in deferredForms.ToArray()){if(!PublishOriginal(fact))break;deferredForms.Remove(fact);}
        foreach(var previous in formViews.Where(x=>x.Value.Room!=room.RoomId||x.Value.Epoch!=room.Generation||!room.Members.Contains(x.Value.Player)).ToArray())
        {formViews.Remove(previous.Key);RestoreVisual(previous.Key);}
        foreach(var p in pendingForms.ToArray())
        {
            var row=p.Row;if(!scopes.IsLive(p.Scope)||row.Room!=room.RoomId||row.Epoch!=room.Generation){pendingForms.Remove(p);continue;}
            if(!room.Connected){pendingForms.Remove(p);continue;}
            if(p.Retry>UnityEngine.Time.realtimeSinceStartup)continue;p.Retry=UnityEngine.Time.realtimeSinceStartup+.5;
            if(p.Ticket!=null)
            {
                var reply=commands.GetNetworkResult(p.Ticket);
                if(reply.IsSuccess&&reply.Value.Status==OperationStatus.Committed){pendingForms.Remove(p);continue;}
                if(reply.IsSuccess&&reply.Value.Status!=OperationStatus.Accepted)
                {
                    if(reply.Value.Error?.Code!=CoreErrorCode.SourceUnavailable){pendingForms.Remove(p);Diag.For(log, "career.form-rejected")?.Write(("player", row.Player), ("play", row.Action), ("reason", reply.Value.Error?.Message));continue;}
                    p.Ticket=null;
                }
                else continue;
            }
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<VisualForm>(system.Provider.Value+"/ReportNativeCareerForm",1,p.Scope,
                "form/"+row.Action+"/"+row.Sequence+"/"+Guid.NewGuid().ToString("N"),row));
            if(sent.IsSuccess)p.Ticket=sent.Value;
        }
        foreach(var item in formViews.ToArray())ApplyVisual(item.Key.Scope,item.Value);
    }
    private void ApplyVisual(ScopeRef scope,VisualForm row)
    {
        if(!RankSeat(scope,row.Seat,row.Room,row.Epoch)||row.Player==scopes.LocalPlayer.Id||FightManager.Instance is not FightManager fight||
            !fight.statuses.TryGetValue(row.Player,out var target)||target.fatherObject is not OtherPlayer)return;
        ObserveFieldBody(target);if(!fieldBodies.TryGetValue((scope,row.Player),out var birth)||birth.Birth!=row.Birth)return;
        var actor=fight.roleQueue?.FirstOrDefault(r=>r.InstanceId==row.Player);if(actor==null)return;
        string version=row.Seat+"/"+row.Sequence;
        var key=(scope,row.Player);
        if(row.Returning){RestoreVisual(key);return;}
        if(appliedForms.TryGetValue(key,out var old))
        {
            if(!ReferenceEquals(old.Body,target)||!ReferenceEquals(old.Actor,actor)){RestoreVisual(key);old=null;}
            else if(old.Version==version)return;
        }
        var view=old??new VisualLease{Body=target,Actor=actor,Original=actor.career};
        view.Displayed=new DataConfig(row.Role,DataType.Career);actor.career=view.Displayed;view.Version=version;
        appliedForms[key]=view;target.ResetAnimator(false);
        Presentation.Media.NativeMediaSignals.FormChanged(target,view.Displayed,true);
    }
    private void RestoreVisual((ScopeRef Scope,string Player) key)
    {
        if(!appliedForms.TryGetValue(key,out var held))return;
        appliedForms.Remove(key);
        if(!ReferenceEquals(held.Actor.career,held.Displayed))return;
        held.Actor.career=held.Original;
        if(held.Body!=null&&FightManager.Instance?.statuses?.TryGetValue(key.Player,out var live)==true&&ReferenceEquals(live,held.Body))
        {
            held.Body.ResetAnimator(false);
            Presentation.Media.NativeMediaSignals.FormChanged(held.Body,held.Original,false);
        }
    }
    private void ReleaseForms(ScopeRef scope)
    {
        if(personalForm?.Battle.Equals(scope)==true)RestorePersonalForm(personalForm,false);
        foreach(var k in roleCards.Where(p=>p.Value.Battle.Equals(scope)).Select(p=>p.Key).ToArray())roleCards.Remove(k);
        foreach(var k in originalForms.Keys.Where(p=>p.Battle.Equals(scope)).ToArray())originalForms.Remove(k);
        foreach(var k in formPaid.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())formPaid.Remove(k);
        foreach(var k in formOrigins.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())formOrigins.Remove(k);
        foreach(var k in usedFormSkills.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())usedFormSkills.Remove(k);
        foreach(var k in formViews.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())formViews.Remove(k);
        foreach(var k in formNumbers.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())formNumbers.Remove(k);
        foreach(var k in appliedForms.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())RestoreVisual(k);
        pendingForms.RemoveAll(p=>p.Scope.Equals(scope));
        deferredForms.RemoveAll(p=>p.Original.Battle.Equals(scope));
    }
    private void InstallFormSerialization()
    {
        const string id="Aura.Core.Career.NativeRoleSerialization";var harmony=new Harmony(id);
        var restore=AccessTools.DeclaredMethod(typeof(RoleTable),"$Rougamo_ResetFight",new[]{typeof(RoleTable)})??throw new MissingMethodException(typeof(RoleTable).FullName,"$Rougamo_ResetFight");
        harmony.Patch(restore,prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeforeOriginalRoleReset)));
        foreach(var type in new[]{typeof(Fight_Win),typeof(Fight_Escape)})
        {
            var reset=AccessTools.DeclaredMethod(type,"$Rougamo_WinLogic",Type.EmptyTypes)??throw new MissingMethodException(type.FullName,"$Rougamo_WinLogic");
            harmony.Patch(reset,prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(ResetOriginalCooldowns)));
        }
        foreach(string name in new[]{"ReflectionValueProvider","DynamicValueProvider","ExpressionValueProvider"})
        {
            var type=typeof(JsonConvert).Assembly.GetType("Newtonsoft.Json.Serialization."+name);if(type==null)continue;
            var native=type.GetFields(BindingFlags.NonPublic|BindingFlags.Instance).FirstOrDefault(x=>typeof(MemberInfo).IsAssignableFrom(x.FieldType));
            var read=AccessTools.Method(type,"GetValue",new[]{typeof(object)});if(native==null||read==null)continue;
            nativeFormProviders.Add(type,native);harmony.Patch(read,prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(SerializeOriginalRole)));
        }
        formSerialization=harmony;
    }
    private static void ResetOriginalCooldowns()
    {
        var host=CareerScriptBridge.Current;var f=host?.personalForm;
        if(f==null||!ReferenceEquals(f.Role,RoleTable.Instance)||f.ActiveId==f.OriginalId||!OwnsDisplayedFace(f))return;
        var saved=f.Faces[f.OriginalId];foreach(var skill in saved.Times.Keys.ToArray())saved.Times[skill]=0;
        saved.Synthetic.Clear();
    }
    private static void BeforeOriginalRoleReset(RoleTable __instance)
    {
        var host=CareerScriptBridge.Current;if(host==null||!ReferenceEquals(RoleTable.Instance,__instance))return;
        host.formRoleReset++;host.usedFormSkills.Clear();
        var f=host.personalForm;if(f==null||!ReferenceEquals(f.Role,__instance))return;
        try{host.RestorePersonalForm(f,false);}
        catch(Exception error){Diag.For(host.log, "career.form-release-before-reset")?.Write(("reason", error.GetBaseException()));}
    }
    private static bool SerializeOriginalRole(object __instance,object __0,ref object __result)
    {
        var host=CareerScriptBridge.Current;var f=host?.personalForm;
        if(f==null||!ReferenceEquals(__0,f.Role)||f.ActiveId==f.OriginalId||!OwnsDisplayedFace(f)||!host!.nativeFormProviders.TryGetValue(__instance.GetType(),out var provider)||
            provider.GetValue(__instance) is not FieldInfo field||field.DeclaringType!=typeof(RoleTable))return true;
        var original=f.Faces[f.OriginalId];
        if(field.Name=="Career"){__result=original.Config;return false;}
        if(field.Name=="SkillTime"){__result=original.Times;return false;}
        return true;
    }
    private void CloseForms()
    {
        if(personalForm!=null)RestorePersonalForm(personalForm,scopes.IsLive(personalForm.Battle));
        cards.CapturePhysicalForm=null;cards.LocalFormPayment-=CompleteFormPayment;
        cards.RecordPayment-=RememberFormPayment;formProjection?.Dispose();usedFormSkills.Clear();
        foreach(var k in appliedForms.Keys.ToArray())RestoreVisual(k);
        if(formSerialization!=null)formSerialization.UnpatchAll(formSerialization.Id);
        nativeFormProviders.Clear();roleCards.Clear();originalForms.Clear();formViews.Clear();formOrigins.Clear();formPaid.Clear();formNumbers.Clear();appliedForms.Clear();pendingForms.Clear();deferredForms.Clear();
    }
}
