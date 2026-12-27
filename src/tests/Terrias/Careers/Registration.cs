using System;
using System.Collections.Generic;
using System.Reflection;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Terrias;

namespace Aura.Careers.Tests;

// Capture the callbacks and payment declarations actually supplied to Core. No product DLL is rewritten.
// Only this adapter knows the internal module entry names. No test looks up a private calculation.
internal sealed class Registration : ICoreSession, IContentApi, ICareerRuleApi, ICareerReactionApi,
    ICareerWorldApi, ICareerRoundEndBuffApi, ICardWalletRewardApi, ICareerProgressionApi
{
    public ProviderId Provider {get;}=new("Terrias");
    public ModuleId Module {get;}=new("Runtime");
    internal CareerRule Rule {get;private set;}=null!;
    internal Action<ICareerTurn> Handle {get;private set;}=null!;
    internal Action<ICareerAuthorityTurn> Authority {get;private set;}=null!;
    internal CareerRankTrack Track {get;private set;}=null!;
    internal readonly Dictionary<string,CareerReaction> Reactions=new();
    internal readonly Dictionary<string,Action<ICareerNextTurnBuff>> Next=new();
    private const string NoHud="Headless career fixture ends at the HUD boundary.";
    private static Result<Revision> Registered=>Result<Revision>.Success(new Revision(1));
    private readonly object[] extensions=Array.Empty<object>();
    internal Registration(Aura.Core.Api.Combat.ITacticalKnowledgeApi knowledge,Aura.Core.Api.Simulation.ICardForecastApi forecasts)
    {
        extensions=new object[]{knowledge,forecasts};
        Load("TacticalNotes");
        Load("BattleForecasts");
    }

    internal Registration(string role)
    {
        Load(role);
        if(Handle==null)throw new InvalidOperationException("Missing career callback "+role);
        if(role=="ColumbinaMoon")
        {
            if(Authority==null)throw new InvalidOperationException("Missing field callback");
            Load("MoonConstellations");
        }
    }

    private void Load(string name)
    {
        var type=typeof(TerriasModule).Assembly.GetType(name.Contains('.')?"Terrias."+name:"Terrias.Roles."+name,true)!;
        var entry=type.GetMethod("Register",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)
            ??throw new MissingMethodException(type.FullName,"Register");
        if(entry.GetParameters().Length==1)
        {
            var publish=(Func<ICoreSession,Result<Unit>>)entry.CreateDelegate(typeof(Func<ICoreSession,Result<Unit>>));
            var receipt=publish(this);
            if(!receipt.IsSuccess)throw new InvalidOperationException(name+" "+receipt.Error.Message);
            return;
        }
        var register=(Func<ICoreSession,ScopeRef,Result<Unit>>)entry.CreateDelegate(typeof(Func<ICoreSession,ScopeRef,Result<Unit>>));
        var result=register(this,new ScopeRef(ScopeKind.Runtime,"careers",1,OwnerRef.System));
        if(!result.IsSuccess&&(name!="ColumbinaMoon"||result.Error.Message!=NoHud))
            throw new InvalidOperationException(name+" "+result.Error.Message);
    }

    public Result<T> GetService<T>() where T:class
    {
        if(this is T service)return Result<T>.Success(service);
        foreach(var extension in extensions)if(extension is T implementation)return Result<T>.Success(implementation);
        if(typeof(T)==typeof(ICareerBoardApi))return Result<T>.Failure(CoreErrorCode.SourceUnavailable,NoHud);
        throw new NotSupportedException(typeof(T).FullName);
    }
    public Result<Revision> Register(CareerRule rule,Action<ICareerTurn> callback)
    {Rule=rule;Handle=callback;return Registered;}
    public Result<Revision> Register(CareerReaction reaction)
    {Reactions.Add(reaction.LocalId,reaction);return Registered;}
    public Result<Revision> RegisterAuthorityRules(string career,string version,string afterActionBuff,string originalCard,
        Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses)
    {Authority=handler;return Registered;}
    public Result<Revision> RegisterTrack(CareerRankTrack track){Track=track;return Registered;}
    public Result<Revision> RegisterNextTurnBuff(string career,string buff,string version,Action<ICareerNextTurnBuff> next)
    {Next.Add(buff,next);return Registered;}
    public Result<CatalogHandle> RegisterContent(ContentDefinition definition)=>Result<CatalogHandle>.Success(
        new CatalogHandle(Guid.NewGuid(),Provider,CatalogDeclarationKind.Definition,definition.LocalId,new Revision(1)));
    public Result<Revision> RegisterEquipmentEffects(string career,string version,IReadOnlyList<string> items,
        Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs)=>Registered;
    public Result<Revision> Register(CardWalletRewardDefinition definition)=>Registered;
    public Result<Revision> RegisterField(CareerFieldDefinition definition)=>Registered;
    public Result<Revision> RegisterRoundEndBuff(string career,string buff,string version,IReadOnlyList<string> grants)=>Registered;

    public Result<ScopeRef> GetScope(ScopeKind kind,ScopeRef? parent,OwnerRef owner)=>throw new NotSupportedException();
    public Result<CatalogHandle> UpdateContent(CatalogHandle handle,Revision expected,ContentDefinition definition)=>throw new NotSupportedException();
    public Result<CatalogHandle> SetCardTable(CardTableOverride declaration,Revision? expectedCatalog=null)=>throw new NotSupportedException();
    public Result<CatalogHandle> UpdateCardOverride(CatalogHandle handle,Revision expected,CardTableOverride replacement)=>throw new NotSupportedException();
    public Result<Unit> Unregister(CatalogHandle handle,Revision expected)=>throw new NotSupportedException();
    public Result<ContentSnapshot> ResolveContent(DefinitionId id,ScopeRef scope,string? locale=null)=>throw new NotSupportedException();
    public Result<ContentSnapshot> ResolveNative(ContentKind kind,string nativeId,ScopeRef scope,string? locale=null)=>throw new NotSupportedException();
    public Result<ContentList> GetCardTable(ContentQuery query)=>throw new NotSupportedException();
    public Result<ContentList> ListContributions(ContentQuery query)=>throw new NotSupportedException();
    public Result<IDisposable> Observe(ContentQuery query,Action<ContentList> onChange)=>throw new NotSupportedException();
    public Result<Revision> Update(CareerRule rule,Revision expected,Action<ICareerTurn> handler)=>throw new NotSupportedException();
    public Result<Revision> Update(CareerReaction rule,Revision expected)=>throw new NotSupportedException();
    public Result<Revision> Update(CardWalletRewardDefinition definition,Revision expected)=>throw new NotSupportedException();
    public Result<Unit> Withdraw(string id,Revision expected)=>throw new NotSupportedException();
    public Result<IReadOnlyList<CardWalletReceipt>> ReadOwn(ScopeRef adventure)=>throw new NotSupportedException();
    public Result<Revision> UpdateEquipmentEffects(string career,string version,IReadOnlyList<string> items,Revision expected,
        Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs)=>throw new NotSupportedException();
    public Result<Unit> WithdrawEquipmentEffects(string career,Revision expected)=>throw new NotSupportedException();
    public Result<Revision> UpdateField(CareerFieldDefinition definition,Revision expected)=>throw new NotSupportedException();
    public Result<Unit> WithdrawField(string field,Revision expected)=>throw new NotSupportedException();
    public Result<BattleFieldSnapshot> ReadField(ScopeRef battle)=>throw new NotSupportedException();
    public Result<IDisposable> ObserveField(ScopeRef battle,Action<BattleFieldSnapshot> changed)=>throw new NotSupportedException();
    public Result<Revision> UpdateNextTurnBuff(string career,string buff,string version,Revision expected,Action<ICareerNextTurnBuff> next)=>throw new NotSupportedException();
    public Result<Revision> UpdateRoundEndBuff(string career,string buff,string version,Revision expected,IReadOnlyList<string> grants)=>throw new NotSupportedException();
    public Result<Unit> WithdrawNextTurnBuff(string buff,Revision expected)=>throw new NotSupportedException();
    public Result<Revision> UpdateAuthorityRules(string career,string version,string afterActionBuff,string originalCard,Revision expected,
        Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses)=>throw new NotSupportedException();
    public Result<Unit> WithdrawAuthorityRules(string career,Revision expected)=>throw new NotSupportedException();
    public Result<IReadOnlyList<CareerShieldClaim>> GetShieldClaims(ScopeRef battle)=>throw new NotSupportedException();
    public Result<Unit> ClaimShield(ScopeRef battle,string originalId)=>throw new NotSupportedException();
    public Result<Revision> UpdateTrack(CareerRankTrack track,Revision expected)=>throw new NotSupportedException();
    public Result<Unit> WithdrawTrack(string id,Revision expected)=>throw new NotSupportedException();
    public Result<CareerRankSnapshot> GetOwnTrack(ScopeRef battle,string provider,string id)=>throw new NotSupportedException();
    public Result<CareerRankReceipt> GetOwnAdvance(ScopeRef adventure,string provider,string id,string play,int step)=>throw new NotSupportedException();
}
