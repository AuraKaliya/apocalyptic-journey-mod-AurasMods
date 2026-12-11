using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using System.Linq;
using Aura.Core.Api.Capabilities;
using Aura.Core.Hosting.Modules;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class CombatCardService
{
    private sealed class Watcher
    {
        internal readonly SessionAccess Access;
        internal readonly CardWatch Request;
        internal readonly CardSignalKind Kind;
        internal ReleaseAction Token=null!;
        internal Watcher(SessionAccess access,CardWatch request,CardSignalKind kind)
        {Access=access; Request=request; Kind=kind;}
    }

    private readonly List<Watcher> watchers=new();
    private readonly Dictionary<ScopeRef,Dictionary<string,(CardZone zone,string definition)>> observed=new();
    private long observationSequence;
    private readonly Dictionary<ScopeRef,long> observedRevision=new();

    private void Stop(Watcher watcher)
    {
        lock(watchers)
        {
            watchers.Remove(watcher);
            watcher.Access.RemoveCleanup(watcher.Token.Dispose);
            if(!Listening(watcher.Request.Battle,CardSignalKind.ZoneChanged))
            { observed.Remove(watcher.Request.Battle); observedRevision.Remove(watcher.Request.Battle); }
        }
    }

    private void StopObserving(ScopeRef scope)
    {
        Watcher[] closing;
        lock(watchers)closing=watchers.Where(w=>w.Request.Battle.Equals(scope)).ToArray();
        foreach(var w in closing)w.Token.Dispose();
    }

    internal bool HasCardWatchers { get { lock(watchers)return watchers.Count!=0; } }
    internal void PublishScript(CardSignalKind kind,ScopeRef scope,string? id,string definition,string? play) =>
        Publish(new CardSignal(kind,scope,Player,++observationSequence,id,definition,play));

    internal bool Listening(ScopeRef scope,CardSignalKind kind)
    {
        lock(watchers)foreach(var w in watchers)if(w.Kind==kind && w.Request.Battle.Equals(scope))return true;
        return false;
    }

    private sealed partial class Bound
    {
        public Result<IDisposable> Observe(CardWatch request,CardSignalKind kind)
        {
            var write=access.CheckControl();
            if(!write.IsSuccess)return Result<IDisposable>.Failure(write.Error);
            var context=world.Context(access,request.Battle,request.Owner);
            if(!context.IsSuccess)return Result<IDisposable>.Failure(context.Error);
            if(request.Receive==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少观察回调。");
            lock(world.watchers)
            {
                var previous=world.watchers.FirstOrDefault(w=>w.Access==access && w.Kind==kind &&
                    w.Request.Battle.Equals(request.Battle) && w.Request.Receive==request.Receive);
                if(previous!=null)return Result<IDisposable>.Success(previous.Token);
                if(kind==CardSignalKind.ZoneChanged && !world.observed.ContainsKey(request.Battle))
                {
                    var first=world.Query(access,request.Battle,request.Owner,(_,board)=>Result<Dictionary<string,(CardZone,string)>>.Success(Positions(board)));
                    if(!first.IsSuccess)return Result<IDisposable>.Failure(first.Error);
                    world.observed[request.Battle]=first.Value;
                }
                var watcher=new Watcher(access,request,kind);
                watcher.Token=new ReleaseAction(()=>world.Stop(watcher));
                world.watchers.Add(watcher);
                access.OnClose(watcher.Token.Dispose);
                return Result<IDisposable>.Success(watcher.Token);
            }
        }
    }

    private void Publish(CardSignal signal)
    {
        if(Source is NativeCombatCards nativeHost && !nativeHost.IsLocalBattle(signal.Owner))return;
        Watcher[] listeners;
        lock(watchers)listeners=watchers.Where(w=>w.Kind==signal.Kind && w.Request.Battle.Equals(signal.Battle) &&
            w.Request.Owner.Equals(signal.Owner)).ToArray();
        foreach(var w in listeners)
        {
            lock(watchers)if(!watchers.Contains(w))continue;
            if(!w.Access.CheckRead(signal.Battle).IsSuccess || !w.Access.LocalPlayer.Equals(signal.Owner))continue;
            try { using(ExecutionGuard.Restrict(w.Access))w.Request.Receive(signal); }
            catch(Exception ex){w.Access.ReportCapability("Core/Trigger/Cards."+signal.Kind,1,ex);}
        }
    }

    private static Dictionary<string,(CardZone zone,string definition)> Positions(CardBoard board) =>
        board.Cards.Concat(board.BetweenZones).ToDictionary(c=>c.Id,c=>(c.Zone,c.Definition),StringComparer.Ordinal);

    private void SampleZones(ScopeRef scope)
    {
        lock(watchers)if(!observed.ContainsKey(scope))return;
        if(!battles.TryGetValue(scope,out var battle))return;
        if(Source is NativeCombatCards nativeHost && (!scope.Equals(Current) || !nativeHost.IsLocalBattle(battle.Owner)))return;
        try { ObserveZones(battle,Read(battle)); }
        catch(Exception ex){host.ReportCapability("Core/Trigger/Cards.ZoneChanged",1,ex);}
    }

    private void ObserveZones(Battle battle,CardBoard board)
    {
        Dictionary<string,(CardZone zone,string definition)> before,after;
        lock(watchers)
        {
            if(!observed.TryGetValue(battle.Scope,out before!))return;
            if(observedRevision.TryGetValue(battle.Scope,out var revision) && revision==battle.Revision)return;
            after=Positions(board);
            observed[battle.Scope]=after;
            observedRevision[battle.Scope]=battle.Revision;
        }
        foreach(var id in before.Keys.Union(after.Keys,StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal))
        {
            var had=before.TryGetValue(id,out var old);
            var has=after.TryGetValue(id,out var current);
            if(had && has && old.zone==current.zone)continue;
            Publish(new CardSignal(CardSignalKind.ZoneChanged,battle.Scope,battle.Owner,++observationSequence,
                id,has?current.definition:old.definition,previous:had?old.zone:null,current:has?current.zone:null));
        }
    }

    internal void ObservePayment(PlayAttempt attempt,CardSignalKind kind)
    {
        if(!Listening(attempt.Battle.Scope,kind))return;
        Publish(new CardSignal(kind,attempt.Battle.Scope,attempt.Battle.Owner,++observationSequence,
            attempt.Cost.InstanceId,attempt.Definition,attempt.Play,attempt.Debit));
    }
}

internal sealed partial class NativeCombatCards
{
    private void ObserveScript(CardItem? item,string? script)
    {
        if(item==null || item.dataConfig==null || !world.HasCardWatchers)return;
        CardSignalKind kind;
        switch(script)
        {
            case "DrawScript":kind=CardSignalKind.DrawScriptInvoked;break;
            case "UseScript":kind=CardSignalKind.UseScriptInvoked;break;
            case "DropScript":kind=CardSignalKind.DropScriptInvoked;break;
            default:return;
        }
        if(world.Current is not ScopeRef scope || !world.Listening(scope,kind))return;
        var data=item.dataConfig;
        var play=Active(item)?.Play;
        bindings.TryGetValue(item.gameObject,out var id);
        if(id!=null && (!known.TryGetValue(id,out var original) || !ReferenceEquals(original,data)))id=null;
        if(id==null && play==null && !creating.Contains(data) && !FightUI.cardItemList.Contains(item) && !FightUI.WaitCard.Contains(item))return;
        world.PublishScript(kind,scope,id??play?.Cost.InstanceId,Definition(data),play?.Play);
    }
}
