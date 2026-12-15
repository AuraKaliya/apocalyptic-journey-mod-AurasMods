using System;
using System.Collections.Generic;
using System.Reflection;

namespace Aura.Core.Workshop;

/// <summary>ResourceLoader exposes registration but no single-key unregister. Own one exact
/// normalized host entry. Never erase a later registration, even one spelling the same path.</summary>
internal sealed class WorkshopImageRedirect : IDisposable
{
    private readonly IDictionary<string,string> paths;
    private readonly string address;
    private readonly string installed;
    private bool closed;

    internal WorkshopImageRedirect(string address, string file)
    {
        paths = typeof(ResourceLoader).GetField("redirectedPaths", BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetValue(null) as IDictionary<string,string> ??
            throw new InvalidOperationException("当前游戏不支持按卡图释放资源。");
        this.address = address.Replace('\\', '/').TrimEnd('/');
        if (paths.ContainsKey(this.address)) throw new InvalidOperationException("卡图地址已由其他来源占用。");
        string raw = "Raw:" + file.Replace('\\', '/').TrimEnd('/');
        ResourceLoader.RedirectPath(this.address, raw);
        if (!paths.TryGetValue(this.address, out var registered) || registered != raw)
            throw new InvalidOperationException("游戏未接受卡图地址。");
        installed = registered;
    }

    internal bool Current => !closed && paths.TryGetValue(address, out string? value) && ReferenceEquals(value, installed);

    public void Dispose()
    {
        if (Current) paths.Remove(address);
        closed = true;
    }
}
