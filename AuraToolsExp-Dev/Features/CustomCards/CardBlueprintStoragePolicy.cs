using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.Dll.Features.CustomCards;

/// <summary>One bounded portable representation for library records and exported works.</summary>
public static class CardBlueprintStoragePolicy
{
    public const int MaximumBodyBytes = 4 * 1024 * 1024;
    public const int MaximumBackupBytes = 2 * 1024 * 1024;
    // Two supported legacy originals can each double when escaped into JSON strings.
    public const int MaximumDocumentBytes = MaximumBodyBytes + 4 * MaximumBackupBytes;

    public static void CheckInput(string json)
    {
        if (json == null || Encoding.UTF8.GetByteCount(json) > MaximumDocumentBytes)
            throw new InvalidOperationException(TextCatalog.Text("作品文件超过 12 MiB。"));
    }

    public static void CheckDocument(CustomCardDocument document)
    {
        foreach (var backup in new[] { document.LegacyBackup, document.BlueprintV2Backup })
            if (backup == null || Encoding.UTF8.GetByteCount(backup) > MaximumBackupBytes)
                throw new InvalidOperationException(TextCatalog.Text("作品的单份原稿备份超过 2 MiB 或无效；原数据保持不变。"));
        var body = JObject.FromObject(document);
        body.Remove(nameof(CustomCardDocument.LegacyBackup));
        body.Remove(nameof(CustomCardDocument.BlueprintV2Backup));
        if (Encoding.UTF8.GetByteCount(body.ToString(Formatting.None)) > MaximumBodyBytes)
            throw new InvalidOperationException(TextCatalog.Text("作品正文超过 4 MiB，请精简内容后保存。"));
        CheckInput(JsonConvert.SerializeObject(document, Formatting.None));
    }

    public static string Serialize(CustomCardDocument document)
    {
        if (document.Format != CustomCardDocument.FormatId || document.SchemaVersion != CustomCardDocument.CurrentVersion || document.Rules != null)
            throw new InvalidOperationException(TextCatalog.Text("不能覆盖不兼容版本的作品。"));
        CardBlueprintMigration.CheckEnvelope(document);
        return JsonConvert.SerializeObject(document, Formatting.None);
    }
}
