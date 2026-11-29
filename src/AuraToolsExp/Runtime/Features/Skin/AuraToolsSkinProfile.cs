using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraShared.Core;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules;

namespace AuraToolsExp.Dll.Features.Skin;

// A recoverable commit intent, not another source of effective skin configuration.
internal sealed class SkinProfileCommit
{
    public AuraToolsSkinSettings? Settings {get;set;}
    public Dictionary<string,string> Selections {get;set;}=new();
}

internal static class AuraToolsSkinProfile
{
    private const string Journal="SkinProfileCommit.json";
    private static bool committing;
    internal static bool IsCommitting=>committing;

    internal static void Recover()
    {
        if(committing)return;
        var pending=AuraSharedConfigStore.ReadOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal,new SkinProfileCommit());
        if(pending.SchemaVersion>1 || !pending.Found && (pending.Revision>0 || File.Exists(AuraSharedConfigStore.ConfigPath(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal))))
            throw new IOException(TextCatalog.Text("皮肤方案恢复记录无法读取，已保留原数据。"));
        if(pending.Value.Settings==null)return;
        using var batch=AuraToolConfigChangeBus.BeginBatch();
        committing=true;
        try { Apply(pending.Value);ClearJournal(pending.Revision); }
        finally { committing=false; }
    }

    internal static void Commit(AuraToolsSkinSettings settings, Dictionary<string,string>? selections)
    {
        Recover();
        var before=new SkinProfileCommit {Settings=AuraSharedJson.Deserialize<AuraToolsSkinSettings>(AuraSharedJson.Serialize(AuraToolsConfigService.Skin))!,Selections=SkinSelectionStore.Snapshot()};
        // Presets cannot re-enable the retired override reader or import a foreign cleanup queue.
        settings.OverrideMigrationVersion=AuraToolsConfigService.Skin.OverrideMigrationVersion;
        settings.LegacyOverrideCleanup=AuraToolsConfigService.Skin.LegacyOverrideCleanup.ToList();
        var desired=SkinSelectionStore.Snapshot();
        foreach(var pair in selections??new Dictionary<string,string>())
            if(pair.Value.Length==0)desired.Remove(pair.Key);else desired[pair.Key]=pair.Value;
        var after=new SkinProfileCommit {Settings=settings,Selections=desired};
        var journal=AuraSharedConfigStore.ReadOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal,new SkinProfileCommit());
        var prepared=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal,after,journal.Revision);
        if(!prepared.Success)throw new IOException(TextCatalog.Text("皮肤方案事务无法准备：{0}", prepared.Message));
        using var batch=AuraToolConfigChangeBus.BeginBatch();
        committing=true;
        try { Apply(after);ClearJournal(prepared.Revision); }
        catch(Exception error)
        {
            // Make rollback intent durable before attempting compensation. A restart drains it.
            var rollback=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal,before,prepared.Revision);
            if(!rollback.Success)throw new IOException(TextCatalog.Text("皮肤方案尚未完成，原提交意图已保留；请重试或重启恢复。"),error);
            try {Apply(before);ClearJournal(rollback.Revision);}
            catch(Exception restore){throw new AggregateException(TextCatalog.Text("皮肤方案回滚待恢复；已保留恢复记录。"),error,restore);}
            throw;
        }
        finally {committing=false;}
    }

    private static void Apply(SkinProfileCommit value)
    {
        SkinSelectionStore.Update(value.Selections,replace:true);
        AuraToolsConfigService.Skin=value.Settings!;
        AuraToolsConfigService.SaveSkin();
    }
    private static void ClearJournal(long revision)
    {
        var result=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,Journal,new SkinProfileCommit(),revision);
        if(!result.Success)throw new IOException(TextCatalog.Text("皮肤方案事务未能结束：{0}", result.Message));
    }
}
