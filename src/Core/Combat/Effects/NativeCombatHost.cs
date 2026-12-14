using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Combat.Effects
{
    internal sealed class NativeCombatHost : ICombatEffectHost
    {
        private static readonly FieldInfo Bar=typeof(StatusManager).GetField("buffBarUI",BindingFlags.NonPublic|BindingFlags.Instance)!;
        internal static CombatHostUnit Read(StatusManager status)
        {
            var id=status.InstanceId;
            var maps=TempDataManager.Instance?.RoleStatusMap;
            var owners=maps?.Where(p=>p.Value!=null&&p.Value.Contains(id)).Select(p=>p.Key).Distinct(StringComparer.Ordinal).ToArray();
            OwnerRef? owner=owners?.Length==1?new OwnerRef(OwnerKind.Player,owners[0]):(OwnerRef?)null;
            var team=status.fatherObject is Enemy?CombatTeam.Enemies:status.fatherObject is FightPlayer or OtherPlayer or Partner||owner.HasValue?CombatTeam.Players:CombatTeam.Unknown;
            var buffs=new Dictionary<string,int>(StringComparer.Ordinal);
            if(Bar.GetValue(status) is BuffBarUI bar&&bar.BuffDic!=null)
                foreach(var pair in bar.BuffDic)
                    if(pair.Value!=null&&pair.Value.buffConfig!=null)buffs[pair.Key]=pair.Value.buffConfig.Level;
            return new CombatHostUnit(status,id,status.Name,owner,team,status.CurHp,status.MaxHp,status.Defend,status.state==IStatusManager.State.Dead,buffs);
        }
        public IReadOnlyList<CombatHostUnit> Units()
        {
            var fight=FightManager.Instance;if(fight?.statuses==null)return Array.Empty<CombatHostUnit>();
            return fight.statuses.Values.Where(u=>u!=null&&!string.IsNullOrEmpty(u.InstanceId)).Distinct().Select(Read).ToArray();
        }
        public CombatDamageType? DamageType(string id)=>ReadDamageType(id);
        internal static CombatDamageType? ReadDamageType(string id)
        {
            if(string.IsNullOrWhiteSpace(id)||id.IndexOfAny(new[]{'/','\\',':'})>=0||id=="."||id=="..")return null;
            string path="Configs/DamageType/"+id;var type=ResourceLoader.Load<CustomDamageType>(path);
            return type==null?null:new CombatDamageType(id,type.ignoreDefend,type.CanUseTough,path);
        }
        public bool HasBuff(string id)=>GameConfigManager.Instance!=null&&GameConfigManager.Instance.DataConfigCache.ContainsKey(id)&&
            GameConfigManager.Instance.GetTypeById(id)==DataType.Buff;
        public void Execute(CombatEffectRequest request,CombatCapture capture)
        {
            if(!NativeCombatEffects.Available)throw new InvalidOperationException("The native combat interception boundary is unavailable.");
            var status=(StatusManager)capture.Before.Identity;var actor=FightManager.Instance.statuses[request.Executor.InstanceId];
            if(request.Kind==CombatEffectKind.AddBuff&&Careers.CareerScriptBridge.Current is {} careers&&
                careers.RemoteStackTarget(status,request.Type,request.Amount,null))
            {
                int amount=careers.AdjustBuff(actor,request.Type,request.Amount);
                capture.OwnerStack=careers.OrderRemoteStack(status,request.Type,amount,capture.Result);
                return;
            }
            NativeCombatEffects.Issue(capture,()=>{
                switch(request.Kind)
                {
                    case CombatEffectKind.Damage:
                        string type=request.Type!="Dot"&&actor.GetBuff("buff_newmoon")!=null?"True":request.Type;
                        capture.Result.ActualType=type;
                        EventCenter.Instance.EventTrigger("Attack"+actor.InstanceId);
                        int hit=type=="Dot"?request.Amount:actor.DamageCalculate(request.Amount,type=="True");
                        status.Hit(hit,type,request.Source,actor.InstanceId);
                        if(type=="True")EventCenter.Instance.EventTrigger("TrueDamage"+actor.InstanceId,new TrueData(status.InstanceId,hit.ToString(),actor.InstanceId,request.Source));
                        if(type!="True"&&type!="Dot")EventCenter.Instance.EventTrigger("AttackDone"+actor.InstanceId);
                        break;
                    case CombatEffectKind.Heal:status.Heal(request.Amount,request.Type);break;
                    case CombatEffectKind.AddBuff:status.AddBuff(request.Type,request.Amount);break;
                    case CombatEffectKind.RemoveBuff:
                        if(request.All)status.RemoveBuff(request.Type);
                        else if(status.GetBuff(request.Type)!=null)status.AddBuff(request.Type,-request.Amount);
                        break;
                }
            });
        }
    }
}
