using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Data.Save;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class GearRule
    {
        internal string Career="",Version="",Provider="";
        internal long Revision;
        internal HashSet<string> Items=new(StringComparer.Ordinal);
        internal HashSet<string> Statuses=new(StringComparer.Ordinal);
        internal readonly Dictionary<SessionAccess,Action<ICareerEquipmentTurn>> Holders=new();
    }
    private readonly Dictionary<string,GearRule> equipmentRules=new(StringComparer.Ordinal);
    private readonly HashSet<(ScopeRef Scope,string Id)> originalEquipment=new();
    private readonly Dictionary<(ScopeRef Scope,string Career,string Player,string Name),int> equipmentCounts=new();
    private readonly Dictionary<(ScopeRef Scope,string Player,string Instance),string> knownGear=new();
    private readonly Dictionary<(ScopeRef Scope,string Career,string Version),GearRule> priorGearRules=new();
    private string GearSourceTicket(string play,string room,long epoch,string seat,string owner,string instance,string id,GearRule rule)=>
        RankHash("paid-equipment",play,room,epoch,seat,owner,instance,id,rule.Provider,rule.Career,rule.Version,rule.Items.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),rule.Statuses.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    private IEnumerable<(string Instance,string Id)> GearInventory(RoleTable role)=>role.relicList.Concat(role.blessingConfigs)
        .Where(x=>x!=null&&!string.IsNullOrEmpty(x.InstanceID)&&x.data.ContainsKey("Id")).Select(x=>(x.InstanceID,x.data["Id"]));
    private string[] FreezePaidGear(ScopeRef scope,OwnerRef player,string play,string card)
    {
        if(!player.Equals(scopes.LocalPlayer)||RoleTable.Instance?.Id!=player.Id||!fieldSlots.TryGetValue(scope,out var slot))return Array.Empty<string>();
        var room=network.CurrentMembership;if(!RankSeat(scope,slot.Nonce,room.RoomId,room.Generation))return Array.Empty<string>();
        return (from r in equipmentRules.Values where r.Holders.Keys.Any(o=>o.IsActive) from item in GearInventory(RoleTable.Instance)
            where r.Items.Contains(item.Id) select GearSourceTicket(play,room.RoomId,room.Generation,slot.Nonce,player.Id,item.Instance,item.Id,r))
            .Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
    private void ObserveGearInventory(ScopeRef scope)
    {
        if(!IsFieldAuthority||equipmentRules.Count==0)return;
        var relevant=equipmentRules.Values.SelectMany(r=>r.Items).ToHashSet(StringComparer.Ordinal);
        foreach(string player in RankParty())
            if(Adventure.Wallets.WalletNative.HostRole(player) is RoleTable role)
                foreach(var item in GearInventory(role))if(relevant.Contains(item.Id))knownGear.TryAdd((scope,player,item.Instance),item.Id);
    }
    private void RetainGear(GearRule rule)
    {
        foreach(var scope in scopes.OfKind(ScopeKind.Battle))priorGearRules[(scope,rule.Career,rule.Version)]=rule;
    }
    private sealed partial class WorldReader
    {
        public Result<Revision> RegisterEquipmentEffects(string career,string version,IReadOnlyList<string> items,Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs)
            =>world.StoreGear(owner,career,version,items,null,handler,observedOwnerBuffs);
        public Result<Revision> UpdateEquipmentEffects(string career,string version,IReadOnlyList<string> items,Revision expected,Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs)
            =>world.StoreGear(owner,career,version,items,expected,handler,observedOwnerBuffs);
        public Result<Unit> WithdrawEquipmentEffects(string career,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(!world.equipmentRules.TryGetValue(career,out var current)||current.Provider!=owner.Provider.Value)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Missing provider equipment effects.");
            if(current.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Equipment effects changed.");
            world.RetainGear(current);world.equipmentRules.Remove(career);return Result<Unit>.Success(Unit.Value);
        }
    }
    private Result<Revision> StoreGear(SessionAccess owner,string career,string version,IReadOnlyList<string> items,Revision? expected,Action<ICareerEquipmentTurn> handler,string[] statuses)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(!declarations.TryGetValue(career,out var own)||!own.Handlers.ContainsKey(owner)||!ValidId(version)||handler==null||
            items==null||items.Count==0||items.Count>256||items.Distinct().Count()!=items.Count||items.Any(i=>!own.Spec.Equipment.Contains(i))||
            statuses==null||statuses.Length>128||statuses.Any(i=>!ValidId(i))||statuses.Distinct().Count()!=statuses.Length)
            return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Effects need registered equipment belonging to this provider.");
        equipmentRules.TryGetValue(career,out var rule);
        if(expected.HasValue&&(rule==null||rule.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"Equipment effects changed.");
        if(rule!=null&&(rule.Version!=version||!rule.Items.SetEquals(items)||!rule.Statuses.SetEquals(statuses)))
        {
            if(!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"Explicit update required for different equipment.");
            RetainGear(rule);rule=null;
        }
        if(rule==null)equipmentRules[career]=rule=new GearRule{Provider=owner.Provider.Value,Career=career,Version=version,Items=new HashSet<string>(items,StringComparer.Ordinal),Statuses=new HashSet<string>(statuses,StringComparer.Ordinal),Revision=++fieldRegistration};
        var r=rule;
        if(!r.Holders.ContainsKey(owner)){r.Holders.Add(owner,handler);owner.OnClose(()=>{r.Holders.Remove(owner);
            if(r.Holders.Count==0&&equipmentRules.TryGetValue(career,out var current)&&ReferenceEquals(r,current))equipmentRules.Remove(career);});}
        return Result<Revision>.Success(new Revision(r.Revision));
    }
    private Action? FreezeGear(ScopeRef scope,string player,string original,EquipmentMoment moment,PublicCardPlay? payment=null,Dictionary<string,int>? frozen=null)
    {
        if(!IsFieldAuthority||!scopes.IsLive(scope)||!cards.Current.Equals(scope)||FightManager.Instance is not FightManager fight||fight.IsFake||
            !fight.statuses.TryGetValue(player,out var body)||!Living(fight,body)||FieldOwner(body)!=player)return null;
        var actor=PlayerBody(scope,player);
        var role=Adventure.Wallets.WalletNative.HostRole(player);
        var save=GameSaveManager.GetNowSave();
        if(actor==null||role?.relicList==null||save?.roleTable==null||!save.roleTable.TryGetValue(player,out var persistent)||persistent.Id!=player)return null;
        var items=GearInventory(role).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        var room=network.CurrentMembership;var slot=FieldSlot(scope);
        ObserveFieldBody(body);if(!fieldBodies.TryGetValue((scope,player),out var born)||!ReferenceEquals(body,born.Status))return null;
        var pending=new List<(EquipmentTurn t,Action<ICareerEquipmentTurn> action,SessionAccess access)>();
        var rules=equipmentRules.Values.AsEnumerable();
        if(payment!=null)
        {
            ObserveGearInventory(scope);
            rules=rules.Concat(priorGearRules.Where(p=>p.Key.Scope.Equals(scope)).Select(p=>p.Value)).Distinct();
        }
        foreach(var r in rules.OrderBy(r=>r.Career,StringComparer.Ordinal))
        {
            var held=new HashSet<string>(r.Items.Where(items.Contains),StringComparer.Ordinal);
            if(payment!=null)held=knownGear.Where(p=>p.Key.Scope.Equals(scope)&&p.Key.Player==player&&r.Items.Contains(p.Value)&&
                payment.ProgressionSources.Contains(GearSourceTicket(original,room.RoomId,room.Generation,slot.Nonce,player,p.Key.Instance,p.Value,r)))
                .Select(p=>p.Value).ToHashSet(StringComparer.Ordinal);
            if(held.Count==0)continue;
            string key=RankHash("equipment",slot.Nonce,player,original,r.Career,moment);
            var holder=r.Holders.FirstOrDefault(h=>h.Key.IsActive);
            if(holder.Value==null||!originalEquipment.Add((scope,key)))continue;
            var source=new AuthorityRule{Provider=r.Provider,Career=r.Career,Version=r.Version};
            var work=new WorldEffect{Scope=scope,Rule=source,Member=player,Action=original,Key=key,Definition=r.Career,Room=room.RoomId,Membership=room.Generation,
                Unit=actor.Unit,Field=slot.State,Owner=holder.Key};
            var member=new RankMember{Scope=scope,Track="equipment/"+r.Career,Player=player,Room=room.RoomId,Members=room.Generation,Seat=slot.Nonce,Birth=born.Birth,
                Save=save,Role=persistent,Body=body};
            pending.Add((new EquipmentTurn(this,work,member,held,moment,frozen??new Dictionary<string,int>()),holder.Value,holder.Key));
        }
        return ()=>{
            foreach(var p in pending)
                try{if(p.access.IsActive&&RankSeat(scope,slot.Nonce,room.RoomId,room.Generation)&&ReferenceEquals(fight,FightManager.Instance)&&Living(fight,body)&&
                    fight.statuses.TryGetValue(player,out var current)&&ReferenceEquals(current,body))p.action(p.t);}
                catch(Exception e){RankWarn(scope,"equipment "+original+" "+e.GetBaseException().Message);}
                finally{p.t.Native.Closed=true;}
        };
    }
    private void GearPayment(ScopeRef scope,PublicCardPlay play)
    {
        if(play.NativeAdventure&&play.ExecutedEffects>0)FreezeGear(scope,play.Player.Id,play.PlayId,EquipmentMoment.PaidAction,play)?.Invoke();
    }
    private sealed class EquipmentTurn:ICareerEquipmentTurn
    {
        private readonly CareerRuleService world;private readonly RankMember member;private readonly HashSet<string> held;
        internal readonly AuthorityTurn Native;private readonly Dictionary<string,int> observed;
        public EquipmentMoment Moment{get;}
        internal EquipmentTurn(CareerRuleService world,WorldEffect work,RankMember member,HashSet<string> held,EquipmentMoment moment,Dictionary<string,int> frozen)
        {this.world=world;this.member=member;this.held=held;Moment=moment;Native=new AuthorityTurn(world,work);observed=frozen;}
        private void Check(){if(Native.Closed||!world.RankSeat(member.Scope,member.Seat,member.Room,member.Members)||!Native.Work.Owner.CheckWrite(member.Scope).IsSuccess)
            throw new InvalidOperationException("Original equipment window closed.");}
        public bool Holds(string id){Check();return held.Contains(id);}
        public int ActorStacks(string buff){Check();return observed.TryGetValue(buff,out int level)?level:throw new InvalidOperationException("The real holder did not report this declared original status.");}
        public IReadOnlyList<CombatUnitSnapshot> Enemies()=>Native.Enemies();
        public IReadOnlyList<CombatUnitSnapshot> LivingUnits(){Check();return world.boardEffects!.Bind(Native.Work.Owner).GetCombatSnapshot(member.Scope).Value.Units.Where(u=>!u.Dead&&u.CurHp>0).ToArray();}
        private CombatUnitSnapshot Enemy(CombatUnitRef enemy)=>Native.Read(enemy) is CombatUnitSnapshot unit&&unit.Team==CombatTeam.Enemies&&!unit.Dead&&unit.CurHp>0?unit:
            throw new InvalidOperationException("The original living enemy generation is no longer available.");
        public IReadOnlyList<string> PositiveBuffs(CombatUnitRef enemy)=>Enemy(enemy).Buffs.Where(b=>b.Level>0&&Polarity(b.Id)==CareerBuffPolarity.Positive)
            .Where(b=>!world.fieldRules.ContainsKey(b.Id)).Select(b=>b.Id).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        public string Pick(string key,IReadOnlyList<string> choices)=>Native.Pick(key,choices);
        public void Add(CombatUnitRef enemy,string buff,int count){Enemy(enemy);Native.AddBuff(enemy,buff,count);}
        public int Remove(CombatUnitRef enemy,string buff)
        {
            int before=Enemy(enemy).Buffs.FirstOrDefault(b=>b.Id==buff)?.Level??0;if(before==0)return 0;
            var receipt=Native.Issue(enemy,CombatEffectKind.RemoveBuff,0,buff,true);
            var after=Native.Read(enemy);if(after==null)throw new InvalidOperationException("The original enemy retired during removal.");
            int observed=after.Buffs.FirstOrDefault(b=>b.Id==buff)?.Level??0;
            return Math.Min(Math.Max(0,-receipt.BuffDelta),Math.Max(0,before-observed));
        }
        public void Trigger(CombatUnitRef target,string buff,string nativeEvent,string? consumeAgainst=null)
        {
            Check();if(!ValidId(nativeEvent)||!ValidId(buff)||(consumeAgainst!=null&&!ValidId(consumeAgainst))||Native.Read(target)==null||!FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var body))return;
            world.SendGearTrigger(member,Native.Work.Key,target,body,buff,nativeEvent,consumeAgainst??"");
        }
        public int Increment(string name,int period)
        {
            Check();if(!ValidId(name)||period<1)throw new ArgumentException("Invalid equipment counter.");
            var key=(member.Scope,Native.Work.Rule.Career,member.Player,name);world.equipmentCounts.TryGetValue(key,out int value);
            return world.equipmentCounts[key]=(int)(((long)value+1)%period);
        }
        public void GiveHolder(string buff,int amount,string step)
        {
            Check();if(amount<=0||!ValidId(buff)||!ValidId(step))throw new ArgumentException("Invalid holder benefit.");
            world.OrderRankBenefit(member,new CareerRankEffect(1,RankMoment.HolderTurn,RankRecipient.Holder,RankBenefit.Buff,amount,buff:buff),amount,RankHash(Native.Work.Key,step));
        }
        public void IncreaseHolderMaximum(int amount,string step)
        {
            Check();if(amount<=0||!ValidId(step))throw new ArgumentException("Invalid holder increase.");
            world.OrderRankBenefit(member,new CareerRankEffect(1,RankMoment.HolderTurn,RankRecipient.Holder,RankBenefit.MaxHealth,amount),amount,RankHash(Native.Work.Key,step));
        }
        public void GiveHolder(CareerOwnerBenefit benefit,int amount,string step)
        {
            Check();if(amount<=0||!ValidId(step))throw new ArgumentException("Invalid original holder benefit.");
            if(benefit==CareerOwnerBenefit.AdventureHealth){IncreaseHolderMaximum(amount,step);return;}
            var id=RankHash(Native.Work.Key,step);
            if(benefit==CareerOwnerBenefit.Draw){world.PlaceRank(member,new RankOrder{Id=id,Action=Native.Work.Key,Amount=amount,DrawCards=true});return;}
            RankBenefit kind=benefit==CareerOwnerBenefit.Power?RankBenefit.Power:benefit==CareerOwnerBenefit.Shield?RankBenefit.Shield:throw new ArgumentException("Unsupported holder benefit.");
            world.OrderRankBenefit(member,new CareerRankEffect(1,RankMoment.HolderTurn,RankRecipient.Holder,kind,amount),amount,id);
        }
    }
}
