using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private enum CarryPhase { Deploy, Restore, Recall, Closed, Reconcile }
    private sealed class CarryOffer
    {
        public string Save="",Room="",Owner="",Template="",Recall="",TemplateDigest="",RecallDigest="",DeploySignature="",RecallSignature="";
        public long Membership;
        public DeployRequest Load=null!;
    }
    private sealed class CarryNotice
    {
        public string Token="",Room="",Owner="",Signature="",Unit="",Physical="",Source="",Receipt="",Reason="";
        public long Membership,Serial;
        public int Exchanges,Cost;
        public CarryPhase Phase;
        public CarryBody? Body;
    }
    private sealed class CarryPlay
    {
        public string Token="",Physical="",Unit="",Room="";
        public long Serial,Membership;
        public int Batch;
        public CarryBody? Body;
        public SortedDictionary<string,string> PhysicalActions=new(StringComparer.Ordinal);
    }
    private sealed class CarryApplied {public string Token="",Unit="",Result="";public long Serial;}
    private sealed class CarrySeat
    {
        internal CarryOffer Offer=null!;internal CarryNotice Notice=null!;internal WireUnit Blueprint=null!;
        internal FightManager Fight=null!;internal object Epoch=null!;internal IStatusManager OwnerBody=null!;
        internal int CostStep;
        internal string Retiring="";
    }
    private sealed class LocalCarry
    {
        internal CarryOffer Offer=null!;internal CarryNotice? Notice;
        internal FightManager Fight=null!;internal RoleTable Role=null!;internal object Epoch=null!;
        internal IStatusManager? OriginalBody;
        internal NetworkTicket? Opening,Applied;
        internal DataConfig? Physical,OpeningTemplate;
        internal string Issued="",Applying="",RestoreResult="",Paying="",Refund="",LastIssue="";
        internal bool Closed;
        internal int OpenAttempts,ConfirmAttempts;
        internal DateTime NextOpen,ConfirmAfter,PaymentDeadline;
    }
    private readonly Dictionary<(ScopeRef Battle,string Rule),LocalCarry> localCarries=new();
    private readonly Dictionary<(ScopeRef Battle,string Owner,string Rule),CarrySeat> carrySeats=new();
    private readonly Dictionary<(ScopeRef Battle,string Play),CarryPlay> carryPayments=new();
    private static bool IsCarryCard(CompanionCardEffect s)=>s.Kind==CompanionCardEffectKind.DeployEntryCard||s.Kind==CompanionCardEffectKind.RecallEntryCard;
    private EffectRegistration? FrozenCarrySource(ScopeRef battle,string physical,string card)
    {
        foreach(var row in localCarries.Where(x=>x.Key.Battle.Equals(battle)).Select(x=>x.Value))
            if(row.Notice is CarryNotice n&&row.Issued==physical&&n.Physical==physical&&(row.Offer.Template==card||row.Offer.Recall==card)&&
                battleCardSources.TryGetValue((battle,n.Signature),out var frozen)&&frozen.CardDefinition==card)
                return new EffectRegistration{Spec=frozen,Signature=n.Signature};
        return null;
    }
    private bool IsCarryRule(string? rule)=>cardRules.Values.Any(x=>x.Spec.Kind==CompanionCardEffectKind.DeployEntryCard&&x.Spec.DeploymentRule==rule);
    private static bool ValidCarryRule(SessionAccess owner,CompanionCardEffect s)=>!IsCarryCard(s)?s.PairedCard==null&&s.ExchangeCost==0&&s.OpeningBlessing==null:
        (s.OpeningBlessing==null||s.Kind==CompanionCardEffectKind.DeployEntryCard&&Named(s.OpeningBlessing)&&
            s.OpeningBlessing.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal))&&
        Named(s.PairedCard)&&s.PairedCard!=s.CardDefinition&&s.PairedCard!.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)&&
        Named(s.DeploymentRule)&&s.DeploymentRule!.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)&&s.ExchangeCost>=0&&s.ExchangeCost<=999&&s.Return==null&&
        (s.EntryPresentation==null||s.EntryPresentation.Count<=8&&s.EntryPresentation.All(x=>new[]{"Name","Name_en","Name_ja","Name_zh-Hant","Description","Description_en","Description_ja","Description_zh-Hant"}.Contains(x.Key)&&x.Value!=null&&x.Value.Length<=256));
    private static string CarryProof(string declaration,CarryPlay p)=>Hash("entry-card",declaration,p.Token,Invariant(p.Serial),p.Physical,p.Unit,p.Room,
        Invariant(p.Membership),Invariant(p.Batch),p.Body?.Digest()??"",JsonConvert.SerializeObject(p.PhysicalActions?.OrderBy(v=>v.Key,StringComparer.Ordinal)));
    private static string CarryPhysical(CarryNotice n)=>"carry-"+Hash(n.Token,Invariant(n.Serial),n.Phase.ToString()).Substring(0,32);
    private static T CloneCarry<T>(T item)=>JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(item))!;
    private bool CarryPair(string rule,out EffectRegistration summon,out EffectRegistration recall)
    {
        summon=null!;recall=null!;
        var candidates=cardRules.Values.Where(x=>x.Spec.Kind==CompanionCardEffectKind.DeployEntryCard&&x.Spec.DeploymentRule==rule).ToArray();
        if(candidates.Length!=1||!cardRules.TryGetValue(candidates[0].Spec.PairedCard!,out var second)||
            second.Spec.Kind!=CompanionCardEffectKind.RecallEntryCard||second.Spec.PairedCard!=candidates[0].Spec.CardDefinition||second.Spec.DeploymentRule!=rule)return false;
        summon=candidates[0];recall=second;return true;
    }
    private void FreezeCarryEntry(ScopeRef battle,string save,OwnerRef who,CompanionLoadout selected,DataConfig? opening=null)
    {
        if(!CarryPair(selected.DeploymentRule,out var source,out var recall)||
            (opening==null)!=(source.Spec.OpeningBlessing==null)||localCarries.ContainsKey((battle,selected.DeploymentRule)))return;
        try
        {
            var f=FightManager.Instance;var role=RoleTable.Instance;
            if(f==null||f.IsFake||role?.Id!=who.Id||f.TempVarsMap==null)return;
            var load=Require(FrozenRequest(selected,null));
            var offer=new CarryOffer{Save=save,Room=room,Membership=roomGeneration,Owner=who.Id,Load=load,Template=source.Spec.CardDefinition,
                Recall=recall.Spec.CardDefinition,TemplateDigest=CarrySource(DataType.Card,source.Spec.CardDefinition),RecallDigest=CarrySource(DataType.Card,recall.Spec.CardDefinition),
                DeploySignature=source.Signature,RecallSignature=recall.Signature};
            localCarries[(battle,selected.DeploymentRule)]=new LocalCarry{OpeningTemplate=opening,Offer=offer,Fight=f,Epoch=f.TempVarsMap,Role=role};
            battleCardSources[(battle,source.Signature)]=source.Spec;battleCardSources[(battle,recall.Signature)]=recall.Spec;
        }catch(Exception ex){Diag.For(log, "companion.entry-card-unavailable")?.Write(("rule", selected.DeploymentRule), ("reason", ex.GetBaseException()));}
    }
    private bool ActualCarryOwner(ScopeRef b,LocalCarry local)
    {
        var f=FightManager.Instance;var body=FightPlayer.Instance?.Status;
        if(!scopes.IsLive(b)||!ReferenceEquals(local.Role,RoleTable.Instance)||!ReferenceEquals(f,local.Fight)||f==null||f.IsFake||
            !ReferenceEquals(local.Epoch,f.TempVarsMap)||local.Offer.Room!=room||local.Offer.Membership!=roomGeneration||authority?.LocalPlayer.Id!=local.Offer.Owner||
            body==null||!ReferenceEquals(RoleBody(local.Offer.Owner),body))return false;
        local.OriginalBody??=body;return ReferenceEquals(local.OriginalBody,body);
    }
    private Result<Unit> CheckCarryOffer(NetworkActionContext<CarryOffer> c)
    {
        var p=c.Payload;var f=FightManager.Instance;
        if(p==null||p.Load==null||!scopes.IsAuthority||f==null||f.IsFake||f.TempVarsMap==null||!f.TempRoleList.ContainsKey(c.Player.Id)||
            RoleBody(c.Player.Id)==null||c.Player.Id!=p.Owner||p.Room!=room||p.Membership!=roomGeneration||Adventure(c.Scope) is not ScopeRef adventure||
            !AdventureKey(adventure).IsSuccess||AdventureKey(adventure).Value!=p.Save||!CarryPair(p.Load.Rule,out var a,out var r)||
            a.Signature!=p.DeploySignature||r.Signature!=p.RecallSignature||a.Spec.CardDefinition!=p.Template||r.Spec.CardDefinition!=p.Recall||
            CarrySource(DataType.Card,p.Template)!=p.TemplateDigest||CarrySource(DataType.Card,p.Recall)!=p.RecallDigest)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"原冒险、成员、原进战卡或出战声明暂不可核对。");
        if(a.Spec.OpeningBlessing is string grant&&!HasOpeningBlessing(c.Player.Id,grant))
            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"房主无法核对本次开战的原祝福。");
        if(carrySeats.ContainsKey((c.Scope,c.Player.Id,p.Load.Rule)))return Fail<Unit>(CoreErrorCode.Conflict,"本人的原进战席已经生成。");
        var source=ValidateLoadout(c.Scope,c.Player,p.Load,false);return source.IsSuccess?Ok():Result<Unit>.Failure(source.Error);
    }
    private Result<string> StageCarryOffer(IStagingContext st,NetworkActionContext<CarryOffer> c)
    {
        var write=operations.StageMemory(authority!,st,"companion/entry-card/"+c.Payload.Load.Rule,()=>CheckCarryOffer(c),()=>
        {
            var p=c.Payload;var blueprint=Require(ValidateLoadout(c.Scope,c.Player,p.Load,false));
            CarryPair(p.Load.Rule,out var a,out var r);var f=FightManager.Instance!;
            var seat=new CarrySeat{Offer=CloneCarry(p),Blueprint=blueprint,Fight=f,Epoch=f.TempVarsMap,OwnerBody=RoleBody(c.Player.Id)!,CostStep=a.Spec.ExchangeCost,
                Notice=new CarryNotice{Token=st.Operation.Value,Owner=c.Player.Id,Room=room,Membership=roomGeneration,Source=p.Load.Rule,Phase=CarryPhase.Deploy,Serial=1,Signature=p.DeploySignature}};
            seat.Notice.Physical=CarryPhysical(seat.Notice);carrySeats.Add((c.Scope,c.Player.Id,p.Load.Rule),seat);
            battleCardSources[(c.Scope,p.DeploySignature)]=a.Spec;battleCardSources[(c.Scope,p.RecallSignature)]=r.Spec;
            dirty=true;Diag.For(log, "companion.entry-card-offered")?.Write(("player", c.Player.Id), ("original", p.Load.Individual), ("token", seat.Notice.Token));
        });
        return write.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(write.Error);
    }
    private void WriteCarryCards(ScopeRef scope,string recipient,Dictionary<string,string> values)
    {
        foreach(var entry in carrySeats.Where(r=>r.Key.Battle.Equals(scope)&&r.Key.Owner==recipient))
            values["carry/"+entry.Value.Notice.Token]=JsonConvert.SerializeObject(entry.Value.Notice);
    }
    private void ReadCarryCard(ScopeRef scope,string key,string? input)
    {
        if(string.IsNullOrEmpty(input))return;
        var n=JsonConvert.DeserializeObject<CarryNotice>(input!);
        if(n==null||key!=n.Token||n.Owner!=authority?.LocalPlayer.Id||n.Room!=room||n.Membership!=roomGeneration||n.Serial<1||
            !localCarries.TryGetValue((scope,n.Source),out var local)||local.Notice!=null&&(local.Notice.Token!=n.Token||local.Notice.Serial>n.Serial))return;
        local.Notice=n;
    }
    private void ClearCarryCards(ScopeRef scope)
    {
        foreach(var k in localCarries.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())localCarries.Remove(k);
        foreach(var k in carrySeats.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())carrySeats.Remove(k);
        foreach(var k in carryPayments.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())carryPayments.Remove(k);
    }
}
