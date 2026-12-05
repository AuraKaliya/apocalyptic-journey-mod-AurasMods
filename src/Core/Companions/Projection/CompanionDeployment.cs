using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed class Contribution { public string Rule="",Signature="",Slot="",Item="";public int Level;public long Revision; public GearPiece? Gear; }
        private sealed class DeployRequest
        {
            public string Collection="",Rule="",RuleSignature="",Individual="",Species="",Fingerprint="",Play="",Card="";
            public int RankValue;public int[]? RankOrigins;
            public string GrowthProfile="";
            public int GrowthLevel,GrowthAptitude;
            public FormGrowthEvidence? GrowthForm;
            public TrainingOffer? School;
            public long Revision;public List<Contribution> Contributions=new List<Contribution>();
        }
        private sealed class EffectRequest
        {
            public string Card="",Play="",Signature="",Target="";
            public int Step;
            public DeployRequest? Deployment;
            public RoleInput? Role;
            public CarryPlay? Carry;
        }
        private sealed class WithdrawRequest { public string Token=""; }
        private readonly Dictionary<(ScopeRef,string,string,string,string),Issued> issued=new Dictionary<(ScopeRef,string,string,string,string),Issued>();
        private sealed class Issued
        {
            internal readonly string Arguments;internal readonly NetworkTicket Ticket;
            internal Issued(string arguments,NetworkTicket ticket){Arguments=arguments;Ticket=ticket;}
        }
        private Result<DeployRequest> RequestData(SessionAccess caller,ScopeRef battle,string collection,string rule,string? sourcePlay)
        {
            var can=caller.CheckWrite(battle);if(!can.IsSuccess)return Result<DeployRequest>.Failure(can.Error);
            if(battle.Kind!=ScopeKind.Battle||Adventure(battle) is not ScopeRef adventure||!caller.HasLocalPlayer||network?.CurrentMembership.LocalMember!=caller.LocalPlayer.Id)
                return Fail<DeployRequest>(CoreErrorCode.NotAuthorized,"A live battle, an authenticated local owner and an adventure selection are required.");
            var api=BindDevelopment(caller);var chosen=api.GetSelected(adventure,collection);
            if(!chosen.IsSuccess)return Result<DeployRequest>.Failure(chosen.Error);
            if(chosen.Value==null)return Fail<DeployRequest>(CoreErrorCode.SourceUnavailable,"请先在冒险地图选择本局出战精灵。");
            var value=api.PreviewLoadout(collection,chosen.Value,rule);if(!value.IsSuccess)return Result<DeployRequest>.Failure(value.Error);
            return FrozenRequest(value.Value,sourcePlay);
        }
        private Result<DeployRequest> FrozenRequest(CompanionLoadout s,string? sourcePlay)
        {
            var result=new DeployRequest{Collection=s.Collection,Rule=s.DeploymentRule,RuleSignature=developmentRules[s.DeploymentRule].Signature,Individual=s.Individual,
                Species=s.Species,Fingerprint=s.Fingerprint,Revision=s.IndividualRevision.Value,Play=sourcePlay??""};
            if(s.Growth!=null)
            {
                result.GrowthProfile=s.Growth.Profile;result.GrowthLevel=s.Growth.Level;result.GrowthAptitude=s.Growth.Aptitude;
                result.RankValue=s.Growth.RankValue;
                if(s.Growth.RankAllocation is {} allocation)result.RankOrigins=new[]{allocation.Magic,allocation.Spirit,allocation.Luck,allocation.Perception};
                var f=s.Growth.OriginalForm;
                if(f!=null)result.GrowthForm=new FormGrowthEvidence{Source=f.Source,Variant=f.Variant,Rarity=f.Rarity,Health=f.BaseHp,Attack=f.BaseAttack,Armor=f.BaseDefense};
            }
            if(s.Abilities!=null)result.School=OfferTraining(s);
            foreach(var t in s.Training.OrderBy(k=>k.Key,StringComparer.Ordinal))result.Contributions.Add(new Contribution{Rule=t.Key,Signature=developmentRules[t.Key].Signature,Level=t.Value});
            var items=s.WornInstances.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            foreach(var t in s.Equipment.OrderBy(k=>k.Key,StringComparer.Ordinal))
            {
                if(!items.TryGetValue(t.Value,out var item)||item.EquippedBy!=s.Individual)return Fail<DeployRequest>(CoreErrorCode.StaleRevision,"The selected equipment changed.");
                result.Contributions.Add(new Contribution{Rule=item.Rule,Signature=developmentRules[item.Rule].Signature,Level=item.Level,Slot=t.Key,Item=item.Id,Revision=item.Revision.Value,Gear=GearPiece.From(item,t.Key)});
            }
            return Result<DeployRequest>.Success(result);
        }
        private Result<WireUnit> ValidateLoadout(ScopeRef battle,OwnerRef player,DeployRequest p,bool requireSeat=true)
        {
            if(p==null||!Named(p.Collection)||!Named(p.Rule)||!Named(p.Species)||!Digest(p.Individual)||!Digest(p.Fingerprint)||p.Revision<1||
                p.Contributions==null||p.Contributions.Count>128||p.Contributions.Any(x=>x==null||!Named(x.Rule)||!Digest(x.Signature)||x.Slot==null||x.Level<0))
                return Fail<WireUnit>(CoreErrorCode.InvalidInput,"Malformed deployment offer.");
            var declaration=Rule(p.Collection,p.Rule,CompanionRuleKind.Deployment);if(!declaration.IsSuccess)return Result<WireUnit>.Failure(declaration.Error);
            if(developmentRules[p.Rule].Signature!=p.RuleSignature||declaration.Value.Rule.Species!="*"&&declaration.Value.Rule.Species!=p.Species)
                return Fail<WireUnit>(CoreErrorCode.Conflict,"Deployment rule or species differs from the host.");
            if(actors.Values.Any(x=>x.Unit.Battle.Equals(battle)&&!x.Data.Retired&&x.Data.Owner==player.Id&&x.Data.Collection==p.Collection&&x.Data.Individual==p.Individual))
                return Fail<WireUnit>(CoreErrorCode.Conflict,"This original individual is already deployed.");
            var spec=declaration.Value.Rule;var data=new WireUnit{Owner=player.Id,Controller=player.Id,Team=CombatTeam.Players,Side=CombatTeam.Players,Definition=spec.PartnerDefinition!,
                Collection=p.Collection,DeploymentRule=p.Rule,Species=p.Species,Individual=p.Individual,Revision=p.Revision,Fingerprint=p.Fingerprint,CapturedForm=spec.UseCapturedForm,Play=p.Play};
            var slots=new HashSet<string>(StringComparer.Ordinal);var tracks=new HashSet<string>(StringComparer.Ordinal);var sets=new Dictionary<string,int>(StringComparer.Ordinal);
            long hp=0,atk=0,def=0,actions=0;
            var components=new List<string>{Hash(p.Rule,p.RuleSignature,"1")};
            void Add(CompanionAttributes a,int n){hp+=(long)a.Health*n;atk+=(long)a.Attack*n;def+=(long)a.Defense*n;actions+=(long)a.Actions*n;}
            Add(spec.Attributes,1);
            if(p.Contributions.Any(x=>x.Gear!=null&&(x.Gear.Rule!=x.Rule||x.Gear.Level!=x.Level||x.Gear.Item!=x.Item||x.Gear.Slot!=x.Slot)))
                return Fail<WireUnit>(CoreErrorCode.Conflict,"装备附属词条没有绑定原穿戴物或部位。");
            if(p.Contributions.Any(x=>x.Slot.Length>0&&x.Gear==null&&RequiresGearRoll(p.Collection,x.Rule)))
                return Fail<WireUnit>(CoreErrorCode.SourceUnavailable,"缺少本次穿戴实物所需的原发布表及签发词条。");
            var gearBuild=BuildGear(p.Contributions.Select(x=>x.Gear).OfType<GearPiece>());
            if(!gearBuild.IsSuccess)return Result<WireUnit>.Failure(gearBuild.Error);
            var kit=gearBuild.Value;
            if(kit.Evidence.Count!=0)components.Add(kit.Fingerprint);
            hp+=kit.Hp;def+=kit.Armor;data.Initiative=checked(100+kit.Initiative);data.SetActions=kit.Actions.ToArray();data.OpeningEffects=kit.Buffs;data.OpeningSources=kit.Sources;data.IntentEnergy=kit.Energy;
            if(spec.Growth is CompanionGrowthPlan plan)
            {
                var raw=p.GrowthForm;string variant=raw?.Variant??p.Species;
                data.IntentVariant=variant;
                var form=FindSpecies(plan,p.Species,variant)??(raw==null?null:FromCapture(plan,p.Species,variant,raw.Source,raw.Rarity,raw.Health,raw.Attack,raw.Armor));
                if(form==null||form.Id!=p.GrowthProfile||p.GrowthLevel<1||p.GrowthLevel>plan.MaximumLevel||p.GrowthAptitude<0||p.GrowthAptitude>100)
                    return Fail<WireUnit>(CoreErrorCode.InvalidInput,"原形成长档案、等级或资质不匹配。");
                CompanionOrigins? rankAllocation=null;
                if(p.RankOrigins!=null){if(p.RankOrigins.Length!=4)return Fail<WireUnit>(CoreErrorCode.InvalidInput,"出战归元分配缺少原有列。");
                    rankAllocation=new CompanionOrigins(p.RankOrigins[0],p.RankOrigins[1],p.RankOrigins[2],p.RankOrigins[3]);}
                if(plan.Ascension==null?p.RankValue!=0||p.RankOrigins!=null:!ValidAllocation(plan.Ascension,p.RankValue,rankAllocation))
                    return Fail<WireUnit>(CoreErrorCode.InvalidInput,"原精灵的星级或分配超出已登记规则。");
                var resolved=Evaluate(plan,form,p.Individual,p.GrowthLevel,0,p.GrowthAptitude,p.GrowthLevel,kit.Origins,p.RankValue,rankAllocation);
                Add(resolved.Attributes,1);data.AbsoluteGrowth=true;data.IntentEnergy=checked(kit.Energy+resolved.IntentEnergy);
                components.Add(GrowthTerm(resolved));
            }
            else if(p.GrowthProfile!=""||p.GrowthLevel!=0||p.GrowthAptitude!=0||p.GrowthForm!=null||p.RankValue!=0||p.RankOrigins!=null)return Fail<WireUnit>(CoreErrorCode.Conflict,"出战规则没有这份成长档案。");
            foreach(var part in p.Contributions.OrderBy(x=>x.Slot.Length>0).ThenBy(x=>x.Slot.Length>0?x.Slot:x.Rule,StringComparer.Ordinal))
            {
                bool gear=part.Slot.Length!=0;
                var match=Rule(p.Collection,part.Rule,gear?CompanionRuleKind.Equipment:CompanionRuleKind.Training);if(!match.IsSuccess)return Result<WireUnit>.Failure(match.Error);
                var r=match.Value.Rule;
                if(developmentRules[part.Rule].Signature!=part.Signature||part.Level>r.MaximumLevel||gear&&(part.Level<1||!Digest(part.Item)||part.Revision<1||r.Slot!=part.Slot||!slots.Add(part.Slot))||!gear&&!tracks.Add(part.Rule))
                    return Fail<WireUnit>(CoreErrorCode.Conflict,"Overlapping slots, duplicate training, outdated rule or invalid level.");
                if(gear)components.Add(Hash(part.Slot,part.Item,Invariant(part.Revision)));
                components.Add(Hash(part.Rule,part.Signature,Invariant(part.Level)));
                Add(r.Attributes,part.Level);if(gear&&r.Set is string set)sets[set]=sets.TryGetValue(set,out int n)?n+1:1;
            }
            foreach(var row in developmentRules.Values.Select(r=>r.Registration).Where(r=>r.Rule.Kind==CompanionRuleKind.EquipmentSet&&r.Rule.Collection==p.Collection).OrderBy(r=>r.Id,StringComparer.Ordinal))
                if(sets.TryGetValue(row.Rule.Set!,out int n)&&n>=row.Rule.Pieces){Add(row.Rule.Attributes,1);components.Add(Hash(row.Id,Signature(row.Rule),"1"));}
            var ability=AdmitTraining(p,data);if(!ability.IsSuccess)return Result<WireUnit>.Failure(ability.Error);
            if(p.School!=null)components.Add(SchoolTerm(p.School));
            if(Hash(p.Collection,player.Id,p.Individual,p.Species,Invariant(p.Revision),Hash(components.ToArray()))!=p.Fingerprint)
                return Fail<WireUnit>(CoreErrorCode.Conflict,"The registered sources do not reproduce the supplied deployment fingerprint.");
            if(hp>1000000||atk>100000||def>100000||actions>20)return Fail<WireUnit>(CoreErrorCode.InvalidInput,"The submitted attributes exceed the supported battle range.");
            data.Health=(int)hp;data.Attack=(int)atk;data.Defense=(int)def;data.Actions=(int)actions;
            if(native==null)return Fail<WireUnit>(CoreErrorCode.SourceUnavailable,"No native partner surface.");
            if(requireSeat){var capacity=native.CanAdd(player,data.Definition);if(!capacity.IsSuccess)return Result<WireUnit>.Failure(capacity.Error);}
            var shape=(native as NativeCompanions)?.CheckSpawn(data.Definition,data.CapturedForm?data.Species:null,data.Actions);
            if(shape!=null&&!shape.IsSuccess)return Result<WireUnit>.Failure(shape.Error);
            return Result<WireUnit>.Success(data);
        }
        private static bool Digest(string? x)=>x!=null&&x.Length==64&&x.All(Uri.IsHexDigit);
        private Result<Unit> CheckDeploy(NetworkActionContext<DeployRequest> c)
        {
            if(!scopes.IsAuthority||c.Payload==null||c.Payload.Play.Length!=0)return Fail<Unit>(CoreErrorCode.NotAuthorized,"A direct deployment cannot claim a card effect.");
            if(IsCarryRule(c.Payload.Rule)||carrySeats.ContainsKey((c.Scope,c.Player.Id,c.Payload.Rule)))return Fail<Unit>(CoreErrorCode.NotAuthorized,"请使用本人进战时领到的出战实牌。");
            var validated=ValidateLoadout(c.Scope,c.Player,c.Payload);return validated.IsSuccess?Ok():Result<Unit>.Failure(validated.Error);
        }
        private Result<string> StageDeploy(IStagingContext stage,NetworkActionContext<DeployRequest> c)
        {
            var start=operations.StageNativeStep(authority!,stage,"companion/deploy/"+c.Player.Id,()=>CheckDeploy(c),()=>
            {var d=Require(ValidateLoadout(c.Scope,c.Player,c.Payload));Spawn(c.Scope,stage.Operation,c.Player,d);});
            return start.IsSuccess?Result<string>.Success(JsonConvert.SerializeObject(new{operation=stage.Operation.Value})):Result<string>.Failure(start.Error);
        }
        private void Spawn(ScopeRef battle,OperationId operation,OwnerRef player,WireUnit d)
        {
            var source=native??throw new InvalidOperationException("The native party is not available.");
            if(source is not NativeCompanions n)throw new InvalidOperationException("A projection-capable host is required.");
            d.Token=operation.Value;d.Native=n.NextId();if(d.Individual.Length!=0)
            {
                if(previousDeployment.TryGetValue((battle,player.Id,d.Individual),out string previous))d.Previous=previous;
                else if(baselines.TryGetValue((battle,d.Collection,d.DeploymentRule),out var entry)&&entry.Owner.Equals(player)&&
                    entry.Result.IsSuccess&&entry.Result.Value.Individual==d.Individual)d.Previous=entry.Result.Value.Fingerprint;
            }
            d.Preparing=true;pendingUnits.Add((battle,d.Native),d);network?.ProjectionsChanged();
            try
            {
                var writer=d.RoleCareer.Length==0?player:new OwnerRef(OwnerKind.Player,d.RoleWriter);
                string id=d.RoleCareer.Length==0?source.Add(player,d.Definition):n.AddRole(writer,d.Definition);
                if(id!=d.Native)throw new InvalidOperationException("Native partner allocation disagreed with its reserved generation.");
                var roster=Require(snapshot(battle));var live=roster.Units.SingleOrDefault(u=>u.InstanceId==id)??throw new InvalidOperationException("The native projection did not materialize.");
                if(!n.TryUnit(id,out var model)||model is not Partner partner||!FightManager.Instance.patternManager.PatternList.Contains(partner)||
                    TempDataManager.Instance?.RoleStatusMap.TryGetValue(writer.Id,out var owned)!=true||!owned.Contains(id))
                    throw new InvalidOperationException("The native partner was not admitted to its original native execution seat.");
                d.Preparing=false;d.Sequence++;Install(battle,live.Unit,d);var fact=Projection(actors[(battle,id)]);known[(battle,id,live.Unit.Generation)]=fact;created[(battle,operation)]=fact;
                if(d.Individual.Length!=0)previousDeployment[(battle,player.Id,d.Individual)]=d.Fingerprint;
                log("event=companion.deployed operation="+operation+" battle="+battle.InstanceId+" unit="+id+" generation="+live.Unit.Generation+" player="+player.Id+" individual="+d.Individual+" fingerprint="+d.Fingerprint+" previous="+d.Previous);
            }
            catch
            {
                if(d.Preparing)
                {
                    d.Preparing=false;d.Uncertain=true;d.Sequence++;
                    log("event=companion.entry-unconfirmed operation="+operation+" unit="+d.Native+" owner="+player.Id);
                }
                throw;
            }
            finally{pendingUnits.Remove((battle,d.Native));dirty=true;network?.ProjectionsChanged();}
        }
        private sealed partial class BattleApi
        {
            public Result<NetworkActionReceipt> GetRequestResult(NetworkTicket ticket)
            {
                var check=actor.CheckRead(actor.Runtime);if(!check.IsSuccess)return Result<NetworkActionReceipt>.Failure(check.Error);
                return w.network!=null?w.network.Bind(actor).GetNetworkResult(ticket):Fail<NetworkActionReceipt>(CoreErrorCode.SourceUnavailable,"The companion transport has closed.");
            }
            private Result<NetworkTicket> Once(ScopeRef battle,string intent,string arguments,Func<Result<NetworkTicket>> send)
            {
                var check=actor.CheckWrite(battle);if(!check.IsSuccess)return Result<NetworkTicket>.Failure(check.Error);
                if(!Named(intent)||w.network==null||!w.network.CurrentMembership.Connected||!actor.HasLocalPlayer)return Fail<NetworkTicket>(CoreErrorCode.InvalidInput,"An authenticated owner and stable intent are required.");
                var key=(battle,actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,intent);
                if(w.issued.TryGetValue(key,out var previous))return previous.Arguments==arguments?Result<NetworkTicket>.Success(previous.Ticket):
                    Fail<NetworkTicket>(CoreErrorCode.Conflict,"The same intent requested a different action.");
                var sent=send();if(sent.IsSuccess)w.issued[key]=new Issued(arguments,sent.Value);return sent;
            }
            public Result<NetworkTicket> RequestDeployment(ScopeRef battle,string collection,string rule,string intent)=>Once(battle,intent,Hash("deploy",collection,rule),()=>
            {
                var data=w.RequestData(actor,battle,collection,rule,null);if(!data.IsSuccess)return Result<NetworkTicket>.Failure(data.Error);
                return w.network!.Bind(actor).SubmitNetworkAction(new NetworkActionRequest<DeployRequest>(w.commandPrefix+"Deploy",1,battle,intent,data.Value));
            });
            public Result<NetworkTicket> RequestWithdrawal(CombatUnitRef unit,string intent)
            {
                if(unit==null)return Fail<NetworkTicket>(CoreErrorCode.InvalidInput,"A unit is required.");
                return Once(unit.Battle,intent,Hash("withdraw",unit.InstanceId,Invariant(unit.Generation)),()=>
                {
                    var found=w.Resolve(unit,false);if(!found.IsSuccess)return Result<NetworkTicket>.Failure(found.Error);
                    if(found.Value.Data.Owner!=actor.LocalPlayer.Id)return Fail<NetworkTicket>(CoreErrorCode.NotAuthorized,"Only the original owner may withdraw this partner.");
                    return w.network!.Bind(actor).SubmitNetworkAction(new NetworkActionRequest<WithdrawRequest>(w.commandPrefix+"Withdraw",1,unit.Battle,intent,new WithdrawRequest{Token=found.Value.Data.Token}));
                });
            }
        }
        private Result<Actor> ForToken(ScopeRef b,string token)=>Named(token)&&actors.Values.FirstOrDefault(a=>a.Unit.Battle.Equals(b)&&a.Data.Token==token&&!a.Data.Retired) is Actor a?Result<Actor>.Success(a):
            Fail<Actor>(CoreErrorCode.SourceUnavailable,"The original deployment has retired.");
        private Result<Unit> CheckWithdrawal(NetworkActionContext<WithdrawRequest> c)
        {
            if(c.Payload==null)return Fail<Unit>(CoreErrorCode.InvalidInput,"Missing withdrawal.");
            var found=ForToken(c.Scope,c.Payload.Token);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);
            if(found.Value.Data.Owner!=c.Player.Id)return Fail<Unit>(CoreErrorCode.NotAuthorized,"The connected player does not own this projection.");
            return CheckRelease(found.Value,CompanionExit.Withdrawn);
        }
        private Result<string> StageWithdrawal(IStagingContext stage,NetworkActionContext<WithdrawRequest> c)
        {
            var r=operations.StageNativeStep(authority!,stage,"companion/withdraw/"+c.Payload.Token,()=>CheckWithdrawal(c),()=>Remove(Require(ForToken(c.Scope,c.Payload.Token)),CompanionExit.Withdrawn));
            return r.IsSuccess?Result<string>.Success(JsonConvert.SerializeObject(new{unit=c.Payload.Token})):Result<string>.Failure(r.Error);
        }
    }
}
