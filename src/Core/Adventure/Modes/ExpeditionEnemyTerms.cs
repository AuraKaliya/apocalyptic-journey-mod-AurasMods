using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionTableEntry
    {
        public string Id="",Source="";
        public int Amount=1,Weight=1;
        internal bool Valid()=>!string.IsNullOrWhiteSpace(Id)&&Source.Length==64&&Amount>0&&Weight>0&&Weight<=1024;
    }
    internal sealed class ExpeditionIntentSource
    {
        public ExpeditionTableEntry Intent=new(),Card=new();
        internal bool Valid()=>Intent.Valid()&&Card.Valid()&&Card.Amount<=16;
    }
    internal sealed class ExpeditionEnemyTerms
    {
        public ExpeditionTableEntry? Pressure;
        public ExpeditionTableEntry[] Turn=Array.Empty<ExpeditionTableEntry>(),Evolution=Array.Empty<ExpeditionTableEntry>(),Reinforcements=Array.Empty<ExpeditionTableEntry>();
        public ModeEncounter[] Programs=Array.Empty<ModeEncounter>();
        public ExpeditionTableEntry[] ProgramBuffs=Array.Empty<ExpeditionTableEntry>();
        public ExpeditionIntentSource[] DeckIntents=Array.Empty<ExpeditionIntentSource>();
        public bool ShouldSerializeDeckIntents()=>DeckIntents.Length!=0;
        public string Revision="";
        internal string Signature()
        {
            object?[] existing={Pressure,Turn,Evolution,Reinforcements,Programs,ProgramBuffs};
            return OpeningOrder.Hash(DeckIntents.Length==0?existing:existing.Concat(new object?[]{DeckIntents}).ToArray());
        }
        internal bool Valid()=>Revision==Signature()&&DeckIntents.Length<=32&&DeckIntents.All(i=>i!=null&&i.Valid())&&(Pressure==null||Pressure.Valid())&&Reinforcements.Length<=2&&
            Turn.Concat(Evolution).Concat(Reinforcements).Concat(ProgramBuffs).All(x=>x!=null&&x.Valid())&&Programs.All(p=>
                p!=null&&Dependencies(p).All(id=>ProgramBuffs.Count(b=>b.Id==id)==1));
        internal static IEnumerable<string> Dependencies(ModeEncounter program)=>program.StartRound
            .SelectMany(s=>new[]{s.Buff,s.RequiredStartingBuff}).Append(program.Trait).OfType<string>().Distinct(StringComparer.Ordinal);
        internal static ExpeditionTableEntry Pick(ExpeditionTableEntry[] pool,string seed)
        {
            int chosen=ExpeditionDecision.Draw(seed,pool.Sum(p=>p.Weight));
            foreach(var e in pool){if(chosen<e.Weight)return e;chosen-=e.Weight;}
            throw new InvalidOperationException("无可用的原生抽取条目。");
        }
    }
    internal sealed partial class AdventureModeService
    {
        private static Result<Unit> ValidateExpeditionEnemies(ModeExpedition expedition)
        {
            var rules=expedition.Enemies;if(rules==null)return Ok();
            bool TableId(string id)=>!string.IsNullOrWhiteSpace(id)&&id.Length<=220&&!id.Any(char.IsControl);
            bool Pool(IReadOnlyList<ExpeditionBuff> pool)=>pool.Count<=128&&pool.All(x=>x!=null&&TableId(x.Definition)&&x.Amount>=1&&x.Amount<=10000&&x.Weight>=1&&x.Weight<=1024)&&
                pool.Select(x=>x.Definition).Distinct(StringComparer.Ordinal).Count()==pool.Count;
            return expedition.Combat!=null&&TableId(rules.PressureBuff)&&Pool(rules.TurnPool)&&Pool(rules.EvolutionPool)&&rules.EncounterPrograms.Count<=32&&rules.DeckIntents.Count<=32&&
                rules.DeckIntents.All(i=>i!=null&&TableId(i.Intent)&&TableId(i.Card)&&i.Copies>=1&&i.Copies<=16&&
                    (i.CardHealth==null||new[]{i.CardHealth.DrawLossPercent,i.CardHealth.DiscardLossPercent,i.CardHealth.EnemyGrowthPercent}.All(v=>v>=0&&v<=100)))&&
                rules.DeckIntents.Select(i=>i.Intent).Distinct(StringComparer.Ordinal).Count()==rules.DeckIntents.Count&&
                rules.EncounterPrograms.All(p=>p!=null&&rules.EvolutionPool.Any(x=>x.Definition==p.Trait)&&p.Actions.Count==0&&p.StartRound.Count<=32&&
                    p.StartRound.All(s=>s!=null&&Enum.IsDefined(typeof(EncounterEffectKind),s.Kind)&&Enum.IsDefined(typeof(EncounterTarget),s.Target)&&s.Amount>=0&&s.Amount<=100000&&
                        (s.Kind==EncounterEffectKind.AddBuff||s.Kind==EncounterEffectKind.TriggerStartRound||s.Kind==EncounterEffectKind.ShieldFromBuffTotal?
                            s.Buff!=null&&TableId(s.Buff):s.Buff==null)&&(s.RequiredStartingBuff==null||TableId(s.RequiredStartingBuff))))&&
                rules.EncounterPrograms.Select(p=>p.Trait).Distinct(StringComparer.Ordinal).Count()==rules.EncounterPrograms.Count?Ok():
                No(CoreErrorCode.InvalidInput,"敌方原生词条、回合抽取数量、权重或声明程序无效。");
        }
    }
    internal sealed partial class NativeModes
    {
        private static string NativeRowDigest(IDataConfig original)=>OpeningOrder.Hash(original.data.OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(x=>new[]{x.Key,x.Value}).ToArray());
        private string ObservedEnemySource(DataType type,string id)
        {
            var manager=GameConfigManager.Instance;
            if(manager==null||!manager.DataConfigCache.TryGetValue(id,out var original)||original?.data==null||original.Type!=type||original.isCompiling||
                original.scriptExecutor?.ScriptDict==null||!original.data.TryGetValue("Id",out var definition)||definition!=id)
                throw new InvalidOperationException("敌方原生定义或可执行原型不可用　"+id);
            return OpeningOrder.Hash(new object[]{World.OpeningSource(type,id),NativeRowDigest(original)});
        }
        private ExpeditionEnemyTerms? FreezeEnemyTerms(ModeExpedition rules,ExpeditionEncounter node)
        {
            var enemy=rules.Enemies;if(enemy==null)return null;
            ExpeditionTableEntry? Entry(DataType type,string id,int amount=1,int weight=1)
            {
                try{return new ExpeditionTableEntry{Id=id,Amount=amount,Weight=weight,Source=ObservedEnemySource(type,id)};}
                catch(Exception){Diag.For(World.Log, "mode.expedition-source-missing")?.Write(("type", type), ("id", id));return null;}
            }
            ExpeditionTableEntry[] Buffs(IEnumerable<ExpeditionBuff> pool)=>pool.Select(p=>Entry(DataType.Buff,p.Definition,p.Amount,p.Weight)).OfType<ExpeditionTableEntry>().ToArray();
            var frozen=new ExpeditionEnemyTerms{Pressure=Entry(DataType.Buff,enemy.PressureBuff),Turn=Buffs(enemy.TurnPool),Evolution=Buffs(enemy.EvolutionPool)};
            var dependencies=enemy.EncounterPrograms.SelectMany(ExpeditionEnemyTerms.Dependencies).Distinct(StringComparer.Ordinal)
                .Select(id=>Entry(DataType.Buff,id)).OfType<ExpeditionTableEntry>().ToDictionary(x=>x.Id,StringComparer.Ordinal);
            frozen.Programs=enemy.EncounterPrograms.Where(p=>ExpeditionEnemyTerms.Dependencies(p).All(dependencies.ContainsKey)).ToArray();
            frozen.ProgramBuffs=frozen.Programs.SelectMany(ExpeditionEnemyTerms.Dependencies).Distinct(StringComparer.Ordinal)
                .OrderBy(id=>id,StringComparer.Ordinal).Select(id=>dependencies[id]).ToArray();
            foreach(var p in enemy.EncounterPrograms.Except(frozen.Programs))Diag.For(World.Log, "mode.expedition-program-unavailable")?.Write(("trait", p.Trait));
            var original=new List<ExpeditionTableEntry>();
            if(enemy.ReinforceEndless&&node.Floor>=rules.EndlessFloor)
            {
                void Roll(IReadOnlyList<string> ids,string salt)
                {
                    var pool=ids.Select(id=>Entry(DataType.Enemy,id)).OfType<ExpeditionTableEntry>().ToArray();
                    if(pool.Length!=0)original.Add(ExpeditionEnemyTerms.Pick(pool,node.Run+"/"+node.Floor+"/"+node.Position+"/"+node.Destination+"/"+salt));
                    else Diag.For(World.Log, "mode.expedition-reinforcement-unavailable")?.Write(("pool", salt));
                }
                if(node.Boss)Roll(rules.LateBossEnemies,"special");
                Roll(rules.EarlyBossEnemies,"normal");
            }
            if(node.Boss||node.Floor>=rules.EndlessFloor)
            {
                var intents=new List<ExpeditionIntentSource>();
                foreach(var declaration in enemy.DeckIntents)
                {
                    var action=Entry(DataType.EnemyCard,declaration.Intent);var card=Entry(DataType.Card,declaration.Card,declaration.Copies);
                    if(action!=null&&card!=null)intents.Add(new ExpeditionIntentSource{Intent=action,Card=card});
                }
                frozen.DeckIntents=intents.ToArray();
            }
            frozen.Reinforcements=original.ToArray();frozen.Revision=frozen.Signature();return frozen;
        }
    }
}
