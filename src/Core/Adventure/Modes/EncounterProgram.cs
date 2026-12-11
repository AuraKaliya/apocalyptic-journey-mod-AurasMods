using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Registration;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        internal RegistrationFrame CaptureEncounter(ModePlan plan)=>registry.Capture(EncounterBattle??ActiveScope,
            new OperationId(Guid.NewGuid().ToString("N")),plan.Revision,"ModeEncounter."+plan.Provider+"."+plan.Spec.LocalId);
        internal IReadOnlyList<EncounterInstruction> EncounterProgram(ModePlan plan,RegistrationFrame frame,EncounterObservation state)
        {
            var list=new List<EncounterChanges>();
            var invoked=frame.Transform(ModeEncounterPoints.Act,()=>state,(p,e)=>Diag.For(Log, "mode.encounter-rejected")?.Write(("provider", p), ("reason", e.Message)),
                (p,c)=>{if(p.Value==plan.Provider&&c!=null)list.Add(c);});
            if(!invoked.IsSuccess||list.Count>1)throw new InvalidOperationException("The active mode needs one unambiguous encounter program.");
            return list.SingleOrDefault()?.Steps??Array.Empty<EncounterInstruction>();
        }
    }
    internal sealed partial class NativeModes
    {
        private static EncounterUnit SnapshotUnit(IStatusManager unit)
        {
            var rows=unit.GetBuffs().Where(b=>b?.buffConfig!=null).Select(b=>b.buffConfig).ToArray();
            var values=rows.GroupBy(b=>b.BuffId,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Last().Level,StringComparer.Ordinal);
            return new EncounterUnit(unit.InstanceId,unit.MaxHp,values,
                rows.Where(b=>b.Type=="正面"||string.Equals(b.Type,"positive",StringComparison.OrdinalIgnoreCase)).Select(b=>b.BuffId),
                rows.Where(b=>b.Type=="负面"||string.Equals(b.Type,"negative",StringComparison.OrdinalIgnoreCase)).Select(b=>b.BuffId));
        }
        private static Dictionary<string,int> Counters(SaveInfo save,ModePlan plan,ModeFinale finale)
        {
            var found=new Dictionary<string,int>(StringComparer.Ordinal);
            string container=CounterContainer(plan);
            Dictionary<string,int>? original=null;
            if(save.GameVars.TryGetValue(container,out var json))
                original=JsonConvert.DeserializeObject<Dictionary<string,int>>(json)??throw new InvalidOperationException("Invalid saved mode counters.");
            foreach(var initial in finale.Counters)
            {
                if(original!=null)
                {
                    int saved=original.TryGetValue(initial.Key,out var supplied)?supplied:initial.Value;
                    if(saved<0)throw new InvalidOperationException("Invalid saved encounter counter "+initial.Key);
                    found.Add(initial.Key,saved);continue;
                }
                if(!finale.LegacyCounters.TryGetValue(initial.Key,out string old)||!old.StartsWith(plan.Provider+"_",StringComparison.Ordinal)||
                    !save.GameVars.TryGetValue(old,out string value)){found.Add(initial.Key,initial.Value);continue;}
                if(!int.TryParse(value,out int count)||count<0)throw new InvalidOperationException("Invalid saved encounter counter "+initial.Key);
                found.Add(initial.Key,count);
            }
            return found;
        }
        private static string CounterContainer(ModePlan plan)=>"Aura.Core.ModeCounters."+Aura.Foundation.Storage.AtomicFileStore.Key(plan.Provider+"\n"+plan.Spec.LocalId);
        private static void WriteModeColumn(SaveInfo save,string key,string value)
        {
            bool had=save.GameVars.TryGetValue(key,out string original);
            try{save.GameVars[key]=value;NativeAdventureSave.Write(save);}
            catch{if(had)save.GameVars[key]=original;else save.GameVars.Remove(key);throw;}
        }
        private void ApplyEncounterRules(ScriptExecutor e,ModeEncounter enemy,EncounterMoment moment,RegistrationFrame? frame=null)
        {
            var plan=installedPlan;var finale=plan?.Spec.Route?.Finale;var save=GameSaveManager.GetNowSave();
            if(plan==null||finale==null||save==null||!CanAct(e))return;
            var prior=e.Object.ToArray();var status=e.status;
            try
            {
                var opponents=e.SetStatus("AllTarget").Where(u=>u!=null).Distinct().ToArray();
                var selected=e.Target??(prior.Length==1?prior[0]:null);
                var visible=opponents.Concat(new[]{e.Self}).Concat(selected==null?Array.Empty<IStatusManager>():new[]{selected})
                    .GroupBy(u=>u.InstanceId,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.Ordinal);
                var counters=Counters(save,plan,finale);
                var snapshot=new EncounterObservation(plan.ModeId,enemy.Enemy,e.Id,moment,SnapshotUnit(e.Self),selected==null?null:SnapshotUnit(selected),opponents.Select(SnapshotUnit),counters);
                var steps=World.EncounterProgram(plan,frame??World.CaptureEncounter(plan),snapshot);
                if(steps.Count>256)throw new InvalidOperationException("Too many instructions in one native action.");
                var next=new Dictionary<string,int>(counters,StringComparer.Ordinal);
                foreach(var step in steps)
                {
                    if(step==null||!Enum.IsDefined(typeof(EncounterWrite),step.Kind)||step.Amount<0)throw new InvalidOperationException("Invalid encounter instruction.");
                    if(step.Kind==EncounterWrite.MoveCounter)
                    {
                        if(step.Target==step.Key||!next.TryGetValue(step.Target,out int from)||!next.TryGetValue(step.Key,out int to)||
                            from<step.Amount||to>int.MaxValue-step.Amount)throw new InvalidOperationException("The declared encounter counter cannot move.");
                        next[step.Target]=from-step.Amount;next[step.Key]=to+step.Amount;continue;
                    }
                    if(step.Kind==EncounterWrite.BurnOwnerCards){if(step.Amount>64)throw new InvalidOperationException("Too many private cards in one draw.");continue;}
                    if(!visible.ContainsKey(step.Target))throw new InvalidOperationException("Encounter target is no longer part of the original action.");
                    var type=step.Kind==EncounterWrite.QueueAction?DataType.EnemyCard:DataType.Buff;
                    if((step.Kind==EncounterWrite.QueueAction||step.Kind==EncounterWrite.AddBuff||step.Kind==EncounterWrite.RemoveBuff||step.Kind==EncounterWrite.TriggerBuff)&&
                        Singleton<GameConfigManager>.Instance.GetTable(type)?.GetOneById(step.Key)==null)throw new InvalidOperationException("Missing encounter definition "+step.Key);
                }
                if(next.Any(row=>counters[row.Key]!=row.Value))
                {
                    WriteModeColumn(save,CounterContainer(plan),JsonConvert.SerializeObject(next,Formatting.None));
                }
                foreach(var step in steps)
                {
                    if(step.Kind==EncounterWrite.MoveCounter)continue;
                    if(step.Kind==EncounterWrite.BurnOwnerCards){SchedulePrivateRemoval(e,step.Amount);continue;}
                    var subject=visible[step.Target];e.SetStatus(new[]{subject});
                    switch(step.Kind)
                    {
                        case EncounterWrite.AddBuff:e.AddBuff(step.Key,Number(step.Amount));break;
                        case EncounterWrite.RemoveBuff:e.RemoveBuff(step.Key);break;
                        case EncounterWrite.Damage:e.Damage(Number(step.Amount));break;
                        case EncounterWrite.TrueDamage:e.Damage(Number(step.Amount),"True");break;
                        case EncounterWrite.Shield:e.ChangeDefence(Number(step.Amount));break;
                        case EncounterWrite.TriggerBuff:e.RunImmediately(step.Key,"StartRound");break;
                        case EncounterWrite.QueueAction:e.AddEnemyAction(new DataConfig(step.Key,DataType.EnemyCard));break;
                    }
                }
            }
            catch(Exception ex){Diag.For(World.Log, "mode.encounter-program-failed")?.Write(("mode", plan.ModeId), ("actor", e.Self.InstanceId), ("reason", ex.GetBaseException()));}
            finally{e.Object.Clear();e.Object.AddRange(prior);e.status=status;}
        }
    }
}
