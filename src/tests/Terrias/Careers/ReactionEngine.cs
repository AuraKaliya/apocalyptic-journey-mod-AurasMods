using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Terrias;

namespace Aura.Careers.Tests;

// The same Core code used by career hits reads the registered JSON. Only the package store
// is replaced. Read from the repository so rebuilding dist is unnecessary for this check.
internal sealed class ReactionEngine : IResourceApi, IDisposable
{
    private const string PathInPackage="Resources/Companions/spirit-reactions.json";
    private readonly byte[] source;
    private readonly PublishedResource release;
    private readonly CompanionProjectionService service;
    private readonly SessionAccess session;
    internal ScopeRef Battle {get;}
    internal PublishedResourceRef Program=>release.Identity;

    internal ReactionEngine(string isolated,string repo)
    {
        source=File.ReadAllBytes(Path.Combine(repo,"src/resource/Terrias",PathInPackage));
        var assembly=typeof(TerriasModule).Assembly;
        var digest=assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a=>a.Key=="Aura.Resource.Sha256/"+PathInPackage).Value!;
        using var sha=SHA256.Create();
        string actual=BitConverter.ToString(sha.ComputeHash(source)).Replace("-","").ToLowerInvariant();
        if(actual!=digest)throw new InvalidDataException($"Reaction resource differs from Terrias metadata {actual} / {digest}");
        var scopes=new ScopeCatalog("career-elements",1,Console.WriteLine);
        var parent=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"run");
        Battle=scopes.Open(ScopeKind.Battle,parent,OwnerRef.System,"fight");
        session=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        var resource=new ResourceDescriptor("Companion.SpiritReactions",ResourceKind.Text,new Version(1,0,0),
            PathInPackage,digest,ResourceSyncPolicy.SyncFromHost);
        var id=new PublishedResourceRef(new ResourceId(session.Provider,resource.LocalId),resource.Version,digest);
        release=new PublishedResource(id,resource,source.Length,assembly.GetName().Version!);
        service=new CompanionProjectionService(scopes,new OperationCoordinator(isolated,Console.WriteLine),
            _=>throw new NotSupportedException()){EquipmentResources=_=>this};
    }
    internal int Resolve(ICareerAuthorityTurn turn,PublishedResourceRef resource,CombatUnitRef target,string incoming,
        int damage,bool wholeSide,string step,Action<CombatUnitRef,string,bool,string> reacted)=>
        service.ResolveElement(turn,session,resource,target,incoming,damage,wholeSide,step,reacted);

    public Result<PublishedResource> ResolveResource(PublishedResourceRef reference,ScopeRef scope)
    {
        if(!reference.Equals(release.Identity)||!scope.Equals(session.Runtime))throw new InvalidOperationException("Unexpected resource or scope");
        return Result<PublishedResource>.Success(release);
    }
    public Result<byte[]> ReadPublished(PublishedResourceRef reference,ScopeRef scope)
    {ResolveResource(reference,scope);return Result<byte[]>.Success(source);}
    public Result<CatalogHandle> RegisterResource(ResourceDescriptor descriptor)=>throw new NotSupportedException();
    public Result<CatalogHandle> UpdateResource(CatalogHandle handle,Revision expected,ResourceDescriptor descriptor)=>throw new NotSupportedException();
    public Result<Unit> Unregister(CatalogHandle handle,Revision expected)=>throw new NotSupportedException();
    public Result<PublishedResource> ResolveResource(ResourceId id,ScopeRef scope)=>throw new NotSupportedException();
    public Result<PublishedResourceManifest> GetCandidates(ResourceTarget target,ScopeRef scope)=>throw new NotSupportedException();
    public Result<PublishedResourceManifest> GetCreativeResources(ResourceKind kind,ScopeRef scope)=>throw new NotSupportedException();
    public Result<PublishedResourceManifest> GetActiveResources(ScopeRef scope)=>throw new NotSupportedException();
    public Result<PublishedResourceManifest> GetPublishedManifest(ScopeRef scope)=>throw new NotSupportedException();
    public void Dispose()=>service.Close();
}

internal sealed class FieldTurn : ICareerAuthorityTurn,ICareerElementTurn,IBoundedShieldClaimTurn,ICareerProgressionSource
{
    private readonly ReactionEngine engine;
    private readonly Dictionary<string,int> state=new();
    private readonly Dictionary<(string,string),int> buffs=new();
    internal CombatUnitRef Self {get;}
    internal CombatUnitRef First {get;}
    internal CombatUnitRef Other {get;}
    internal readonly List<(string Target,int Amount,string Kind)> DamageLog=new();
    internal readonly List<(string Target,string Effect,bool Lunar)> Reactions=new();
    internal readonly List<(string Target,int Percent,int Seconds,int Limit)> Crystals=new();
    internal readonly List<(CareerOwnerBenefit Benefit,int Amount,string Step)> Benefits=new();
    internal readonly List<string> Signals=new();
    internal int Rank;
    internal string Interference="geo";
    internal bool TwoTargets=true;
    internal bool FirstDead;
    internal FieldTurn(ReactionEngine engine)
    {
        this.engine=engine;
        Self=new CombatUnitRef(engine.Battle,"self",1);
        First=new CombatUnitRef(engine.Battle,"first",2);
        Other=new CombatUnitRef(engine.Battle,"other",3);
    }
    internal int Hit(string input,int value=11,bool wholeSide=false,CombatUnitRef? victim=null)=>
        Element(engine.Program,victim??First,input,value,wholeSide,"hit",(unit,effect,moon,_)=>Reactions.Add((unit.InstanceId,effect,moon)));
    internal void Domain()=>Field=new BattleFieldSnapshot(Turn.Row+"moon_domain","source",1,1);
    internal int Stacks(CombatUnitRef who,string id)=>buffs.GetValueOrDefault((who.InstanceId,id));
    public int ProjectedMaximumHealth {get;set;}=200;
    public int Magic=>9;
    public int Element(PublishedResourceRef program,CombatUnitRef target,string incoming,int damage,bool wholeSide,string step,
        Action<CombatUnitRef,string,bool,string> reacted)=>engine.Resolve(this,program,target,incoming,damage,wholeSide,step,reacted);
    public CareerAuthorityMoment Moment {get;set;}=CareerAuthorityMoment.FieldSource;
    public string Definition {get;set;}="";
    public string Action=>"original";
    public bool OriginalHandCondition=>false;
    public bool HasCareer {get;set;}=true;
    public BattleFieldSnapshot Field {get;private set;}=new("","",0,0);
    public CombatUnitSnapshot Actor=>Read(Self);
    public IReadOnlyList<CombatUnitSnapshot> Enemies()=>TwoTargets?new[]{Read(First),Read(Other)}:new[]{Read(First)};
    public CombatUnitSnapshot Read(CombatUnitRef unit)
    {
        bool actor=unit.InstanceId==Self.InstanceId;
        int hp=actor?200:2000;
        bool dead=unit.InstanceId==First.InstanceId&&FirstDead;
        return new CombatUnitSnapshot(unit,unit.InstanceId,null,actor?CombatTeam.Players:CombatTeam.Enemies,
            dead?0:hp,hp,actor?17:0,dead,buffs.Where(pair=>pair.Key.Item1==unit.InstanceId&&pair.Value>0)
                .Select(pair=>new BuffSnapshot(pair.Key.Item2,pair.Value,System.Array.Empty<BuffShare>())));
    }
    public void Damage(CombatUnitRef target,int amount,string type)=>DamageLog.Add((target.InstanceId,amount,type));
    public void AddBuff(CombatUnitRef target,string buff,int amount)=>buffs[(target.InstanceId,buff)]=Stacks(target,buff)+amount;
    public void RemoveBuff(CombatUnitRef target,string buff,int amount,bool all=false)=>
        buffs[(target.InstanceId,buff)]=all?0:Math.Max(0,Stacks(target,buff)-amount);
    public int State(string name)=>state.GetValueOrDefault(name);
    public int OwnerStatus(string id)=>Stacks(Self,id);
    public void SetState(string name,int value)=>state[name]=value;
    public string Pick(string name,IReadOnlyList<string> options)=>name=="Gravity.Interference"?options.Single(s=>s==Interference):options.First();
    public void GiveOwner(CareerOwnerBenefit benefit,int amount,string step)
    {
        if(Benefits.Any(b=>b.Step==step))throw new InvalidOperationException("Duplicate benefit step "+step);
        Benefits.Add((benefit,amount,step));
        if(benefit==CareerOwnerBenefit.AdventureHealth)ProjectedMaximumHealth+=amount;
    }
    public void OpenShieldClaim(CombatUnitRef target,int maximumHealthPercent,int seconds,string step)=>throw new NotSupportedException();
    public void OpenShieldClaim(CombatUnitRef target,int maximumHealthPercent,int seconds,string step,int pendingLimit)=>
        Crystals.Add((target.InstanceId,maximumHealthPercent,seconds,pendingLimit));
    public Result<CareerRankSnapshot> ReadRank(string track)=>Result<CareerRankSnapshot>.Success(
        new CareerRankSnapshot(track,"columbina","Terrias_columbina_columbina",new OwnerRef(OwnerKind.Player,"holder"),Rank,6));
    public Result<Unit> PublishRankSignal(string track,string signal,string step)
    {Signals.Add(signal);return Result<Unit>.Success(Unit.Value);}
}
