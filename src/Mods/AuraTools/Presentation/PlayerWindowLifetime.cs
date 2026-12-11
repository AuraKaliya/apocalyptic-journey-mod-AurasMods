using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace AuraTools.Presentation;

/// <summary>A personal window belongs to both its original host scope and the profile that opened it.</summary>
internal sealed class PlayerWindowLifetime : IDisposable
{
    private readonly IScopeLifecycle scopes;
    private readonly string id;
    private IDisposable? subscription;
    private ScopeRef? interaction;
    internal PlayerWindowLifetime(IScopeLifecycle scopes,string id){this.scopes=scopes;this.id=id;}
    internal Result<Unit> Observe(Action expired)
    {
        var watch=scopes.Observe(change=>
        {
            if(change.Kind!=ScopeChangeKind.Closed||!interaction.HasValue||!change.Scope.Equals(interaction.Value))return;
            interaction=null;
            expired();
        });
        if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
        subscription=watch.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    internal Result<Unit> Open(ScopeRef parent)
    {
        if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        var opened=scopes.OpenInteraction(parent,scopes.LocalPlayer,id);
        if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
        interaction=opened.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    internal void Close()
    {
        var old=interaction;
        interaction=null;
        if(old.HasValue)scopes.CloseInteraction(old.Value);
    }
    public void Dispose(){subscription?.Dispose();subscription=null;Close();}
}
