using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private readonly HashSet<ScopeRef> equipmentOpenings=new HashSet<ScopeRef>();
        private static bool ValidOrigins(CareerRule rule)=>rule.AcquisitionGrants.All(g=>g!=null&&rule.Equipment.Contains(g.Definition)&&
            g.Primary>=0&&g.Secondary>=0&&g.Other>=0&&(g.Primary>0||g.Secondary>0||g.Other>0))&&
            rule.AcquisitionGrants.Select(g=>g.Definition).Distinct(StringComparer.Ordinal).Count()==rule.AcquisitionGrants.Count;
        private static bool SameOriginGrants(CareerRule a,CareerRule b)=>a.AcquisitionGrants.Count==b.AcquisitionGrants.Count&&
            a.AcquisitionGrants.All(x=>b.AcquisitionGrants.Any(y=>x.Definition==y.Definition&&x.Primary==y.Primary&&x.Secondary==y.Secondary&&x.Other==y.Other));

        private void OpenEquipmentFields(ScopeRef scope)
        {
            var fight=FightManager.Instance;
            if(!IsFieldAuthority||!scopes.IsLive(scope)||fight==null||fight.IsFake||!equipmentOpenings.Add(scope))return;
            var room=network.CurrentMembership;
            var members=room.Connected?room.Members.OrderBy(id=>id,StringComparer.Ordinal).ToArray():new[]{scopes.LocalPlayer.Id};
            var slot=FieldSlot(scope);
            foreach(var entry in fieldRules.Values.OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Spec.Field,StringComparer.Ordinal))
            foreach(var trigger in entry.Spec.OpeningRelics.OrderBy(r=>r.Definition,StringComparer.Ordinal))
            foreach(string member in members)
            {
                var role=Adventure.Wallets.WalletNative.HostRole(member);
                if(role?.relicList==null||!role.relicList.Any(r=>r!=null&&r.data.TryGetValue("Id",out var id)&&id==trigger.Definition))continue;
                FieldChange(slot.State,entry,trigger,out var next);slot.Change(next);
                fieldDirty.Add(scope);
                Diag.For(log, "career.equipment-opening-field")?.Write(
                    ("member", member), ("relic", trigger.Definition), ("field", next.Field),
                    ("stacks", next.Stacks));
            }
            if(fieldDirty.Contains(scope))network.ProjectionsChanged();
        }

        internal void EquipmentAcquired(ScriptExecutor? executor)
        {
            if(executor==null)return;
            try
            {
                var role=RoleTable.Instance;
                if(role!=null&&role.Id==scopes.LocalPlayer.Id&&FightManager.Instance?.IsFake!=true&&
                    executor.dataConfig is DataConfig data&&!string.IsNullOrEmpty(data.InstanceID)&&
                    role.blessingConfigs.Any(b=>ReferenceEquals(b,data)&&ReferenceEquals(b.scriptExecutor,executor)))
                {
                    var terms=declarations.Values.Where(d=>d.Handlers.Keys.Any(s=>s.IsActive))
                        .SelectMany(d=>d.Spec.AcquisitionGrants.Where(x=>x.Definition==executor.Id).Select(x=>(d.Provider,Rule:x))).SingleOrDefault();
                    if(terms.Rule!=null)ApplyOriginGrant(role,data,terms.Provider,terms.Rule);
                }
            }
            catch(Exception error){Diag.For(log, "career.equipment-acquisition-unresolved")?.Write(("id", executor.Id), ("reason", error.GetBaseException()));}
            Row(executor,CareerMoment.EquipmentAcquired);
        }

        private void ApplyOriginGrant(RoleTable role,DataConfig item,string provider,EquipmentOriginGrant grant)
        {
            string key="Aura.Career.OriginGrant/"+AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{provider,grant.Definition,role.Id,item.InstanceID}));
            if(role.SpecialVarMap.TryGetValue(key,out var prior))
            {
                if(!prior.StartsWith("done/",StringComparison.Ordinal))throw new InvalidOperationException("The original acquisition awaits reconciliation.");
                TrackOrigin(role,item,provider,grant.Definition);
                return;
            }
            int[] before={role.MainVarUpperBound,role.SecondaryVarUpperBound,role.OtherVarUpperBound};
            int[] increase={grant.Primary,grant.Secondary,grant.Other};
            var after=before.Select((amount,i)=>(int)Math.Min(int.MaxValue,(long)Math.Max(0,amount)+increase[i])).ToArray();
            string terms=JsonConvert.SerializeObject(new {player=role.Id,instance=item.InstanceID,before,after});
            role.SpecialVarMap[key]="pending/"+terms;
            role.MainVarUpperBound=after[0];role.SecondaryVarUpperBound=after[1];role.OtherVarUpperBound=after[2];
            var applied=RankCaps(role);
            if(!applied.SequenceEqual(after)||!role.blessingConfigs.Any(b=>ReferenceEquals(b,item)))
                throw new InvalidOperationException("The original native blessing did not receive its three approved cap values.");
            role.SpecialVarMap[key]="done/"+JsonConvert.SerializeObject(new {player=role.Id,instance=item.InstanceID,before,after,applied});
            GameSaveManager.UpdateRoles(role);
            TrackOrigin(role,item,provider,grant.Definition);
            Diag.For(log, "career.equipment-origin-applied")?.Write(
                ("player", role.Id), ("item", item.InstanceID), ("primary", after[0]),
                ("secondary", after[1]), ("other", after[2]));
        }
    }
}
