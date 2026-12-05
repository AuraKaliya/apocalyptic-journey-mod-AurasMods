using System;
using System.Collections.Generic;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class ElementQuote
    {
        internal CompanionProjectionService World=null!;
        internal Actor Actor=null!;internal ScriptExecutor Script=null!;
        internal StatusManager Source=null!,Victim=null!;
        internal ElementCommand Command=null!;internal ElementResult Result=null!;
        internal bool Captured,ApplyLocally;
        internal string OriginalType="";
    }
    [ThreadStatic] private static ElementQuote? elementQuote;
    private readonly Dictionary<(ScopeRef Scope,string Plan,string Stamp),StatusManager> elementBodies=new();
    private StatusManager? RememberElementBody(Actor actor,string plan,ElementBody confirmed)
    {
        var key=(actor.Unit.Battle,plan,confirmed.Stamp);
        if(FightManager.Instance?.statuses==null)return null;
        FightManager.Instance.statuses.TryGetValue(confirmed.Id,out var indexed);
        if(elementBodies.TryGetValue(key,out var prior))
        {
            if(prior==null||indexed!=null&&!ReferenceEquals(indexed,prior))return null;
            if(Alive(prior))return ReferenceEquals(indexed,prior)&&OriginalTargetStamp(actor,prior)==confirmed.Stamp?prior:null;
            return prior;
        }
        if(indexed==null||!Alive(indexed)||OriginalTargetStamp(actor,indexed)!=confirmed.Stamp||NativeIntentOwner(indexed)!=confirmed.Writer)return null;
        elementBodies.Add(key,indexed);return indexed;
    }
    private static bool CaptureElementQuote(ScriptExecutor script,string method,string[] args,ref bool result)
    {
        var q=elementQuote;
        if(q==null||q.Script!=script||method!="OnlineDamage"||!ReferenceEquals(script.status,q.Victim))return false;
        if(q.Captured||!ReferenceEquals(script.Self,q.Source)||!ReferenceEquals(RoleBody(q.Victim.InstanceId),q.Victim)||
            !ReferenceEquals(RoleBody(q.Source.InstanceId),q.Source)||!Alive(q.Source)||!Alive(q.Victim)||FightUI.IsReset||
            q.World.OriginalTargetStamp(q.Actor,q.Victim)!=q.Command.Stamp||!NativeCompanions.IsRoleWriter(q.Source)||
            args.Length!=4||args[1]!=script.dataConfig.data["Id"]||args[2]!=q.Source.InstanceId||args[3]!=q.OriginalType||
            !int.TryParse(args[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out int value)||value<0)
            throw new InvalidOperationException("原技能在伤害计算期间更换了来源、受益身体或类型。");
        q.Result.Value=value;q.Result.Type=args[3];q.Captured=true;result=!q.ApplyLocally;return true;
    }
    private void ApplyElement(ScopeRef scope,ElementCommand w,ElementResult result)
    {
        result.State="OriginalUnavailable";result.Reason="原战斗或真实身体不再可核。";
        if(!scopes.IsLive(scope)||w.Room!=room||w.Members!=roomGeneration||FightUI.IsReset||FightManager.Instance==null||FightManager.Instance.IsFake||
            !deliveryOrigins.TryGetValue((scope,w.Plan),out var original)||original.Plan.Element is not ElementPlan plan||
            w.Token!=original.Plan.Token||w.Source!=original.Actor.Unit.InstanceId||w.Action!=Hash(w.Token,Invariant(w.Slot),original.Plan.Card))return;
        if(w.Method=="CrystalTarget")
        {
            var held=Array.Find(plan.Bodies,t=>t.Id==w.Target&&t.Stamp==w.Stamp&&t.Writer==w.Writer);
            if(held==null||w.Job!=w.Plan)return;
            var candidate=RememberElementBody(original.Actor,original.Plan.Key,held);
            result.Alive=candidate!=null&&Alive(candidate)&&NativeCompanions.IsRoleWriter(candidate)&&
                NativeIntentOwner(candidate)==held.Writer&&EffectiveSide(candidate).ToString()==held.Side;
            if(result.Alive){result.Hp=candidate!.CurHp;result.Maximum=candidate.MaxHp;result.Shield=candidate.Defend;}
            result.Seen=true;result.State="Applied";result.Reason="";return;
        }
        if(w.Method=="CrystalShield")
        {
            if(w.Job!=w.Plan&&Array.IndexOf(plan.CrystalPercents,w.Amount)>=0)ApplyOriginalCrystal(original.Actor,original.Plan,w,result);
            return;
        }
        if(!actors.TryGetValue((scope,w.Source),out var actor)||!ReferenceEquals(actor,original.Actor)||actor.Data.Retired||actor.Data.Token!=w.Token||
            actor.Model is not Partner body||body.Status is not StatusManager source||
            !ReferenceEquals(RoleBody(w.Source),source)||!Alive(source)||original.Card.Physical.dataConfig.scriptExecutor is not ScriptExecutor script||
            CarrySource(DataType.EnemyCard,original.Plan.Card,script.dataConfig.data)!=original.Plan.Donor)return;
        var targetStamp=Array.Find(plan.Bodies,t=>t.Id==w.Target&&t.Stamp==w.Stamp);
        bool quote=w.Method is "Quote" or "OriginalHit";
        if(targetStamp==null||RememberElementBody(actor,original.Plan.Key,targetStamp) is not StatusManager target||
            Alive(target)&&(NativeIntentOwner(target)!=targetStamp.Writer||EffectiveSide(target).ToString()!=targetStamp.Side)||
            (quote?!NativeCompanions.IsRoleWriter(source)||NativeIntentOwner(source)!=w.Writer:!NativeCompanions.IsRoleWriter(target)||targetStamp.Writer!=w.Writer))return;
        var rules=OriginalElements(actor,plan);
        int Level(string id)
        {
            if(!plan.Sources.TryGetValue(id,out var expected))
            {
                var other=Array.Find(original.Plan.Effects,s=>s.Kind=="buff.apply"&&s.Buff==id);
                expected=other?.BuffSource??throw new InvalidOperationException("此状态未在原出手声明中冻结。");
            }
            if(!GearStatusMatches(target,id,expected))throw new InvalidOperationException("原生状态实现或已经生效的受体不同："+id);
            return target.GetBuff(id)?.buffConfig.Level??0;
        }
        bool current()=>ReferenceEquals(RememberElementBody(actor,original.Plan.Key,targetStamp),target)&&ReferenceEquals(RoleBody(w.Source),source)&&
            (!Alive(target)||NativeIntentOwner(target)==targetStamp.Writer)&&!FightUI.IsReset;
        int observed()=>w.Method is "Consume" or "Add" or "Attach"?Level(w.Buff):w.Method=="Block"?target.Defend:target.CurHp;
        var previousSelf=script.Self;var previousObjects=script.Object;var previousStatus=script.status;var previousTarget=script.Target;
        result.Before=observed();result.State="NeedsReconciliation";result.Reason="未完成原步骤。";
        try
        {
            script.Self=source;script.Target=target;script.Object=new List<IStatusManager>{target};script.status=target;
            if(!current())throw new InvalidOperationException("受益人已在本原生步骤之前换体。");
            bool alive=Alive(target);result.Alive=alive;
            switch(w.Method)
            {
                case "Read":
                    foreach(var a in rules.Attachments)result.Levels.Add(a.Id,Level(a.Buff));
                    break;
                case "Source":
                    if(!ReferenceEquals(source,target)||!NativeCompanions.IsRoleWriter(source))throw new InvalidOperationException("不能读取另一出手者的私有魔力。");
                    var vars=FightManager.Instance.TempVarsMap;
                    if(vars==null||vars.Count==0)vars=RoleTable.Instance?.VarsMap;
                    result.Power=vars!=null&&vars.TryGetValue("Strength",out var magic)?Math.Max(0,magic):0;
                    break;
                case "Consume":
                    if(!alive||result.Before!=w.Expected)throw new InvalidOperationException("该附着的原层数已被其他来源改变。");
                    target.RemoveBuff(w.Buff);
                    if(Level(w.Buff)!=0)throw new InvalidOperationException("原附着尚未完全消耗。");
                    break;
                case "Quote":case "OriginalHit":
                    if(!alive)break;
                    if(w.Method=="OriginalHit"&&!NativeCompanions.IsRoleWriter(target))throw new InvalidOperationException("目标的原生写入席已变化。");
                    var prior=elementQuote;var q=new ElementQuote{World=this,Actor=actor,Source=source,Victim=target,Script=script,Command=w,Result=result,
                        ApplyLocally=w.Method=="OriginalHit",OriginalType=w.Type!="Dot"&&source.GetBuff("buff_newmoon")!=null?"True":w.Type};
                    try{elementQuote=q;script.status=null;script.Damage(Invariant(w.Amount),w.Type);}
                    finally{elementQuote=prior;}
                    if(!q.Captured)throw new InvalidOperationException("原来源的伤害没有到达原传输分派点。");
                    break;
                case "Hit":
                    if(alive)script.OnlineDamage(Invariant(w.Amount),original.Plan.Card,w.Source,w.Type);
                    break;
                case "Block":
                    if(alive)script.ChangeDefence(Invariant(w.Amount));
                    break;
                case "Heal":
                    if(alive)script.ChangeHp(Invariant(w.Amount));
                    break;
                case "Add":
                    if(alive&&w.Amount>0)target.AddBuff(w.Buff,w.Amount);
                    break;
                case "Attach":
                    // An original rebirth body can retain an attachment immediately after lethal damage.
                    if(result.Before<w.Limit&&w.Amount>0)target.AddBuff(w.Buff,Math.Min(w.Amount,w.Limit-result.Before));
                    break;
                default:throw new InvalidOperationException("未知的原元素步骤。");
            }
            result.State="Applied";result.Reason="";
        }
        finally
        {
            script.Self=previousSelf;script.Target=previousTarget;script.Object=previousObjects;script.status=previousStatus;
            bool same=current();
            if(same){result.Hp=target.CurHp;result.Maximum=target.MaxHp;result.Shield=target.Defend;result.After=observed();result.Alive=Alive(target);result.Seen=true;}
            else{result.State="NeedsReconciliation";result.Reason="已到达原步骤，但原身体无法在写后核对。";}
        }
    }
    private void ApplyOriginalCrystal(Actor actor,FrozenIntent intent,ElementCommand w,ElementResult result)
    {
        var binding=Array.Find(intent.Element!.Bodies,t=>t.Id==w.Target&&t.Stamp==w.Stamp&&t.Writer==w.Writer);
        if(binding==null||RememberElementBody(actor,intent.Key,binding) is not StatusManager target)return;
        bool current()=>!FightUI.IsReset&&Alive(target)&&NativeCompanions.IsRoleWriter(target)&&NativeIntentOwner(target)==binding.Writer&&
            ReferenceEquals(RememberElementBody(actor,intent.Key,binding),target)&&EffectiveSide(target).ToString()==binding.Side;
        if(!current())return;
        result.Before=target.Defend;result.State="NeedsReconciliation";result.Reason="结晶尚待核对原收取者的护盾。";
        try
        {
            long gain=Math.Max(1L,(long)target.MaxHp*w.Amount/100);
            target.Defend=(int)Math.Max(0L,Math.Min(int.MaxValue,gain+target.Defend));
            target.UpdateStatus(true);
            result.State="Applied";result.Reason="";
        }
        finally
        {
            if(current()){result.Seen=true;result.Alive=true;result.Hp=target.CurHp;result.Maximum=target.MaxHp;result.After=result.Shield=target.Defend;}
            else{result.State="NeedsReconciliation";result.Reason="结晶写入后原收取者已换体或退场。";}
        }
    }
}
