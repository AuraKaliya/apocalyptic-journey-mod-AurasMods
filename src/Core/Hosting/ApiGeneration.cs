using System;

namespace Aura.Core.Hosting;

// Entry and Core share this source without referencing each other's assemblies.
internal static class ApiGeneration
{
    internal static readonly Version Minimum = new(0, 1, 224, 0);
}
