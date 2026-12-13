using System;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Presentation.Media;

// One resident model per local preparation UI. Selecting a static skin does not evict it.
internal sealed class PortraitCache<T> : IDisposable where T : class, IDisposable
{
    private (int Target, ScopeRef Scope, string Player, MediaService.PortraitRule Rule, long Resources) key;
    internal T? Value { get; private set; }

    internal T Acquire(int target, ScopeRef scope, string player, MediaService.PortraitRule rule,
        long resources, Func<T> create)
    {
        var requested = (target, scope, player, rule, resources);
        if (Value != null && key.Equals(requested)) return Value;
        Dispose();
        Value = create();
        key = requested;
        return Value;
    }

    internal void Invalidate(MediaService media, string player)
    {
        if (Value == null) return;
        var spec = key.Rule.Spec;
        if (key.Player != player || key.Resources != media.SceneryResourceRevision ||
            media.PortraitFor(spec.Career, spec.Skin) != key.Rule) Dispose();
    }

    internal void CloseScope(ScopeRef scope)
    {
        if (Value != null && key.Scope.Equals(scope)) Dispose();
    }

    public void Dispose()
    {
        var previous = Value;
        Value = null;
        key = default;
        previous?.Dispose();
    }
}

internal readonly struct PortraitClock
{
    private readonly double started;
    private readonly float duration;

    internal PortraitClock(double started, float duration)
    {
        this.started = started;
        this.duration = duration;
    }

    // The model sleeps offscreen. Its phase is still measured from the original load.
    internal float Sample(double now) => (float)(Math.Max(0, now - started) % duration);
}
