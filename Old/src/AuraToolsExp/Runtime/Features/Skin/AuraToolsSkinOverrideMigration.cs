using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Features.Skin;

internal static class AuraToolsSkinOverrideMigration
{
    private static AuraSharedScopeKey Scope(string career)=>new()
    {ModuleId=AuraSharedSystems.Skin,FeatureId="Skin",ScopeType="Role",ScopeId=career};

    internal static void Run(IReadOnlyList<string> activeCareers)
    {
        var settings=AuraToolsConfigService.Skin;
        if(settings.OverrideMigrationVersion<1)
        {
            // This is the documented location of the overrides written by the old tool,
            // including scopes whose content MOD is currently absent.
            var root=Path.Combine(AuraSharedPaths.SkinDirectory,"Role");
            var careers=(Directory.Exists(root)?Directory.EnumerateDirectories(root).Select(Path.GetFileName):Array.Empty<string>())
                .Where(id=>!string.IsNullOrWhiteSpace(id)).Cast<string>()
                .Except(activeCareers,StringComparer.OrdinalIgnoreCase).OrderBy(id=>id,StringComparer.OrdinalIgnoreCase)
                .Concat(activeCareers).Distinct(StringComparer.OrdinalIgnoreCase);
            var legacy=new List<KeyValuePair<string,Dictionary<string,bool>>>();
            foreach(var career in careers)
            {
                var path=Path.Combine(AuraSharedPaths.RootDirectory,AuraSharedResourcePathPolicy.UserOverridePath(Scope(career)));
                if(!File.Exists(path))continue;
                var record=JsonConvert.DeserializeObject<AuraSharedUserOverrideDocumentV4>(File.ReadAllText(path))
                    ?? throw new InvalidDataException(TextCatalog.Text("无法读取旧皮肤配置：{0}", career));
                if(record.SchemaVersion>4)throw new InvalidDataException(TextCatalog.Text("旧皮肤覆盖来自更新版本：{0}", career));
                if(record.WriterId!=AuraToolsIds.ModId || !record.Values.TryGetValue("resourceOverrides",out var json))continue;
                legacy.Add(new(career,JsonConvert.DeserializeObject<Dictionary<string,bool>>(json)
                    ?? throw new InvalidDataException(TextCatalog.Text("旧皮肤候选配置无效：{0}", career))));
            }
            if(SkinOverrideMigrationPolicy.Merge(settings,legacy))AuraToolsConfigService.SaveSkin();
        }
        foreach(var career in settings.LegacyOverrideCleanup.ToArray())
        {
            var current=AuraSharedResourceProtocol.ReadUserOverride(AuraToolsIds.ModId,Scope(career));
            if(current.Revision==0&&File.Exists(Path.Combine(AuraSharedPaths.RootDirectory,AuraSharedResourcePathPolicy.UserOverridePath(Scope(career)))))
            {AuraToolsLog.Warn("[Skin] old override could not be read; cleanup retained: "+career);continue;}
            if(current.WriterId==AuraToolsIds.ModId && current.Values.TryGetValue("resourceOverrides",out var json))
            {
                var old=JsonConvert.DeserializeObject<Dictionary<string,bool>>(json)??new();
                var cleaned=current.Override;
                cleaned.Values.Remove("resourceOverrides");
                if(cleaned.Values.TryGetValue("selectionMode",out var mode)&&mode=="ManualSelection")cleaned.Values.Remove("selectionMode");
                foreach(var pair in old)
                    if(cleaned.ResourceOverrides.TryGetValue(pair.Key,out var value)&&value==pair.Value)cleaned.ResourceOverrides.Remove(pair.Key);
                var result=AuraSharedResourceProtocol.WriteUserOverride(AuraToolsIds.ModId,Scope(career),cleaned,current.Revision);
                if(!result.Success){AuraToolsLog.Warn("[Skin] old override cleanup remains pending: "+career+"; "+result.Message);continue;}
            }
            settings.LegacyOverrideCleanup.Remove(career);
            AuraToolsConfigService.SaveSkin();
        }
    }
}
