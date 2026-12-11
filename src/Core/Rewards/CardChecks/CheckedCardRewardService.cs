using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace Aura.Core.Rewards;

internal sealed partial class CheckedCardRewardService : IDisposable
{
    private const string Prefix="Aura.CheckedPrize.Order/1/";
    private sealed class Rule
    {
        internal string Provider="",Signature="";
        internal long Revision;
        internal CheckedCardReward Spec=null!;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly ScopeCatalog scopes;
    private readonly CombatCardService cards;
    private readonly NetworkActionService network;
    private readonly OperationCoordinator operations;
    private readonly SessionAccess host;
    private readonly string root;
    private readonly Func<string> saveIdentity;
    private readonly Func<DataType,string,string> publishedSource;
    private readonly Action<string> log;
    private readonly Dictionary<(string,string),Rule> active=new();
    private readonly Dictionary<(ScopeRef,string),Rule> historical=new();
    private readonly Dictionary<(ScopeRef,string),Rule[]> frozen=new();
    private readonly Dictionary<string,string> issues=new(StringComparer.Ordinal);
    private readonly Dictionary<string,CheckedRewardOrder> remote=new(StringComparer.Ordinal);
    private readonly Dictionary<string,CheckedRewardOrder> pending=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(ScopeRef Scope,object Fight,object Body)> battleOwners=new();
    private long revision;
    private bool Authority=>NetworkServer.active&&host.HasLocalPlayer&&scopes.IsAuthority;
    private string CurrentHost=>network.CurrentMembership.Connected?network.CurrentMembership.HostMember:Authority?host.LocalPlayer.Id:"";
    internal CheckedCardRewardService(ScopeCatalog scopes,CombatCardService cards,NetworkActionService network,OperationCoordinator operations,string root,Func<string> saveIdentity,Func<DataType,string,string> publishedSource,Action<string> log)
    {
        this.scopes=scopes;this.cards=cards;this.network=network;this.operations=operations;this.root=root;this.saveIdentity=saveIdentity;this.publishedSource=publishedSource;this.log=log;
        host=new SessionAccess(scopes,"Core","CheckedCardPrizes",log);
        cards.PrizeAtPayment=Pay;cards.PrizeAtSuccess=Roll;cards.RecordPayment+=Admit;
        Configure();network.Ticked+=Tick;scopes.Released+=Release;
    }
    private static bool Name(string? raw)=>!string.IsNullOrWhiteSpace(raw)&&raw!.Length<=180&&!raw.Any(char.IsControl);
    private static string Signature(string provider,CheckedCardReward d)=>CheckedRewardOrder.Hash("prize/source",provider,d.LocalId,d.Version,d.NativeCard,d.Threshold,d.RelicRarity,d.PreferUnobtained,d.Excluded);
    private static string Binding(string signature,string original)=>CheckedRewardOrder.Hash("paid-prize/physical",signature,original);
    private static Result<T> Fail<T>(CoreErrorCode code,string message)=>Result<T>.Failure(code,message);
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    internal ICheckedCardRewardApi Bind(SessionAccess owner)=>new Bound(this,owner);
    private sealed class Bound : ICheckedCardRewardApi
    {
        private readonly CheckedCardRewardService service;private readonly SessionAccess owner;
        internal Bound(CheckedCardRewardService service,SessionAccess owner){this.service=service;this.owner=owner;}
        public Result<Revision> Register(CheckedCardReward declaration)=>service.Register(owner,declaration,null);
        public Result<Revision> Update(CheckedCardReward declaration,Revision expected)=>service.Register(owner,declaration,expected);
        public Result<Unit> Withdraw(string localId,Revision expected)
        {
            var check=owner.CheckControl();if(!check.IsSuccess)return check;
            var key=(owner.Provider.Value,localId);
            if(!service.active.TryGetValue(key,out var rule))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"检定奖励来源不存在。");
            if(rule.Revision!=expected.Value)return Fail<Unit>(CoreErrorCode.StaleRevision,"检定奖励声明已更新。");
            if(!rule.Holders.Contains(owner))return Fail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有持有这份检定声明。");
            service.Drop(key,owner);return Ok();
        }
        public Result<IReadOnlyList<CheckedRewardReceipt>> ReadOwn(ScopeRef scope)
        {
            var check=owner.CheckRead(scope);if(!check.IsSuccess)return Result<IReadOnlyList<CheckedRewardReceipt>>.Failure(check.Error);
            if(scope.Kind!=ScopeKind.Adventure||!owner.HasLocalPlayer)return Fail<IReadOnlyList<CheckedRewardReceipt>>(CoreErrorCode.ScopeClosed,"本人原冒险未打开。");
            try
            {
                var rows=service.For(owner.LocalPlayer.Id).Select(x=>x.Receipt(service.issues.TryGetValue(x.Id,out var reason)?reason:null)).ToArray();
                return Result<IReadOnlyList<CheckedRewardReceipt>>.Success(rows);
            }
            catch(Exception){return Fail<IReadOnlyList<CheckedRewardReceipt>>(CoreErrorCode.NeedsReconciliation,"原检定收据暂不可读取。");}
        }
    }
    private Result<Revision> Register(SessionAccess owner,CheckedCardReward d,Revision? expected)
    {
        var check=owner.CheckControl();if(!check.IsSuccess)return Result<Revision>.Failure(check.Error);
        if(d==null||!Name(d.LocalId)||!Name(d.Version)||!Name(d.NativeCard)||d.Threshold<0||d.Threshold>100||
            d.RelicRarity<1||d.RelicRarity>4||d.Excluded.Count>128||d.Excluded.Any(x=>!Name(x)))return Fail<Revision>(CoreErrorCode.InvalidInput,"原卡、检定范围或遗物声明无效。");
        var key=(owner.Provider.Value,d.LocalId);active.TryGetValue(key,out var old);
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return Fail<Revision>(CoreErrorCode.StaleRevision,"原奖励修订不匹配。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return Fail<Revision>(CoreErrorCode.NotAuthorized,"本模块没有持有这份检定声明。");
        string signed=Signature(key.Item1,d);
        if(old!=null&&old.Signature!=signed&&!expected.HasValue)return Fail<Revision>(CoreErrorCode.Conflict,"同一提供者的原检定声明不同。");
        if(old!=null&&old.Signature!=signed)Keep(old);
        var rule=old?.Signature==signed?old:new Rule{Provider=key.Item1,Spec=d,Signature=signed,Revision=++revision};
        if(old!=null&&!ReferenceEquals(rule,old))rule.Holders.UnionWith(old.Holders);
        active[key]=rule;
        if(rule.Holders.Add(owner))owner.OnClose(()=>Drop(key,owner));
        return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void Keep(Rule rule){foreach(var battle in scopes.OfKind(ScopeKind.Battle))historical[(battle,rule.Signature)]=rule;}
    private void Drop((string,string) key,SessionAccess owner)
    {if(active.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0){Keep(rule);active.Remove(key);}}
    private string[] Pay(CombatCardService.PlayAttempt p)
    {
        if(!p.NativeAdventure||FightManager.Instance?.IsFake!=false)return Array.Empty<string>();
        var rows=active.Values.Where(r=>r.Spec.NativeCard==p.Definition&&r.Holders.Any(x=>x.IsActive)).OrderBy(r=>r.Signature,StringComparer.Ordinal).ToArray();
        if(rows.Length==0)return Array.Empty<string>();
        p.PrizeDeclared=true;
        frozen[(p.Battle.Scope,p.Play)]=rows;
        foreach(var r in rows)historical[(p.Battle.Scope,r.Signature)]=r;
        return rows.SelectMany(r=>new[]{r.Signature,Binding(r.Signature,p.Cost.InstanceId)}).ToArray();
    }
    private string[] Roll(CombatCardService.PlayAttempt p,int step)
    {
        if(!frozen.TryGetValue((p.Battle.Scope,p.Play),out var rows)||!p.NativeAdventure||!p.Paid||FightManager.Instance is not FightManager fight||fight.IsFake||
            FightPlayer.Instance?.Status==null||p.Battle.Owner.Id!=host.LocalPlayer.Id||RoleTable.Instance is not RoleTable role||role.Id!=host.LocalPlayer.Id||
            cards.Source is not NativeCombatCards native||native.OriginalPhysicalCard(p.Cost.InstanceId)?.scriptExecutor is not ScriptExecutor exec)return Array.Empty<string>();
        string save=saveIdentity(),actor=role.Id,authority=CurrentHost,profile=Singleton<GameRuntimeData>.Instance?.PlayerId??"";
        if(!CheckedRewardOrder.Digest(save)||!Name(actor)||!Name(authority)||!Name(profile))return Array.Empty<string>();
        var signed=new List<string>();
        foreach(var r in rows)
        {
            var ticket=new CheckedRewardOrder{Save=save,Actor=actor,Host=authority,Play=p.Play,Step=step,Rule=r.Signature};
            var id=ticket.Key();
            try
            {
                string path=CheckedRewardJournal.PathFor(root,actor,save,id);
                using var lease=CheckedRewardJournal.Lock(path);
                var doc=CheckedRewardJournal.Read(path,id,actor,save);
                if(doc==null)
                {
                    doc=new PersonalCheckedReward{Id=id,Save=save,Actor=actor,Host=authority,Play=p.Play,Rule=r.Signature,Step=step,Physical=p.Cost.InstanceId,Profile=profile};
                    CheckedRewardJournal.Save(root,doc);
                    int die=Aura.Core.Combat.Careers.CareerRuleService.RollFromSource(exec.CheckDice,null,exec).Value;
                    var draw=new CheckedRewardDraw{Roll=die,Pool=CheckedRewardOrder.Hash("unchecked")};
                    if(die>=r.Spec.Threshold)
                    {
                        var pool=Eligible(role,r.Spec.RelicRarity,r.Spec.Excluded,r.Spec.PreferUnobtained);
                        draw.Count=pool.Length;draw.Pool=CheckedRewardOrder.Hash(pool.Select(x=>x["Id"]).ToArray());
                        if(pool.Length>0)
                        {
                            var selected=pool[UnityEngine.Random.Range(0,pool.Length)];
                            draw.Relic=selected["Id"];draw.Asset=Guid.NewGuid().ToString("N");draw.Source=RowSignature(selected);draw.Release=publishedSource(DataType.Relic,draw.Relic);
                        }
                    }
                    doc.Draw=draw;doc.Resolved=doc.Outcome();doc.State="Checked";CheckedRewardJournal.Save(root,doc);
                }
                if(doc.Draw==null||doc.Profile!=profile||doc.Physical!=p.Cost.InstanceId||doc.Resolved!=doc.Outcome())throw new InvalidDataException("原骰已进入，等待本人的原结果。");
                battleOwners[id]=(p.Battle.Scope,fight,FightPlayer.Instance.Status);signed.Add(doc.Resolved);
            }
            catch(Exception error){Issue(id,error);}
        }
        return signed.ToArray();
    }
    private static string RowSignature(IDictionary<string,string> row)=>CheckedRewardOrder.Hash(row.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(x=>new[]{x.Key,x.Value}).ToArray());
    private static bool Visible(string id,IReadOnlyList<string> exclusions)=>Name(id)&&!id.StartsWith("*",StringComparison.Ordinal)&&!id.Contains("_*")&&!exclusions.Contains(id);
    private static Dictionary<string,string>[] Eligible(RoleTable role,int rarity,IReadOnlyList<string> excluded,bool prefer)
    {
        var game=Singleton<GameConfigManager>.Instance;var person=Singleton<GameRuntimeData>.Instance;
        if(game==null||person==null)throw new InvalidDataException("本人解锁或卡包原件尚不可读。");
        var rows=game.CardPackCheck(game.GetTable(DataType.Relic).Getlines()).Where(r=>r.TryGetValue("Id",out var id)&&Visible(id,excluded)&&r.TryGetValue("Rarity",out var rank)&&
            int.TryParse(rank,out int value)&&value==rarity&&!person.IsLocked(id)).GroupBy(r=>r["Id"],StringComparer.Ordinal).Select(g=>g.First()).OrderBy(r=>r["Id"],StringComparer.Ordinal).ToArray();
        var fresh=prefer?rows.Where(r=>!role.relicGets.ContainsKey(r["Id"])).ToArray():Array.Empty<Dictionary<string,string>>();
        return fresh.Length>0?fresh:rows;
    }
    private void Admit(ScopeRef battle,PublicCardPlay p)
    {
        if(!Authority||!p.NativeAdventure||FightManager.Instance?.IsFake!=false||!scopes.IsLive(battle)||p.CheckedStep<1||!p.SuccessfulEffectSteps.Contains(p.CheckedStep))return;
        var save=WalletNative.CurrentSave();string identity=saveIdentity();if(save==null||!CheckedRewardOrder.Digest(identity))return;
        foreach(var rule in active.Values.Concat(historical.Where(x=>x.Key.Item1.Equals(battle)).Select(x=>x.Value)).Where(r=>r.Spec.NativeCard==p.Definition&&p.WalletSources.Contains(r.Signature)).GroupBy(r=>r.Signature).Select(g=>g.First()))
            {
                var o=new CheckedRewardOrder{Save=identity,Host=host.LocalPlayer.Id,Actor=p.Player.Id,Play=p.PlayId,Step=p.CheckedStep,Card=p.Definition,Rule=rule.Signature,
                    Threshold=rule.Spec.Threshold,Rarity=rule.Spec.RelicRarity,Excluded=rule.Spec.Excluded.ToArray(),OwnerProof=string.Join(",",p.CheckedOutcomes),Original=string.Join(",",p.WalletSources)};
                o.Id=o.Key();
                if(!save.GameVars.ContainsKey(o.Reservation))pending[o.Id]=o;
            }
        SealPending(save);
    }
    private void SealPending(SaveInfo save)
    {
        foreach(var o in pending.Values.Where(x=>x.Save==saveIdentity()&&x.Host==host.LocalPlayer.Id).ToArray())
            try{Write(save,o);pending.Remove(o.Id);}catch(Exception e){Issue(o.Id,e);}
    }
    private void Issue(string id,Exception e)
    {string reason=e.GetBaseException().Message;if(!issues.TryGetValue(id,out var old)||old!=reason)Diag.For(log, "prize.unsettled")?.Write(("operation", id), ("reason", reason));issues[id]=reason;}
    private void Release(ScopeRef scope)
    {
        foreach(var k in frozen.Keys.Where(x=>x.Item1.Equals(scope)).ToArray())frozen.Remove(k);
        foreach(var k in historical.Keys.Where(x=>x.Item1.Equals(scope)).ToArray())historical.Remove(k);
        foreach(var k in battleOwners.Where(x=>x.Value.Scope.Equals(scope)).Select(x=>x.Key).ToArray())battleOwners.Remove(k);
        if(scope.Kind==ScopeKind.Adventure){Unwatch();remote.Clear();issues.Clear();outgoing.Clear();}
    }
    public void Dispose()
    {
        network.Ticked-=Tick;scopes.Released-=Release;cards.RecordPayment-=Admit;cards.PrizeAtPayment=null;cards.PrizeAtSuccess=null;
        Unwatch();projection?.Dispose();hooks?.UnpatchAll(PatchName);if(ReferenceEquals(current,this))current=null;host.Close();
    }
}
