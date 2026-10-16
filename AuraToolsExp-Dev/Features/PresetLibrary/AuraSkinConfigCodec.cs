using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraShared.Core;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Skin;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.Dll.Features.PresetLibrary;

internal sealed class AuraSkinConfigCodec : IAuraToolConfigCodec
{
    public string ModuleId=>AuraToolModuleIds.Skin;
    public int SchemaVersion=>AuraToolsSkinSettings.CurrentSchemaVersion;
    public int MinimumReaderVersion=>5;
    public AuraToolConfigCodecAudit Audit {get;}=new()
    {ModuleId=AuraToolModuleIds.Skin,DisplayName=TextCatalog.Text("角色皮肤"),Risk="resource",ExportedSurface=TextCatalog.Text("开关、候选启停和各角色已保存的外观选择"),ExcludedSurface=TextCatalog.Text("皮肤文件、远端及临时外观状态")};

    public JObject Export()
    {
        AuraToolsSkinProfile.Recover();
        var payload=JObject.FromObject(AuraToolsConfigService.Skin);
        payload.Remove("overrideMigrationVersion");payload.Remove("legacyOverrideCleanup");
        var selections=SkinSelectionStore.Snapshot();
        foreach(var career in AuraToolsSkinRuntime.CandidateCareerIds())
            if(!selections.ContainsKey(career))selections[career]="";
        payload["selectedSkins"]=JObject.FromObject(selections);
        return payload;
    }
    internal JObject CaptureRollback(JObject incoming)
    {
        var previous=Export();
        var choices=(JObject)previous["selectedSkins"]!;
        foreach(var career in (ReadSelections(incoming)??new()).Keys)
            if(choices[career]==null)choices[career]="";
        return previous;
    }
    public AuraToolConfigCodecInspection Inspect(JObject payload,int schemaVersion,int minimumReaderVersion)
    {
        var result=new AuraToolConfigCodecInspection();
        try
        {
            if(minimumReaderVersion>SchemaVersion || schemaVersion>SchemaVersion)throw new InvalidOperationException(TextCatalog.Text("皮肤方案需要更新版本。"));
            var settings=payload.ToObject<AuraToolsSkinSettings>()??throw new InvalidOperationException(TextCatalog.Text("皮肤设置无效。"));
            settings.Normalize();
            result.NormalizedPayload=JObject.FromObject(settings);
            result.NormalizedPayload.Remove("overrideMigrationVersion");result.NormalizedPayload.Remove("legacyOverrideCleanup");
            var selections=ReadSelections(payload);
            if(selections!=null)
            {
                result.NormalizedPayload["selectedSkins"]=JObject.FromObject(selections);
                foreach(var pair in selections.Where(pair=>pair.Value.Length>0))
                    if(SkinRegistry.ResolveReference(pair.Key,pair.Value,effectiveOnly:false)==null)
                        result.Warnings.Add(TextCatalog.Text("皮肤资源暂不可用，保留选择并显示原始外观：{0}", pair.Key));
            }
            result.Compatible=true;
        }
        catch(Exception error){result.Error=error.Message;}
        return result;
    }
    public void Commit(JObject payload)=>AuraToolsSkinProfile.Commit(payload.ToObject<AuraToolsSkinSettings>()!,ReadSelections(payload));

    private static Dictionary<string,string>? ReadSelections(JObject payload)
    {
        if(payload["selectedSkins"]==null)return null; // Older presets do not reset the current appearance.
        if(payload["selectedSkins"] is not JObject choices || choices.Count>4096)throw new InvalidOperationException(TextCatalog.Text("皮肤选择列表无效。"));
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var pair in choices)
        {
            var career=AuraSharedIdentity.NormalizeCareerId(pair.Key);
            var reference=pair.Value?.Type==JTokenType.String?pair.Value.Value<string>():null;
            if(career.Length==0 || career.Length>200 || reference==null || reference.Length>600 || result.ContainsKey(career))
                throw new InvalidOperationException(TextCatalog.Text("皮肤选择引用无效或重复。"));
            result[career]=reference.Trim();
        }
        return result;
    }
}
