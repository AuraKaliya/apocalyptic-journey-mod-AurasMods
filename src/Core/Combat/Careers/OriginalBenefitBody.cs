using System;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Data.Save;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        internal sealed class OriginalBody
        {
            internal ScopeRef Scope;
            internal string Player="",Seat="",Room="",Track="";
            internal int Birth;internal long Members;
            internal SaveInfo Save=null!;internal RoleTable Role=null!;internal StatusManager Body=null!;
        }
        internal OriginalBody? CaptureBenefitBody(ScopeRef scope,string member,string source)
        {
            var room=network.CurrentMembership;var fight=FightManager.Instance;var save=GameSaveManager.GetNowSave();
            if(!IsFieldAuthority||!cards.Current.Equals(scope)||!scopes.IsLive(scope)||fight==null||fight.IsFake||fight.statuses==null||
                !fight.statuses.TryGetValue(member,out var body)||body==null||FieldOwner(body)!=member||save?.roleTable==null||
                !save.roleTable.TryGetValue(member,out var role)||role?.Id!=member)return null;
            ObserveFieldBody(body);if(!fieldBodies.TryGetValue((scope,member),out var known)||!ReferenceEquals(known.Status,body))return null;
            return new OriginalBody{Scope=scope,Player=member,Seat=FieldSlot(scope).Nonce,Room=room.RoomId,Members=room.Generation,
                Birth=known.Birth,Track=source,Save=save,Role=role,Body=body};
        }
        internal bool SameBenefitBody(OriginalBody target)
        {
            var live=CaptureBenefitBody(target.Scope,target.Player,target.Track);
            return live!=null&&target.Seat==live.Seat&&target.Room==live.Room&&target.Members==live.Members&&target.Birth==live.Birth&&
                ReferenceEquals(live.Save,target.Save)&&live.Role.Id==target.Player&&ReferenceEquals(live.Body,target.Body);
        }
        internal bool HasDeliveredStatus(OriginalBody target,string status,string original)
        {
            string id=RankHash("native-benefit",target.Seat,target.Player,target.Track,original,status);
            return SameBenefitBody(target)&&rankResults.TryGetValue((target.Scope,id),out var answer)&&answer.Player==target.Player&&
                answer.Outcome=="Applied"&&answer.After>0&&target.Body.GetBuff(status)?.buffConfig?.Level>0;
        }
        internal bool DeliverStatus(OriginalBody target,string status,int amount,string original,string source="",int? maximum=null)
        {
            if(!SameBenefitBody(target)||amount<=0||maximum<1||source.Length!=0&&OpeningBuffVersion(status)!=source)return false;
            // ReceiveRoleTable can legitimately replace the same member's serialized role during this battle.
            var receiver=CaptureBenefitBody(target.Scope,target.Player,target.Track)!;
            var effect=new CareerRankEffect(1,RankMoment.Named,RankRecipient.Holder,RankBenefit.Buff,amount,buff:status,signal:"OriginalStatus");
            string id=RankHash("native-benefit",target.Seat,target.Player,target.Track,original,status);
            OrderRankBenefit(receiver,effect,amount,id,source,maximumStatus:maximum);
            return rankOrders.ContainsKey((target.Scope,id));
        }
        internal Func<DataType,string,string> OriginalBenefitSource=(type,id)=>throw new InvalidOperationException("原生收益来源尚未就绪。");
        internal Func<BuffItemConfig,int,int>? OriginalStatusLimit;
        private sealed class GrantPrimary
        {
            internal StatusManager Body=null!;
            internal string Status="";
            internal int? Observed;
            internal object? Parent,Frame;
            internal bool OwnerStack;
            internal CareerStackGain? CompletedStack;
        }
        private GrantPrimary? trackingGrant;
        internal void BindGrantFrame(StatusManager body,string id,object? parent,object frame)
        {
            var grant=trackingGrant;
            if(grant!=null&&grant.Frame==null&&grant.Status==id&&ReferenceEquals(grant.Body,body)&&ReferenceEquals(grant.Parent,parent))grant.Frame=frame;
        }
        internal void SeeGrantPrimary(StatusManager body,BuffItemConfig config)
        {
            var grant=trackingGrant;
            if(grant!=null&&grant.Frame!=null&&ReferenceEquals(grant.Frame,Effects.NativeCombatEffects.CurrentBuffFrame)&&
                !grant.Observed.HasValue&&ReferenceEquals(grant.Body,body)&&ReferenceEquals(config.status,body)&&config.BuffId==grant.Status)
                grant.Observed=config.level;
        }
        internal void SeeGrantSignal(string signal)
        {
            var grant=trackingGrant;
            if(grant!=null&&!grant.Observed.HasValue&&signal==grant.Status+"OnLevelChange"+grant.Body.InstanceId&&
                grant.Body.GetBuff(grant.Status)?.buffConfig is BuffItemConfig config)SeeGrantPrimary(grant.Body,config);
        }
        internal bool DeliverOpening(OriginalBody who,RankBenefit kind,string status,int amount,string original,string source)
        {
            if(kind!=RankBenefit.Buff&&kind!=RankBenefit.Healing&&kind!=RankBenefit.Shield||!SameBenefitBody(who)||amount<=0)return false;
            if(kind==RankBenefit.Buff&&(source.Length==0||OpeningBuffVersion(status)!=source||
                who.Player==scopes.LocalPlayer.Id&&!OpeningBuffMatches(who.Body,status,source)))return false;
            var target=CaptureBenefitBody(who.Scope,who.Player,who.Track)!;
            var effect=new CareerRankEffect(1,RankMoment.Named,RankRecipient.Holder,kind,amount,buff:status,signal:"FamiliarOpening");
            string id=RankHash("original-owner-opening",target.Seat,target.Player,target.Track,original,kind.ToString());
            OrderRankBenefit(target,effect,amount,id,source,true);return rankOrders.ContainsKey((target.Scope,id));
        }
    }
}
