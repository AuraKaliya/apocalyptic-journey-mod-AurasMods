using System;
using Terrias.Dll.Infrastructure;

namespace Terrias.Dll.Mechanics;

public static class MasqueradeBuffCatalog
{
    // Ordinary combat states are classified from their definitions, not a fixed
    // list which omitted native Extraordinary and Impregnable in the first version.
    public static bool CanRecord(string id, string type) => !string.IsNullOrWhiteSpace(id)
        && id != MasqueradeIds.RecordBuff
        && (type == "正面" || type == "负面");
}
