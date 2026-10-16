using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;
using AuraShared.Core;
using AuraToolsExp.Dll.Infrastructure;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal static class CustomCardEditorStore
{
    internal const string FileName="CustomCardEditor.json";
    internal static CardBlueprintEditorState Read(out long revision)
    {
        var snapshot=AuraSharedConfigStore.ReadOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,new CardBlueprintEditorState());
        revision=snapshot.Revision;
        if(!snapshot.Found&&(snapshot.Revision>0||File.Exists(AuraSharedConfigStore.ConfigPath(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName))))
            throw new InvalidOperationException(TextCatalog.Text("上次编辑记录无法读取，原文件保持不变。"));
        if(snapshot.SchemaVersion>1)throw new InvalidOperationException(TextCatalog.Text("上次编辑记录来自较新版本，原文件保持不变。"));
        snapshot.Value.Validate();return snapshot.Value;
    }
    internal static long Write(CardBlueprintEditorState state,long expectedRevision)
    {
        state.Validate();
        var result=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,state,expectedRevision,1);
        if(!result.Success)throw new IOException(TextCatalog.Text("编辑恢复记录写入失败：{0}", result.Message));
        return result.Revision;
    }
}
