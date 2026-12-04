using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Files
{
    internal static class LegacyOwnerFileReader
    {
        internal static (JObject Payload, long Revision, JObject? Source) Unwrap(LegacyOwnerStorage layout, JObject obj,
            SystemFileId destination, bool import, byte[] original)
        {
            JObject? source = null;
            long revision = 0;
            bool envelope = obj["authorityId"] != null || obj["updatedBy"] != null || obj["updatedUtc"] != null ||
                (obj["data"] != null && obj["revision"] != null);
            if (envelope)
            {
                AllowPersonalImport(destination,import);
                VersionOne(obj,"owner envelope");
                if (obj["revision"]?.Type != JTokenType.Integer || (revision=(long)obj["revision"]!)<=0 || revision==long.MaxValue ||
                    obj["updatedBy"]?.Type != JTokenType.String || obj["authorityId"]?.Type != JTokenType.String ||
                    obj["updatedUtc"]?.Type != JTokenType.String || !DateTime.TryParseExact((string?)obj["updatedUtc"],"O",
                        CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var time) || time.Kind != DateTimeKind.Utc ||
                    obj["data"] is not JObject data)
                    throw new InvalidDataException("Incomplete or invalid legacy owner envelope.");
                if ((string?)obj["updatedBy"] != layout.WriterId || (string?)obj["authorityId"] != layout.WriterId)
                    throw new FileRuleException(CoreErrorCode.Conflict,"The legacy authority or writer differs from the registered MOD identity.");
                source = new JObject { ["format"]="AuraShared.Owner",["schemaVersion"]=1,["revision"]=revision,
                    ["updatedBy"]=layout.WriterId,["authorityId"]=layout.WriterId,["updatedUtc"]=(string?)obj["updatedUtc"],
                    ["sha256"]=AtomicFileStore.Digest(original) };
                obj=data;
            }
            bool module = obj["moduleId"] != null || obj["migratedFrom"] != null || obj["settings"] != null;
            if (module)
            {
                AllowPersonalImport(destination,import);
                VersionOne(obj,"module document");
                if (obj["moduleId"]?.Type != JTokenType.String || obj["settings"] is not JObject settings ||
                    (obj["migratedFrom"]!=null && obj["migratedFrom"]!.Type!=JTokenType.String))
                    throw new InvalidDataException("Invalid legacy module document.");
                string id=(string)obj["moduleId"]!;
                if (!layout.ModuleIds.Contains(id,StringComparer.Ordinal) ||
                    (layout.PreserveModuleDocument && id!=destination.Document))
                    throw new FileRuleException(CoreErrorCode.Conflict,"Unexpected legacy module for this file kind: " + id,"moduleId");
                source ??= new JObject { ["format"]="AuraTools.Module", ["sha256"]=AtomicFileStore.Digest(original) };
                source["moduleId"]=id;
                if (obj["migratedFrom"]!=null) source["migratedFrom"]=obj["migratedFrom"]!.DeepClone();
                if (!layout.PreserveModuleDocument) obj=settings;
            }
            else if (layout.PreserveModuleDocument) throw new InvalidDataException("A module identity and settings object are required.");
            return (obj,revision,source);
        }

        private static void VersionOne(JObject frame,string label)
        {
            if (frame["schemaVersion"]?.Type != JTokenType.Integer) throw new InvalidDataException("Missing schema version for the legacy " + label + ".");
            if ((long)frame["schemaVersion"]! != 1) throw new FileRuleException(CoreErrorCode.UnsupportedVersion,"Unsupported legacy " + label + " version.");
        }

        private static void AllowPersonalImport(SystemFileId destination,bool import)
        {
            if (!import || destination.Owner.Kind!=OwnerKind.Player)
                throw new FileRuleException(CoreErrorCode.NotAuthorized,"A machine-owned legacy setting needs an explicitly selected local player and import.");
        }
    }
}
