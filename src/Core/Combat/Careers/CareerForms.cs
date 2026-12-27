using System;
using Aura.Core.Content.Catalog;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.UI.Window;
using NativeEvent=Witch.Core.Event.EventInfo;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class FormFace
    {
        internal DataConfig Config=null!;
        internal Dictionary<string,int> Times=null!;
        internal readonly Dictionary<string,NativeEvent> Listeners=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Synthetic=new(StringComparer.Ordinal);
        internal bool Initialized;
    }
    private sealed class FormSession
    {
        internal ScopeRef Battle;internal SessionAccess Owner=null!;internal RoleTable Role=null!;internal StatusManager Body=null!;
        internal string Room="";internal long Epoch;
        internal string Carrier="",OriginalId="",ActiveId="",UsedForm="",Play="",Template="",OriginalForm="",Declaration="";internal int UsedRound=-1,Step;
        internal readonly Dictionary<string,FormFace> Faces=new(StringComparer.Ordinal);
    }
    private sealed class FormCard
    {
        internal ScopeRef Battle;internal string Player="",Provider="",Role="",Template="",Physical="",Declaration="";
        internal DataConfig Data=null!;internal StatusManager Body=null!;
    }
    private readonly Dictionary<DataConfig,FormCard> roleCards=new();
    private readonly Dictionary<(ScopeRef Battle,string Play,int Step),(SessionAccess Owner,FormCard Card,string Carrier)> originalForms=new();
    private FormSession? personalForm;
    private static bool OwnsDisplayedFace(FormSession f)=>f.Faces.TryGetValue(f.ActiveId,out var face)&&
        ReferenceEquals(f.Role.Career,face.Config)&&ReferenceEquals(f.Role.SkillTime,face.Times);
    private bool changingForm;
    private static readonly FieldInfo FormEvents=AccessTools.Field(typeof(EventCenter),"objEventDict");
    private static readonly FieldInfo NativeSkillItems=AccessTools.Field(typeof(FightUI),"skillItems");
    // Use the same active slots that FightUI.UpdateSkill refreshes after a form change.
    internal static IEnumerable<SkillItem> CurrentSkills(string actor)
    {
        var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(ui==null||NativeSkillItems?.GetValue(ui) is not IList slots)yield break;
        foreach(var slot in slots)
            if(slot is SkillItem skill&&skill!=null&&skill.isActiveAndEnabled&&skill.status?.InstanceId==actor&&
                skill.dataConfig?.data!=null&&skill.Vars!=null)yield return skill;
    }
    private static string FormField(IDictionary<string,string> fields,string name)=>fields.TryGetValue(name,out var s)?s:"";
    private static string CareerId(DataConfig d)=>FormField(d.data,"Id");
    private static string[] SkillIds(DataConfig d)=>new[]{FormField(d.data,"Skill1"),FormField(d.data,"Skill2")}.Select(HostContentAccess.SkillId).Where(s=>s.Length!=0).Distinct().ToArray();
    private static CareerFormOption? FormDefinition(string id)
    {
        var config=GameConfigManager.Instance;
        if(!ValidId(id)||config?.AllowedRow(DataType.Career,id) is not IDictionary<string,string> row||
            !config.DataConfigCache.ContainsKey(id)||GameRuntimeData.Instance==null||GameRuntimeData.Instance.IsLocked(id))return null;
        var name=row.Localize("Name");
        string image=RoleArtwork.Card(row,config.GetOne(DataType.RoleData,id));
        return new CareerFormOption(id,string.IsNullOrEmpty(name)?id:name,image);
    }
    private sealed partial class Turn:ICareerFormTurn
    {
        public IReadOnlyList<CareerFormOption> AvailableForms()
        {
            CheckRead();OriginalRecordRole();
            return GameConfigManager.Instance.GetTable(DataType.Career).dataDic.Keys.Select(FormDefinition).Where(x=>x!=null).Select(x=>x!).OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        }
        public void GiveFormCard(string template,string form)
        {
            Check();OriginalRecordRole();
            DataConfig data;
            NativeCombatCards deck;
            try
            {
                var option=FormDefinition(form)??throw new InvalidOperationException("所选职业已失效。");
                if(active.Rule.Spec.FormTemplate!=template||host.cards.Source is not NativeCombatCards source||!source.CanGenerate(template))
                    throw new InvalidOperationException("化身牌模板不可用。");
                deck=source;
                data=deck.PrepareFormCard(template,form,option.Name,option.Portrait);
            }
            catch(Exception ex)
            {
                throw new Presentation.ChoiceRouter.RetrySelection("未能生成化身牌，请重新选择角色或取消。",ex);
            }
            string physical=deck.Identity(data);
            host.roleCards[data]=new FormCard{Battle=Battle,Player=Player.Id,Provider=active.Rule.Provider,Role=form,Template=template,Physical=physical,Declaration=active.Rule.Spec.Career,
                Data=data,Body=(StatusManager)executor.Self};
            var zone=AvailableHandSlots>0?CardZone.Hand:CardZone.Discard;
            GiveNative(physical,zone,null);
            var placed=deck.Read(Player).Find(physical);
            if(placed?.Definition!=template||placed.Zone is not (CardZone.Hand or CardZone.QueuedHand or CardZone.Discard))
                throw new InvalidOperationException("化身牌未到达预期牌区。");
            if(placed.Zone==CardZone.Discard)host.cards.ReceivedInPile(physical,template);
        }
        public bool HasFormCard(string template)
        {
            CheckRead();return executor.dataConfig is DataConfig d&&host.roleCards.TryGetValue(d,out var value)&&value.Template==template&&
                value.Battle.Equals(Battle)&&value.Player==Player.Id&&value.Provider==active.Rule.Provider&&ReferenceEquals(value.Body,executor.Self)&&FormDefinition(value.Role)!=null;
        }
        public void EnterFormCard(string template,string carrier)
        {
            Check();OriginalRecordRole();
            if(!HasFormCard(template)||!active.Rule.Spec.Buffs.Contains(carrier)||CombatCardService.CurrentPlayId==null)
                throw new InvalidOperationException("The original paid form card or its carrier is unavailable.");
            var proof=host.roleCards[(DataConfig)executor.dataConfig];string play=CombatCardService.CurrentPlayId;
            string step=CombatCardService.CurrentEffectStep??"";
            if(!step.StartsWith(play+"/",StringComparison.Ordinal)||!int.TryParse(step.Substring(play.Length+1),out var ordinal)||ordinal<1||
                host.cards.Source is not NativeCombatCards deck||deck.PhysicalSource(executor)!=proof.Physical)
                throw new InvalidOperationException("The physical paid template or its original effect step changed.");
            host.originalForms[(Battle,play,ordinal)]=(source,proof,carrier);
        }
        public void ReleaseForm(string carrier)
        {
            Check();if(host.changingForm||host.personalForm is not FormSession f||!f.Owner.Provider.Equals(source.Provider)||f.Carrier!=carrier||
                !f.Battle.Equals(Battle)||!ReferenceEquals(f.Body,executor.Self))return;
            host.RestorePersonalForm(f,true);
        }
    }
    private string? CaptureFormTarget(ScopeRef scope,OwnerRef player,string physical,string definition)
    {
        if(cards.Source is not NativeCombatCards deck||deck.FormPhysicalData(physical) is not DataConfig data||
            !roleCards.TryGetValue(data,out var form)||form.Physical!=physical||!form.Battle.Equals(scope)||form.Player!=player.Id||
            form.Template!=definition||!ReferenceEquals(form.Body,FightPlayer.Instance?.Status))return null;
        return form.Role;
    }
    private void CompleteFormPayment(ScopeRef scope,PublicCardPlay receipt)
    {
        if(!receipt.NativeAdventure||receipt.OriginalFormTarget==null)return;
        foreach(int step in receipt.SuccessfulEffectSteps)
        {
            var key=(scope,receipt.PlayId,step);
            if(!originalForms.TryGetValue(key,out var request))continue;
            originalForms.Remove(key);
            if(request.Card.Role!=receipt.OriginalFormTarget||request.Card.Player!=receipt.Player.Id||request.Card.Template!=receipt.Definition)continue;
            EnterPersonalForm(request.Owner,scope,request.Card,request.Carrier,receipt.PlayId,step);
        }
    }
    private void EnterPersonalForm(SessionAccess owner,ScopeRef battle,FormCard proof,string carrier,string play,int step)
    {
        if(nativeFormProviders.Count==0||changingForm||!owner.IsActive||!scopes.IsLive(battle)||RoleTable.Instance?.Id!=proof.Player||!NativeCareerStatusImage.CanAct(proof.Body))
            throw new InvalidOperationException("Original form scope or owner expired.");
        if(personalForm!=null&&(!OwnsDisplayedFace(personalForm)||!ReferenceEquals(personalForm.Role,RoleTable.Instance)||!ReferenceEquals(personalForm.Body,proof.Body)||!personalForm.Battle.Equals(battle)))
            RestorePersonalForm(personalForm,false);
        var role=RoleTable.Instance;
        if(personalForm==null)
        {
            var id=CareerId(role.Career);
            var room=network.CurrentMembership;
            personalForm=new FormSession{Role=role,Body=proof.Body,Battle=battle,Owner=owner,OriginalId=id,ActiveId=id,Carrier=carrier,Room=room.RoomId,Epoch=room.Generation};
            personalForm.Faces[id]=new FormFace{Config=role.Career,Times=role.SkillTime,Initialized=true};
            if(usedFormSkills.TryGetValue((battle,proof.Player),out var used)&&ReferenceEquals(used.Role,role)&&ReferenceEquals(used.Body,proof.Body))
            {personalForm.UsedRound=used.Round;personalForm.UsedForm=used.Career;}
        }
        var f=personalForm;
        if(!f.Owner.Provider.Equals(owner.Provider)||f.Carrier!=carrier)throw new InvalidOperationException("Another form provider owns the active carrier.");
        changingForm=true;
        try
        {
            if(f.Body.GetBuff(carrier)==null&&f.Body.AddBuff(carrier,1)==null)throw new InvalidOperationException("Native form carrier could not be applied.");
            if(f.ActiveId!=proof.Role)
            {
                // A repeated choice of the same career leaves the existing
                // visible form and its authenticated origin in place.
                f.Play=play;f.Step=step;f.Template=proof.Template;f.OriginalForm=proof.Role;f.Declaration=proof.Declaration;
                SuspendFace(f);if(!f.Faces.TryGetValue(proof.Role,out var next))
                    f.Faces[proof.Role]=next=new FormFace{Config=new DataConfig(proof.Role,DataType.Career),Times=new Dictionary<string,int>(StringComparer.Ordinal)};
                DisplayFace(f,proof.Role,next,true);
            }
        }
        catch{RestorePersonalForm(f,true);throw;}
        finally{changingForm=false;}
    }
    private static Dictionary<string,Dictionary<object,NativeEvent>> NativeListeners()=>
        (Dictionary<string,Dictionary<object,NativeEvent>>)FormEvents.GetValue(EventCenter.Instance);
    private void SuspendFace(FormSession f)
    {
        var face=f.Faces[f.ActiveId];
        if(active.TryGetValue(f.ActiveId,out var prior)&&Live(prior))Send(prior,CareerMoment.FormSuspended,f.ActiveId);
        foreach(string id in face.Synthetic)if(face.Times.TryGetValue(id,out int cooldown)&&cooldown==1)face.Times[id]=0;
        face.Synthetic.Clear();
        DetachFormListeners(f,face);
    }
    private static void DetachFormListeners(FormSession f,FormFace face)
    {
        var script=(ScriptExecutor)face.Config.scriptExecutor;
        foreach(var pair in NativeListeners())if(pair.Value.TryGetValue(script,out var action)){face.Listeners[pair.Key]=action;pair.Value.Remove(script);}
        foreach(var property in script.handlers)f.Role.PropertyChanged-=property;
    }
    private void DisplayFace(FormSession f,string id,FormFace face,bool linked)
    {
        f.Role.Career=face.Config;f.Role.SkillTime=face.Times;f.ActiveId=id;
        var script=(ScriptExecutor)face.Config.scriptExecutor;
        script.Self=f.Body;script.Object.Clear();script.Object.Add(f.Body);
        foreach(var a in active.Values.Where(a=>ReferenceEquals(a.Unit,f.Body)))
        {a.Executor=script;a.OwnCareer=a.Rule.Spec.Career==id;}
        bool first=!face.Initialized;
        if(first){face.Initialized=true;script.RunScript("SkillScript");}
        else
        {
            var table=NativeListeners();
            foreach(var saved in face.Listeners)
            {if(!table.TryGetValue(saved.Key,out var map))table[saved.Key]=map=new Dictionary<object,NativeEvent>();map[script]=saved.Value;}
            face.Listeners.Clear();
            foreach(var property in script.handlers){f.Role.PropertyChanged-=property;f.Role.PropertyChanged+=property;}
        }
        foreach(string skill in SkillIds(face.Config))if(!face.Times.ContainsKey(skill))face.Times[skill]=0;
        if(linked)LinkFormCooldown(f,id,face);
        if(active.TryGetValue(id,out var career)&&Live(career))Send(career,first?CareerMoment.FormFirstEntered:CareerMoment.FormResumed,id);
        if(FightPlayer.Instance!=null&&ReferenceEquals(FightPlayer.Instance.Status,f.Body))
        {
            FightPlayer.Instance.ResetId(id);f.Body.ResetAnimator(false);RebuildFormSkills();
            Presentation.Media.NativeMediaSignals.FormChanged(f.Body,face.Config,id!=f.OriginalId);
            PublishForm(f,id);
        }
    }
    private void LinkFormCooldown(FormSession f,string id,FormFace face)=>
        LinkFormCooldown(f.UsedRound,TurnNumber(f.Battle),f.UsedForm,id,SkillIds(face.Config),face.Times,face.Synthetic);
    internal static void LinkFormCooldown(int usedRound,int round,string usedForm,string id,IEnumerable<string> skills,
        IDictionary<string,int> times,ISet<string> linked)
    {
        if(usedRound!=round||usedForm.Length==0||usedForm==id)return;
        foreach(string skill in skills)
            if(times.TryGetValue(skill,out int remaining)&&remaining==0){times[skill]=1;linked.Add(skill);}
    }
    private static void RebuildFormSkills()
    {
        var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");if(ui==null)return;
        if(NativeSkillItems.GetValue(ui) is IList list)list.Clear();
        var data=RoleTable.Instance.Career.data;
        bool two=FormField(data,"ActionImage2").Length>0;
        ui.transform.Find("Left/Skill1")?.gameObject.SetActive(!two&&FormField(data,"ActionImage1").Length>0);
        ui.transform.Find("Left/Skill2")?.gameObject.SetActive(two);
        ui.InitSkill();ui.UpdateSkill();
    }
    private void RestorePersonalForm(FormSession f,bool resume)
    {
        if(!ReferenceEquals(personalForm,f))return;
        bool prior=changingForm;changingForm=true;
        try
        {
            if(f.ActiveId!=f.OriginalId)
            {
                if(OwnsDisplayedFace(f))
                {
                    SuspendFace(f);
                    var original=f.Faces[f.OriginalId];
                    if(OwnsDisplayedFace(f)&&ReferenceEquals(RoleTable.Instance,f.Role)&&ReferenceEquals(FightPlayer.Instance?.Status,f.Body)&&resume)DisplayFace(f,f.OriginalId,original,false);
                    else if(OwnsDisplayedFace(f))
                    {
                        f.Role.Career=original.Config;f.Role.SkillTime=original.Times;f.ActiveId=f.OriginalId;
                        if(ReferenceEquals(RoleTable.Instance,f.Role)&&ReferenceEquals(FightPlayer.Instance?.Status,f.Body))
                        {
                            FightPlayer.Instance.ResetId(f.OriginalId);f.Body.ResetAnimator(false);
                            Presentation.Media.NativeMediaSignals.FormChanged(f.Body,original.Config,false);
                        }
                    }
                }
                else if(!ReferenceEquals(f.Role.Career,f.Faces[f.ActiveId].Config))DetachFormListeners(f,f.Faces[f.ActiveId]);
            }
            if(f.Body!=null&&f.Body.GetBuff(f.Carrier)!=null)f.Body.RemoveBuff(f.Carrier);
        }
        finally{personalForm=null;changingForm=prior;}
    }
}
