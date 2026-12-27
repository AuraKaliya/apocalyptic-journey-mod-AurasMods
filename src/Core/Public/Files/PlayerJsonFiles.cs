using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.State;

/// <summary>The player explicitly chose a local JSON document. The display name contains no directory.</summary>
public sealed class SelectedJsonFile
{
    public string Name { get; }
    public string Json { get; }
    internal SelectedJsonFile(string name, string json) { Name = name; Json = json; }
}

/// <summary>Recognition of explicit cancellation independent of the native dialog language.</summary>
public static class FileSelection
{
    private const string Cancelled = "selection.cancelled";
    public static bool IsCancelled(CoreError error) =>
        error.Code == CoreErrorCode.SourceUnavailable && error.FieldPath == Cancelled;

    internal static CoreError NoSelection(string? error) => error == null
        ? new CoreError(CoreErrorCode.SourceUnavailable, "已取消选择。", Cancelled, null, null)
        : new CoreError(CoreErrorCode.SourceUnavailable, error);
}

public interface IPlayerJsonFiles
{
    /// <summary>Read one UTF-8 JSON object, up to 2 MiB. Dispose to cancel. The result belongs to the original player and scope.</summary>
    Result<IDisposable> ChooseJson(ScopeRef scope, Action<Result<SelectedJsonFile>> completed);
}
