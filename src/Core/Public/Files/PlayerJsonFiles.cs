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

public interface IPlayerJsonFiles
{
    /// <summary>Read one UTF-8 JSON object, up to 2 MiB. Dispose to cancel. The result belongs to the original player and scope.</summary>
    Result<IDisposable> ChooseJson(ScopeRef scope, Action<Result<SelectedJsonFile>> completed);
}
