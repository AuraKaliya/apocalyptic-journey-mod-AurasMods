using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;

namespace AuraTools.Storage;

internal sealed class ImportedPreset
{
    internal readonly List<PresetChange> Changes = new();
    internal readonly List<string> Notices = new();
    internal PresetData Data => new PresetData(Changes);
}

internal static class PresetReader
{
    private static string? Type(XElement? field) => (string?)field?.Attribute("type");
    private static bool Current(XElement? number) => Type(number)=="number" && number!.Value=="1";
    internal static bool ReadsVersion(XElement value, bool requireSchema=false) =>
        ((!requireSchema && value.Element("schemaVersion")==null) || Current(value.Element("schemaVersion"))) &&
        (value.Element("minimumReaderVersion")==null || Current(value.Element("minimumReaderVersion")));

    // A selected file is previewed as settings changes. Never take the source's owner or revision.
    internal static Result<ImportedPreset> Read(string json)
    {
        try
        {
            var root=SettingsFiles.Read(json);
            if((string?)root.Element("format")=="Aura.SystemFile")
            {
                if(!Current(root.Element("formatVersion")) || !ReadsVersion(root,true) ||
                    (string?)root.Element("provider")!="AuraTools" || (string?)root.Element("kind")!="Preset" ||
                    root.Element("payload") is not XElement payload ||
                    (string?)root.Element("document")!=(string?)payload.Element("presetId"))
                    return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,"所选文件不是当前妙妙工具预设。");
                root=payload;
            }
            var schema=SettingsFiles.ValidatePreset(root);
            if(!schema.IsSuccess)return Result<ImportedPreset>.Failure(schema.Error);
            var result=new ImportedPreset();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            bool found=false;
            foreach(var module in root.Element("modules")!.Elements())
            {
                string id=module.Element("moduleId")!.Value;
                if(id!="AuraTools.Settings")
                {
                    result.Notices.Add("已跳过其他模块的内容，原文件保持不变。");
                    continue;
                }
                found=true;
                if(!ReadsVersion(module))
                    return Result<ImportedPreset>.Failure(CoreErrorCode.UnsupportedVersion,"当前版本无法读取此设置模块。");
                var items=module.Element("payload")!.Element("settings");
                if(Type(items)!="array")return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,"预设缺少设置列表。");
                foreach(var item in items!.Elements())
                {
                    var key=item.Element("key");var value=item.Element("valueJson");
                    if(key==null || Type(key)!="string" || key.Value.Split('/').Length!=2 ||
                        key.Value.Split('/').Any(string.IsNullOrWhiteSpace) || !seen.Add(key.Value) ||
                        value!=null && Type(value) is not ("null" or "string"))
                        return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,"设置项重复或结构损坏。");
                    result.Changes.Add(new PresetChange(key.Value,Type(value)=="string"?value!.Value:null));
                }
            }
            if(!found)return Result<ImportedPreset>.Failure(CoreErrorCode.SourceUnavailable,"预设中没有妙妙工具的设置。");
            return Result<ImportedPreset>.Success(result);
        }
        catch(Exception ex){return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
    }
}
