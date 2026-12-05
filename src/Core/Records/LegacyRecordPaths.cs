using Aura.Foundation.Storage;
namespace Aura.Core.Records;

internal static class LegacyRecordPaths
{
    internal static string OriginalDirectory(string gameDataDirectory)=>
        AtomicFileStore.Resolve(gameDataDirectory,"ModsData/AuraShared/Data/Owners/AuraToolsExp/MatchRecords");
}
