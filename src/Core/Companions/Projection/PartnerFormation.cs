using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal void AttachOnRegistration(Partner unit,string owner)
    {
        if(native is NativeCompanions host&&Initial(unit,owner) is {AttachedToOwner:true} row)
            BindAttachment(host,unit,row,false);
    }
    private static void BindAttachment(NativeCompanions host,Partner unit,WireUnit row,bool late)=>
        host.Attach(unit,row.Owner,row.CapturedForm?row.Species:null,late,row.Health,row.Attack,row.Defense,row.Actions,row.AbsoluteGrowth);
    internal void AttachmentIssue(string unit,Exception error)=>
        Diag.For(log,"companion.attachment-failed")?.Write(("unit",unit),("reason",error.GetBaseException()));
}

internal sealed partial class NativeCompanions
{
    // PatternList also drives turns, targeting, ownership and death. Filter only
    // the two formation calculations, without swapping or editing that list.
    private readonly Dictionary<Partner,PartnerAttachment> attachments=new();
    private readonly Dictionary<Partner,CompanionAttributes> unboundPartners=new();
    internal bool AwaitingOpening(Partner unit)=>unboundPartners.ContainsKey(unit);
    internal void RememberUnboundPartner(Partner unit)=>unboundPartners[unit]=
        new CompanionAttributes(unit.MaxHp,unit.Attack,unit.Defend,unit.MaxActionCount);
    internal static bool AcceptBirthHealth(int original,int current,int maximum,int version)=>
        original>0&&current==original&&maximum==original&&version==0;
    internal static CompanionAttributes LateAttributes(CompanionAttributes original,CompanionAttributes current,
        int attack,int defense,int actions,bool absolute)=>new CompanionAttributes(
            attack:checked(current.Attack+attack-(absolute?original.Attack:0)),
            defense:checked(current.Defense+defense-(absolute?original.Defense:0)),
            actions:checked(current.Actions+actions));
    private static void FormationCount(PatternManager __instance,ref int __result)
    {
        if(active is not {} host||host.attachments.Count==0)return;
        __result-=OutsideFormation(__instance.PatternList,host.attachments);
    }
    private static bool FormationIndex(StatusManager __0,ref int __4)
    {
        if(active is not {} host||host.attachments.Count==0||__0==null||__0.fatherObject is not Partner target)return true;
        if(host.attachments.ContainsKey(target))return false;
        __4-=OutsideFormation(FightManager.Instance.patternManager.PatternList,host.attachments,target);
        return true;
    }
    internal static int OutsideFormation<T,TView>(List<T> units,Dictionary<T,TView> attached,T? before=null) where T:class
    {
        int count=0;
        foreach(var unit in units)
        {
            if(unit==null)continue;
            if(ReferenceEquals(unit,before))break;
            if(attached.ContainsKey(unit))count++;
        }
        return count;
    }
    internal void Attach(Partner unit,string owner,string? species,bool late,int health,int attack,int defense,int actions,bool absolute)
    {
        if(attachments.ContainsKey(unit)||unit.Status is not StatusManager body||FightManager.Instance is not {} fight||
            !fight.patternManager.PatternList.Contains(unit)||!fight.statuses.TryGetValue(unit.InstanceId,out var live)||!ReferenceEquals(body,live)||
            TempDataManager.Instance?.RoleStatusMap.TryGetValue(owner,out var owned)!=true||!owned.Contains(unit.InstanceId))return;
        try
        {
            // RpcAddPartner can precede the host's deployment snapshot. Apply
            // only the missing opening stats. A newer host status, a hit or an
            // already consumed action must survive the late arrival.
            if(unboundPartners.TryGetValue(unit,out var original))
            {
                var current=new CompanionAttributes(attack:unit.Attack,defense:unit.Defend,actions:unit.MaxActionCount);
                var values=LateAttributes(original,current,attack,defense,actions,absolute);
                int maximum=absolute?health:checked(original.Health+health);
                unit.Attack=values.Attack;unit.Defend=values.Defense;unit.MaxActionCount=values.Actions;
                unboundPartners.Remove(unit);
                if(!fight.isServer&&maximum>0&&body.state!=IStatusManager.State.Dead&&
                    AcceptBirthHealth(original.Health,body.CurHp,body.MaxHp,body.LastStatusDataVersion))
                {
                    unit.CurHp=unit.MaxHp=maximum;
                    new StatusDataTransfer(body){curHp=maximum,maxHp=maximum}.Populate(body);
                }
            }
            if(species!=null&&!skins.ContainsKey(unit))
            {
                PrepareSpecies(unit,species);
                body.ResetAnimator(false);
            }
            var view=unit.gameObject.AddComponent<PartnerAttachment>();
            attachments.Add(unit,view);
            view.Bind(body,owner,world.AttachmentIssue);
            if(late)fight.patternManager.UpdatePos();
        }
        catch(Exception error){world.AttachmentIssue(unit.InstanceId,error);}
    }
    internal void Focus(Partner unit,string kind,StatusManager? target)
    {
        if(attachments.TryGetValue(unit,out var view)&&view!=null)view.Focus(kind,target);
    }
    private void Detach(Partner unit)
    {
        unboundPartners.Remove(unit);
        if(attachments.TryGetValue(unit,out var view)&&view!=null)view.Release();
        attachments.Remove(unit);
    }
    private void ClearAttachments()
    {
        unboundPartners.Clear();
        foreach(var unit in attachments.Keys.ToArray())Detach(unit);
    }
}
