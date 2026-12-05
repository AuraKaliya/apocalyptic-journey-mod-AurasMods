using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class GearRoll {public string Stat="";public int Amount;}
    private sealed class GearPiece
    {
        public string Rule="",Catalog="",Table="",Slot="",Item="";
        public int Grade,Level;
        public GearRoll[] Values=Array.Empty<GearRoll>();
        internal static GearPiece? From(CompanionEquipment item,string slot)=>item.DrawCatalog==null?null:new GearPiece{
            Rule=item.Rule,Catalog=item.DrawCatalog,Table=item.TableDigest??"",Grade=item.Grade,Level=item.Level,Item=item.Id,Slot=slot,
            Values=item.Stats.Select(v=>new GearRoll{Stat=v.Stat,Amount=v.Amount}).ToArray()};
    }
    private sealed class GearBuild
    {
        internal int Hp,Armor,Magic,Spirit,Luck,Perception,Initiative,Energy;
        internal readonly SortedDictionary<string,int> Buffs=new(StringComparer.Ordinal);
        internal readonly SortedDictionary<string,string> Sources=new(StringComparer.Ordinal);
        internal readonly List<string> Sets=new(),Evidence=new();
        internal CompanionOrigins Origins=>new(Magic,Spirit,Luck,Perception);
        internal string Fingerprint=>Hash(Evidence.ToArray());
        internal readonly List<SetIntentRule> Actions=new();
        internal EquippedBattleStats View()=>new(Origins,Hp,Armor,Initiative,Energy,new Dictionary<string,int>(Buffs,StringComparer.Ordinal),Sets);
        internal void Add(EquipmentAttribute stat,int amount,string? buff,Func<DataType,string,string>? resolve)
        {
            checked
            {
                switch(stat)
                {
                    case EquipmentAttribute.Health:Hp+=amount;break;
                    case EquipmentAttribute.Armor:Armor+=amount;break;
                    case EquipmentAttribute.OriginMagic:Magic+=amount;break;
                    case EquipmentAttribute.OriginSpirit:Spirit+=amount;break;
                    case EquipmentAttribute.OriginLuck:Luck+=amount;break;
                    case EquipmentAttribute.OriginPerception:Perception+=amount;break;
                    case EquipmentAttribute.AllOrigins:Magic+=amount;Spirit+=amount;Luck+=amount;Perception+=amount;break;
                    case EquipmentAttribute.Initiative:Initiative+=amount;break;
                    case EquipmentAttribute.IntentEnergy:Energy+=amount;break;
                    case EquipmentAttribute.OpeningStatus:
                        if(buff==null||resolve==null)throw new InvalidDataException("开场状态缺少原定义来源。");
                        string source=resolve(DataType.Buff,buff);
                        Sources[buff]=source;Buffs[buff]=Buffs.TryGetValue(buff,out var previous)?previous+amount:amount;
                        break;
                    default:throw new InvalidDataException("无法解析该装备属性。");
                }
            }
        }
    }
    private static string BattleTerms(EquipmentBattlePlan? plan)=>plan==null?"":Hash((plan.ReadIntentEffects?"intent-effects-v1/":"")+JsonConvert.SerializeObject(plan.Stats.OrderBy(a=>a.Stat,StringComparer.Ordinal)),
        JsonConvert.SerializeObject(plan.Sets.OrderBy(v=>v.Set,StringComparer.Ordinal).ThenBy(v=>v.Id,StringComparer.Ordinal)));
    private static void ValidateGearPlan(DrawCatalog catalog)
    {
        var plan=catalog.Registration.Definition.Battle;if(plan==null)return;
        static bool Effect(EquipmentAttribute kind,string? buff)=>Enum.IsDefined(typeof(EquipmentAttribute),kind)&&
            (kind==EquipmentAttribute.OpeningStatus?Named(buff):buff==null);
        var reg=catalog.Registration;
        if(plan.Stats.Count>128||plan.Sets.Count>512||plan.Stats.Any(a=>a==null||!Named(a.Stat)||!Effect(a.Attribute,a.NativeStatus))||
            plan.Stats.Select(a=>a.Stat).Distinct(StringComparer.Ordinal).Count()!=plan.Stats.Count||
            catalog.SubWeights.Keys.Concat(catalog.MainBySlot.Values.SelectMany(l=>l)).Any(stat=>!plan.Stats.Any(a=>a.Stat==stat))||
            plan.Sets.Any(s=>s==null||!Named(s.Id)||s.Pieces<1||s.Pieces>reg.Pieces.Count(p=>p.Set==s.Set)||s.Amount<0||s.Amount>100000||!Effect(s.Attribute,s.NativeStatus))||
            plan.Sets.Select(s=>(s.Set,s.Id)).Distinct().Count()!=plan.Sets.Count)
            throw new InvalidDataException("装备的战斗效果、可抽属性及套装件数不一致。");
    }
    private bool RequiresGearRoll(string collection,string rule)=>draws.Values.Any(c=>
        c.Registration.Definition.Collection==collection&&c.Registration.Definition.Battle!=null&&
        c.Registration.Pieces.Any(p=>c.Registration.Definition.Table.Id.Provider.Value+"/"+p.LocalId==rule));
    private string GearSource(DataType type,string id)=>CarrySource(type,id);
    private Result<GearBuild> BuildGear(IEnumerable<GearPiece> actual)
    {
        try
        {
            var result=new GearBuild();var counts=new Dictionary<(string Catalog,string Set),int>();var slots=new HashSet<string>();var originals=new HashSet<string>();
            foreach(var p in actual.OrderBy(v=>v.Slot,StringComparer.Ordinal))
            {
                if(p==null||!Digest(p.Item)||!originals.Add(p.Item)||!slots.Add(p.Slot)||!draws.TryGetValue(p.Catalog,out var c)||
                    c.Registration.Definition.Table.Sha256!=p.Table||!c.Grades.ContainsKey(p.Grade)||p.Level<1||p.Level>c.Registration.UpgradeCosts.Count+1||p.Values==null||p.Values.Length!=p.Level)
                    throw new InvalidDataException("穿戴的装备、等级或原发布版本无法验证。");
                var reg=c.Registration;var owner=reg.Definition.Table.Id.Provider.Value;
                var piece=reg.Pieces.SingleOrDefault(x=>owner+"/"+x.LocalId==p.Rule&&x.Slot==p.Slot)??throw new InvalidDataException("原装备部位与登记套装不同。");
                var plan=reg.Definition.Battle;
                string signature=BattleTerms(plan);
                for(int i=0;i<p.Values.Length;i++)
                {
                    var r=p.Values[i];bool main=i==0;
                    if(r==null||!Named(r.Stat)||!(main?c.MainBySlot[p.Slot].Contains(r.Stat,StringComparer.Ordinal):c.SubWeights.ContainsKey(r.Stat))||
                        !c.Ranges.TryGetValue((r.Stat,p.Grade,main),out var range)||r.Amount<range.Min||r.Amount>range.Max)
                        throw new InvalidDataException("实际词条不在原品级/部位的签发范围内。");
                    if(plan!=null){var attr=plan.Stats.Single(a=>a.Stat==r.Stat);result.Add(attr.Attribute,r.Amount,attr.NativeStatus,GearSource);}
                }
                result.Evidence.Add(Hash(p.Catalog,p.Table,signature,p.Item,p.Rule,p.Slot,Invariant(p.Level),Invariant(p.Grade),JsonConvert.SerializeObject(p.Values)));
                var set=(p.Catalog,piece.Set);counts[set]=counts.TryGetValue(set,out int count)?count+1:1;
            }
            foreach(var pair in counts.OrderBy(c=>c.Key.Catalog,StringComparer.Ordinal).ThenBy(c=>c.Key.Set,StringComparer.Ordinal))
            {
                var plan=draws[pair.Key.Catalog].Registration.Definition.Battle;
                if(plan==null)continue;
                foreach(var action in draws[pair.Key.Catalog].SetActions.Where(s=>s.Set==pair.Key.Set&&s.Pieces<=pair.Value).OrderBy(s=>s.Pieces).ThenBy(s=>s.SourceIndex))
                {
                    result.Actions.Add(action);result.Sets.Add(action.Key);result.Evidence.Add(action.Signature());
                }
                foreach(var set in plan.Sets.Where(s=>s.Set==pair.Key.Set&&s.Pieces<=pair.Value).OrderBy(s=>s.Pieces).ThenBy(s=>s.Id,StringComparer.Ordinal))
                {
                    result.Add(set.Attribute,set.Amount,set.NativeStatus,GearSource);
                    result.Sets.Add(pair.Key.Catalog+"/"+set.Id);result.Evidence.Add(set.Id);
                }
            }
            foreach(var status in result.Sources)result.Evidence.Add(Hash(status.Key,status.Value,Invariant(result.Buffs[status.Key])));
            return Result<GearBuild>.Success(result);
        }catch(Exception e){return Fail<GearBuild>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
}
