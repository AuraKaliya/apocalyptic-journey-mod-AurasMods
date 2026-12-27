using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private CompanionCollectionService? collections;
        private readonly Dictionary<string,RuleEntry> developmentRules=new Dictionary<string,RuleEntry>(StringComparer.Ordinal);
        private long ruleRevision;
        private sealed class RuleEntry
        {
            internal CompanionRuleRegistration Registration;
            internal string Signature;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
            internal RuleEntry(CompanionRuleRegistration r,string signature){Registration=r;Signature=signature;}
        }
        private static bool Named(string? name,int max=200)=>!string.IsNullOrWhiteSpace(name)&&name!.Length<=max&&!name.Any(char.IsControl);
        private static Result<T> Fail<T>(CoreErrorCode code,string reason)=>Result<T>.Failure(code,reason);
        private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        private static string Hash(params string[] parts)=>AtomicFileStore.Key(new JArray(parts).ToString(Formatting.None));
        private static string Invariant(long value)=>value.ToString(CultureInfo.InvariantCulture);
        private static string Signature(CompanionRule r)
        {
            string prior=Hash(r.LocalId,r.Collection,r.Name,r.Kind.ToString(),Invariant(r.Attributes.Health),Invariant(r.Attributes.Attack),
                Invariant(r.Attributes.Defense),Invariant(r.Attributes.Actions),Invariant(r.MaximumLevel),r.Slot??"",r.Set??"",Invariant(r.Pieces),r.Species??"",r.PartnerDefinition??"",r.UseCapturedForm.ToString());
            if(r.EquipmentMaterial!=null)prior=Hash(prior,r.EquipmentMaterial);
            if(r.AttachedToOwner)prior=Hash(prior,"OwnerAttachment");
            if(r.Growth==null)return prior;
            var growth=JObject.FromObject(r.Growth);if(r.Growth.Ascension==null)growth.Remove(nameof(CompanionGrowthPlan.Ascension));
            return Hash(prior,growth.ToString(Formatting.None));
        }
        private static bool ValidRule(CompanionRule r)
        {
            if(r==null||!Named(r.LocalId,100)||r.LocalId.IndexOfAny(new[]{'/','\\'})>=0||!Named(r.Collection)||!Named(r.Name)||r.Attributes==null||
                r.MaximumLevel<1||r.MaximumLevel>10000||r.Attributes.Health<0||r.Attributes.Health>100000||r.Attributes.Attack<0||r.Attributes.Attack>10000||
                r.Attributes.Defense<0||r.Attributes.Defense>10000||r.Attributes.Actions<0||r.Attributes.Actions>20)return false;
            if(r.EquipmentMaterial!=null&&(r.Kind!=CompanionRuleKind.Equipment||!Named(r.EquipmentMaterial)))return false;
            if(r.AttachedToOwner&&r.Kind!=CompanionRuleKind.Deployment)return false;
            if(r.Growth!=null&&(r.Kind!=CompanionRuleKind.Deployment||!ValidGrowth(r.Growth)))return false;
            if(r.ExistingOnly&&r.Kind is not (CompanionRuleKind.Training or CompanionRuleKind.Equipment))return false;
            return r.Kind switch
            {
                CompanionRuleKind.Training=>r.Slot==null&&r.Set==null&&r.Pieces==0&&r.PartnerDefinition==null,
                CompanionRuleKind.Equipment=>Named(r.Slot,100)&&(r.Set==null||Named(r.Set))&&r.Pieces==0&&r.PartnerDefinition==null,
                CompanionRuleKind.EquipmentSet=>r.Slot==null&&Named(r.Set)&&r.Pieces>0&&r.Pieces<=128&&r.PartnerDefinition==null,
                CompanionRuleKind.Deployment=>Named(r.Species)&&Named(r.PartnerDefinition)&&r.Slot==null&&r.Pieces==0,
                _=>false
            };
        }
        internal ICompanionDevelopmentApi BindDevelopment(SessionAccess access)=>new DevelopmentApi(this,access);
        private void ReleaseRule(string key,RuleEntry row,SessionAccess caller)
        {
            row.Holders.Remove(caller);
            if(row.Holders.Count==0&&developmentRules.TryGetValue(key,out var current)&&current==row)developmentRules.Remove(key);
        }
        private Result<CompanionRuleRegistration> SaveRule(SessionAccess actor,CompanionRule rule,CompanionRuleRegistration? previous)
        {
            var guard=actor.CheckContentControl();if(!guard.IsSuccess)return Result<CompanionRuleRegistration>.Failure(guard.Error);
            if(!ValidRule(rule))return Fail<CompanionRuleRegistration>(CoreErrorCode.InvalidInput,"Invalid companion progression rule.");
            string key=actor.Provider.Value+"/"+rule.LocalId,signature=Signature(rule);developmentRules.TryGetValue(key,out var row);
            // Issuance policy participates in registration equality, not in settled combat stats.
            bool changed=row!=null&&(row.Signature!=signature||row.Registration.Rule.ExistingOnly!=rule.ExistingOnly);
            if(previous!=null&&(row==null||previous.Id!=key||!row.Holders.Contains(actor)||!ReferenceEquals(previous,row.Registration)))
                return Fail<CompanionRuleRegistration>(CoreErrorCode.StaleRevision,"The caller no longer holds the current revision.");
            if(row?.Registration.Rule.EquipmentMaterial is string originalMaterial&&rule.EquipmentMaterial!=originalMaterial)
                return Fail<CompanionRuleRegistration>(CoreErrorCode.Conflict,"该装备身份已经指定原材料，更换材料需要新的装备身份。");
            if(changed&&previous==null)return Fail<CompanionRuleRegistration>(CoreErrorCode.Conflict,"This declaration has different content: "+key);
            if(row==null){row=new RuleEntry(new CompanionRuleRegistration(key,rule,++ruleRevision),signature);developmentRules.Add(key,row);}
            else if(changed){row.Registration=new CompanionRuleRegistration(key,rule,++ruleRevision);row.Signature=signature;}
            if(row.Holders.Add(actor))actor.OnClose(()=>ReleaseRule(key,row,actor));
            return Result<CompanionRuleRegistration>.Success(row.Registration);
        }
        private Result<CompanionRuleRegistration> Rule(string collection,string key,CompanionRuleKind kind)
            =>Named(key)&&developmentRules.TryGetValue(key,out var r)&&r.Registration.Rule.Collection==collection&&r.Registration.Rule.Kind==kind?
                Result<CompanionRuleRegistration>.Success(r.Registration):Fail<CompanionRuleRegistration>(CoreErrorCode.SourceUnavailable,"Missing companion "+kind+" rule: "+key);

        private sealed partial class DevelopmentApi:ICompanionDevelopmentApi
        {
            private readonly CompanionProjectionService world;private readonly SessionAccess actor;
            internal DevelopmentApi(CompanionProjectionService world,SessionAccess actor){this.world=world;this.actor=actor;}
            public Result<CompanionRuleRegistration> RegisterRule(CompanionRule r)=>world.SaveRule(actor,r,null);
            public Result<CompanionRuleRegistration> UpdateRule(CompanionRuleRegistration p,CompanionRule r)=>p==null?Fail<CompanionRuleRegistration>(CoreErrorCode.InvalidInput,"Missing original rule."):world.SaveRule(actor,r,p);
            public Result<Unit> WithdrawRule(CompanionRuleRegistration p)
            {
                var guard=actor.CheckControl();if(!guard.IsSuccess)return guard;
                if(p==null||!world.developmentRules.TryGetValue(p.Id,out var row)||!row.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"The caller does not hold this rule.");
                if(!ReferenceEquals(p,row.Registration))return Fail<Unit>(CoreErrorCode.StaleRevision,"Refresh the rule before withdrawing it.");
                world.ReleaseRule(p.Id,row,actor);return Ok();
            }
            public Result<IReadOnlyList<CompanionRuleRegistration>> GetRules(string? collection=null)
            {
                var ok=actor.CheckRead(actor.Runtime);return !ok.IsSuccess?Result<IReadOnlyList<CompanionRuleRegistration>>.Failure(ok.Error):
                    Result<IReadOnlyList<CompanionRuleRegistration>>.Success(world.developmentRules.Values.Select(r=>r.Registration).Where(r=>collection==null||r.Rule.Collection==collection).OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray());
            }
            private Result<CompanionCollectionFile> File(string collection,bool write)=>world.collections?.DevelopmentFile(actor,collection,write)??Fail<CompanionCollectionFile>(CoreErrorCode.CapabilityUnavailable,"Collection storage is not attached.");
            private Result<T> Read<T>(string collection,Func<CompanionCollectionFile.Development,Result<T>> read)
            {var file=File(collection,false);return file.IsSuccess?file.Value.ReadDevelopment(collection,read):Result<T>.Failure(file.Error);}
            private Result<CompanionDevelopmentReceipt> Edit(string collection,string intent,string action,JArray args,Func<CompanionCollectionFile.Development,Result<(string,long,long)>> apply)
            {
                var file=File(collection,true);
                var result=file.IsSuccess?file.Value.ChangeDevelopment(collection,actor.Provider.Value,actor.Module.Value,intent,action,args,apply):Result<CompanionDevelopmentReceipt>.Failure(file.Error);
                Diag.For(world.log,"companion.collection-edit")?.Write(("provider",actor.Provider.Value),("module",actor.Module.Value),
                    ("collection",collection),("operation",action),("intent",intent),("player",actor.LocalPlayer.Id),
                    ("result",result.IsSuccess?"Recorded":result.Error.Code.ToString()),("revision",result.IsSuccess?result.Value.FileRevision.Value:-1));
                return result;
            }
            private static Result<(string,long,long)> Change(string id,long before,long after)=>Result<(string,long,long)>.Success((id,before,after));
            public Result<CompanionDevelopmentReceipt> GetReceipt(string c,string intent)=>Read(c,d=>CompanionCollectionFile.Original(d,actor.Provider.Value,actor.Module.Value,intent));
            public Result<IReadOnlyList<CompanionEquipment>> GetEquipment(string c)=>Read(c,d=>Result<IReadOnlyList<CompanionEquipment>>.Success(d.Equipment()));
            public Result<CompanionDevelopmentReceipt> Train(string c,string id,Revision expected,string rule,string intent)=>Edit(c,intent,"train",new JArray(id,expected.Value,rule),d=>
            {
                var item=d.Settled(id,expected);if(!item.IsSuccess)return Result<(string,long,long)>.Failure(item.Error);
                var spec=world.Rule(c,rule,CompanionRuleKind.Training);if(!spec.IsSuccess)return Result<(string,long,long)>.Failure(spec.Error);
                if(spec.Value.Rule.ExistingOnly)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"该训练已停止开放，已有加成仍然有效。");
                var row=item.Value;var t=(JObject)row["training"]!;int level=(int?)t[rule]??0;
                if(level>=spec.Value.Rule.MaximumLevel)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"Training is at its declared limit.");
                t[rule]=checked(level+1);row["revision"]=checked(expected.Value+1);return Change(id,level,level+1);
            });
            public Result<CompanionDevelopmentReceipt> GrantEquipment(string c,string rule,string origin)=>Grant(c,rule,origin,null);
            private Result<CompanionDevelopmentReceipt> Grant(string c,string rule,string origin,int? grade)=>Edit(c,origin,"grant",grade.HasValue?new JArray(rule,grade.Value):new JArray(rule),d=>
            {
                var spec=world.Rule(c,rule,CompanionRuleKind.Equipment);if(!spec.IsSuccess)return Result<(string,long,long)>.Failure(spec.Error);
                if(!world.developmentRules[rule].Holders.Contains(actor))return Fail<(string,long,long)>(CoreErrorCode.NotAuthorized,"Only the equipment provider can issue an original item.");
                if(spec.Value.Rule.ExistingOnly)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"该装备已停止发放，已有实物仍可使用。");
                var reserved=world.ReserveDrawSpace(c,d);if(!reserved.IsSuccess)return Result<(string,long,long)>.Failure(reserved.Error);
                string id=Hash(actor.LocalPlayer.Id,c,actor.Provider.Value,actor.Module.Value,origin);
                if(d.Items[id]!=null)return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"Equipment exists without its grant receipt.");
                var item=new JObject{["rule"]=rule,["origin"]=origin,["level"]=1,["revision"]=1};
                var price=world.StampEquipment(rule,item,grade);if(!price.IsSuccess)return Result<(string,long,long)>.Failure(price.Error);
                d.Items[id]=item;return Change(id,0,1);
            });
            public Result<CompanionDevelopmentReceipt> Enhance(string c,string id,Revision expected,string intent)=>Edit(c,intent,"enhance",new JArray(id,expected.Value),d=>
            {
                if(!Named(id)||d.Items[id] is not JObject item)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"Unknown equipment.");
                if((long)item["revision"]! !=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"The equipment has changed.");
                var spec=world.Rule(c,(string)item["rule"]!,CompanionRuleKind.Equipment);if(!spec.IsSuccess)return Result<(string,long,long)>.Failure(spec.Error);
                int level=(int)item["level"]!;if(level>=spec.Value.Rule.MaximumLevel)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"Equipment is at its declared limit.");
                var charged=world.PayUpgrade(d,item,level);if(!charged.IsSuccess)return Result<(string,long,long)>.Failure(charged.Error);
                var roll=world.UpgradeDrawItem(item,level);if(!roll.IsSuccess)return Result<(string,long,long)>.Failure(roll.Error);
                if((string?)item["wearer"] is string wearer){var permitted=d.Settled(wearer);if(!permitted.IsSuccess)return Result<(string,long,long)>.Failure(permitted.Error);permitted.Value["revision"]=checked((long)permitted.Value["revision"]!+1);}
                item["level"]=level+1;item["revision"]=checked(expected.Value+1);return Change(id,level,level+1);
            });
            public Result<CompanionDevelopmentReceipt> Equip(string c,string id,Revision expected,string gear,string intent)=>Edit(c,intent,"equip",new JArray(id,expected.Value,gear),d=>
            {
                var item=d.Settled(id,expected);if(!item.IsSuccess)return Result<(string,long,long)>.Failure(item.Error);
                if(!Named(gear)||d.Items[gear] is not JObject piece)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"Unknown equipment.");
                var spec=world.Rule(c,(string)piece["rule"]!,CompanionRuleKind.Equipment);if(!spec.IsSuccess)return Result<(string,long,long)>.Failure(spec.Error);
                string slot=spec.Value.Rule.Slot!;var worn=(JObject)item.Value["equipment"]!;
                if((string?)piece["wearer"]==id&&(string?)worn[slot]==gear)return Change(id,expected.Value,expected.Value);
                if((string?)piece["wearer"]!=null)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"The physical equipment already occupies a slot.");
                if((string?)worn[slot] is string old)Detach((JObject)d.Items[old]!);
                worn[slot]=gear;piece["wearer"]=id;piece["revision"]=checked((long)piece["revision"]!+1);item.Value["revision"]=checked(expected.Value+1);return Change(id,expected.Value,expected.Value+1);
            });
            private static void Detach(JObject item){item.Remove("wearer");item["revision"]=checked((long)item["revision"]!+1);}
            public Result<CompanionDevelopmentReceipt> Unequip(string c,string id,Revision expected,string slot,string intent)=>Edit(c,intent,"unequip",new JArray(id,expected.Value,slot),d=>
            {
                var item=d.Settled(id,expected);if(!item.IsSuccess)return Result<(string,long,long)>.Failure(item.Error);
                var worn=(JObject)item.Value["equipment"]!;
                if(!Named(slot)||(string?)worn[slot] is not string gear)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"This slot is empty.");
                Detach((JObject)d.Items[gear]!);worn.Remove(slot);item.Value["revision"]=checked(expected.Value+1);return Change(id,expected.Value,expected.Value+1);
            });
            public Result<CompanionDevelopmentReceipt> SelectDeployment(ScopeRef adventure,string c,string? id,string intent)
            {
                var check=actor.CheckWrite(adventure);if(!check.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(check.Error);
                var save=world.AdventureKey(adventure);if(!save.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(save.Error);
                return Edit(c,intent,"select",new JArray(save.Value,new JValue(id)),d=>
                {
                    if(id!=null)
                    {
                        var settled=d.Settled(id);if(!settled.IsSuccess)return Result<(string,long,long)>.Failure(settled.Error);
                        int cap=world.collections?.CarryCapacity(c)??0;
                        if(!CompanionRosters.CanDeploy(d,cap,save.Value,id))
                            return Fail<(string,long,long)>(CoreErrorCode.Conflict,"请先将该个体从仓库换入本局携带队。");
                    }
                    d.Party[save.Value]=id==null?JValue.CreateNull():new JValue(id);
                    return Change(id??"",d.Revision,d.Revision+1);
                });
            }
            public Result<string?> GetSelected(ScopeRef adventure,string c)
            {
                var check=actor.CheckRead(adventure);if(!check.IsSuccess)return Result<string?>.Failure(check.Error);
                var save=world.AdventureKey(adventure);return save.IsSuccess?Read(c,d=>
                {
                    string? prev=CompanionRosters.Selected(d,world.collections?.CarryCapacity(c)??0,save.Value);
                    return prev!=null&&!CompanionRosters.CanDeploy(d,world.collections?.CarryCapacity(c)??0,save.Value,prev)?
                        Fail<string?>(CoreErrorCode.NeedsReconciliation,"本局原出战个体仍在仓库，请选定一个携带位恢复。"):Result<string?>.Success(prev);
                }):Result<string?>.Failure(save.Error);
            }
            public Result<CompanionLoadout> PreviewLoadout(string c,string id,string rule)=>Read(c,d=>world.Loadout(c,actor.LocalPlayer,id,rule,d));
        }

        private Result<CompanionLoadout> Loadout(string c,OwnerRef owner,string id,string deploy,CompanionCollectionFile.Development d)
        {
            var settled=d.Settled(id);if(!settled.IsSuccess)return Result<CompanionLoadout>.Failure(settled.Error);
            var row=settled.Value;string species=(string)row["species"]!;
            var rule=Rule(c,deploy,CompanionRuleKind.Deployment);if(!rule.IsSuccess)return Result<CompanionLoadout>.Failure(rule.Error);
            if(rule.Value.Rule.Species!="*"&&rule.Value.Rule.Species!=species)return Fail<CompanionLoadout>(CoreErrorCode.InvalidInput,"The deployment rule does not cover this species.");
            var training=((JObject)row["training"]!).ToObject<Dictionary<string,int>>()!;var equipment=((JObject)row["equipment"]!).ToObject<Dictionary<string,string>>()!;
            var sets=new Dictionary<string,int>(StringComparer.Ordinal);var activeSets=new List<string>();var components=new List<string>();
            int hp=0,atk=0,def=0,actions=0;
            void Add(CompanionRuleRegistration r,int n)
            {
                var a=r.Rule.Attributes;checked{hp+=a.Health*n;atk+=a.Attack*n;def+=a.Defense*n;actions+=a.Actions*n;}
                components.Add(Hash(r.Id,Signature(r.Rule),Invariant(n)));
            }
            Add(rule.Value,1);
            var wornInstances=d.Equipment(equipment.Values);
            var originals=wornInstances.ToDictionary(i=>i.Id,StringComparer.Ordinal);
            if(wornInstances.Any(item=>item.DrawCatalog==null&&RequiresGearRoll(c,item.Rule)))
                return Fail<CompanionLoadout>(CoreErrorCode.SourceUnavailable,"缺少已穿戴装备的原发布表及签发词条。");
            var gear=BuildGear(equipment.Select(p=>GearPiece.From(originals[p.Value],p.Key)).OfType<GearPiece>());
            if(!gear.IsSuccess)return Result<CompanionLoadout>.Failure(gear.Error);
            if(gear.Value.Evidence.Count>0)components.Add(gear.Value.Fingerprint);
            hp=checked(hp+gear.Value.Hp);def=checked(def+gear.Value.Armor);
            CompanionGrowthSnapshot? growth=null;
            if(rule.Value.Rule.Growth!=null)
            {
                var resolved=ReadGrowth(row,id,rule.Value,extra:gear.Value.Origins);
                if(!resolved.IsSuccess)return Result<CompanionLoadout>.Failure(resolved.Error);
                growth=resolved.Value;
                hp=checked(hp+growth.Attributes.Health);atk=checked(atk+growth.Attributes.Attack);def=checked(def+growth.Attributes.Defense);
                components.Add(GrowthTerm(growth));
            }
            foreach(var t in training.OrderBy(x=>x.Key,StringComparer.Ordinal))
            {
                var source=Rule(c,t.Key,CompanionRuleKind.Training);if(!source.IsSuccess)return Result<CompanionLoadout>.Failure(source.Error);
                if(t.Value>source.Value.Rule.MaximumLevel)return Fail<CompanionLoadout>(CoreErrorCode.Conflict,"Saved training exceeds the current limit: "+t.Key);
                Add(source.Value,t.Value);
            }
            foreach(var worn in equipment.OrderBy(x=>x.Key,StringComparer.Ordinal))
            {
                var item=d.Items[worn.Value]!;var source=Rule(c,(string)item["rule"]!,CompanionRuleKind.Equipment);if(!source.IsSuccess)return Result<CompanionLoadout>.Failure(source.Error);
                int level=(int)item["level"]!;if(source.Value.Rule.Slot!=worn.Key||level>source.Value.Rule.MaximumLevel)return Fail<CompanionLoadout>(CoreErrorCode.Conflict,"Saved equipment no longer fits its declared slot or level.");
                if(source.Value.Rule.Set is string group)sets[group]=sets.TryGetValue(group,out int count)?count+1:1;
                components.Add(Hash(worn.Key,worn.Value,Invariant((long)item["revision"]!)));Add(source.Value,level);
            }
            foreach(var s in developmentRules.Values.Select(x=>x.Registration).Where(x=>x.Rule.Collection==c&&x.Rule.Kind==CompanionRuleKind.EquipmentSet).OrderBy(x=>x.Id,StringComparer.Ordinal))
                if(sets.TryGetValue(s.Rule.Set!,out int n)&&n>=s.Rule.Pieces){activeSets.Add(s.Id);Add(s,1);}
            if(hp>1000000||atk>100000||def>100000||actions>20)return Fail<CompanionLoadout>(CoreErrorCode.InvalidInput,"The aggregate exceeds the supported battle attribute range.");
            TrainingState? school=null;
            if(HasBirthDeclaration(c,species,(string?)row["originalForm"]?["variant"]??species)||row["birth"]!=null||row["school"]!=null)
            {
                try{school=IndividualTraining(c,row,id);components.Add(SchoolTerm(OfferTraining(school)));}
                catch(Exception e){return Fail<CompanionLoadout>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
            }
            long revision=(long)row["revision"]!;string fingerprint=Hash(c,owner.Id,id,species,Invariant(revision),Hash(components.ToArray()));
            var loadout=new CompanionLoadout(c,owner,id,species,deploy,rule.Value.Rule.PartnerDefinition!,revision,fingerprint,
                new CompanionAttributes(hp,atk,def,actions),training,equipment,activeSets){Growth=growth,EquipmentStats=gear.Value.View(),WornInstances=Array.AsReadOnly(wornInstances.ToArray())};
            if(school!=null)
            {
                loadout.Abilities=ViewTraining(school);
                loadout.TrainingSources=new[]{school.IntentSource,school.TrainingSource,school.ElementSource};
                loadout.TrainingCapture=school.Capture;
            }
            return Result<CompanionLoadout>.Success(loadout);
        }
    }
}
