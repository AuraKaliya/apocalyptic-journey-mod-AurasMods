using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraShared.Core;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.Dll.Features.CustomCards;

public sealed class CustomCardLibraryDocument
{
    public int SchemaVersion { get; set; } = 3;
    public List<JToken> Items { get; set; } = new();
}

internal sealed class CustomCardLibraryEntry
{
    internal CustomCardDocument? Document;
    internal string Name = TextCatalog.Text("无法读取的作品");
    internal string Error = "";
    internal JToken Raw = JValue.CreateNull();
    internal long LibraryRevision;
    internal int Index;
}

internal static class CustomCardLibrary
{
    private const string FileName="CustomCardLibrary.json";
    private static readonly object Gate=new();
    internal static IDisposable Watch(Action changed)=>AuraToolConfigChangeBus.Subscribe(AuraToolModuleIds.CustomCards,_=>changed());
    private static string? RecordId(JObject item)=>item["Id"]?.Type==JTokenType.String?(string?)item["Id"]:null;
    private static AuraSharedConfigSnapshot<CustomCardLibraryDocument> Read()
    {
        var s=AuraSharedConfigStore.ReadOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,new CustomCardLibraryDocument());
        if(!s.Found && (s.Revision>0 || File.Exists(AuraSharedConfigStore.ConfigPath(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName))))
            throw new InvalidOperationException(TextCatalog.Text("设计稿库无法读取，原文件保持不变。"));
        if(s.SchemaVersion>3 || s.Value==null || s.Value.SchemaVersion<1 || s.Value.SchemaVersion>3 || s.Value.Items==null) throw new InvalidOperationException(TextCatalog.Text("设计稿库版本不兼容，原文件保持不变。"));
        return s;
    }
    internal static IReadOnlyList<CustomCardDocument> List()
    {
        return ReadEntries().Where(entry=>entry.Document!=null).Select(entry=>entry.Document!).ToArray();
    }
    internal static IReadOnlyList<CustomCardLibraryEntry> ReadEntries()
    {
        lock(Gate)
        {
            var snapshot=Read();
            var duplicateIds=new HashSet<string>(snapshot.Value.Items.OfType<JObject>()
                .Select(RecordId).Where(id=>id!=null).GroupBy(id=>id!)
                .Where(group=>group.Count()>1).Select(group=>group.Key),StringComparer.Ordinal);
            return snapshot.Value.Items.Select((raw,index)=>
            {
                var entry=new CustomCardLibraryEntry { Raw=raw?.DeepClone()??JValue.CreateNull(), Index=index, LibraryRevision=snapshot.Revision };
                try
                {
                    if(raw is not JObject obj)throw new InvalidOperationException(TextCatalog.Text("作品记录不是有效对象。"));
                    entry.Name=obj["Name"]?.Type==JTokenType.String?(string)obj["Name"]!:entry.Name;
                    if(duplicateIds.Contains(RecordId(obj)??""))throw new InvalidOperationException(TextCatalog.Text("作品身份重复，请导出后重新导入。"));
                    entry.Document=CardBlueprintMigration.Read(obj.ToString(Formatting.None));
                }
                catch(Exception error){entry.Error=error.Message;}
                return entry;
            }).ToArray();
        }
    }
    internal static void Save(CustomCardDocument doc)
    {
        if(doc.Format!=CustomCardDocument.FormatId || doc.SchemaVersion!=CustomCardDocument.CurrentVersion || doc.Rules!=null) throw new InvalidOperationException(TextCatalog.Text("不能覆盖不兼容版本的作品。"));
        CardBlueprintMigration.CheckEnvelope(doc);
        lock(Gate)
        {
            var snapshot=Read();
            var matches=snapshot.Value.Items.OfType<JObject>().Where(d=>RecordId(d)==doc.Id).ToArray();
            if(matches.Length>1)throw new InvalidOperationException(TextCatalog.Text("作品身份重复，请导出后重新导入。"));
            var old=matches.FirstOrDefault();
            if(old!=null)CardBlueprintMigration.Read(old.ToString(Formatting.None));
            if(old!=null && (long?)old["Revision"]!=doc.Revision) throw new InvalidOperationException(TextCatalog.Text("作品已被其他编辑修改，请重新打开后保存。"));
            if(old==null && snapshot.Value.Items.Count>=128) throw new InvalidOperationException(TextCatalog.Text("作品库已达到 128 张，请先导出并整理。"));
            if(old!=null && (int?)old["SchemaVersion"]<CustomCardDocument.CurrentVersion)
            {
                var backup=Path.Combine(AuraToolsConfigService.DataRootDirectory,"Exports","CustomCards","Library-before-v"+CustomCardDocument.CurrentVersion+"-r"+snapshot.Revision+".json");
                if(!File.Exists(backup))AuraSharedFileStore.WriteAllText(AuraToolsIds.ModId,backup,JsonConvert.SerializeObject(snapshot.Value,Formatting.Indented));
            }
            var copy=doc.Copy();copy.Revision=((long?)old?["Revision"]??0)+1;
            var portable=JObject.Parse(CardBlueprintStoragePolicy.Serialize(copy));
            if(old!=null)snapshot.Value.Items.Remove(old);
            snapshot.Value.Items.Add(portable);snapshot.Value.SchemaVersion=3;
            var result=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,snapshot.Value,snapshot.Revision,3);
            if(!result.Success) throw new IOException(result.Message);
            doc.Revision=copy.Revision;
            AuraToolConfigChangeBus.Publish(AuraToolModuleIds.CustomCards,result.Revision);
        }
    }
    internal static void Delete(CustomCardDocument doc)
    {
        lock(Gate)
        {
            var snapshot=Read();var matches=snapshot.Value.Items.OfType<JObject>().Where(i=>RecordId(i)==doc.Id).ToArray();
            if(matches.Length>1)throw new InvalidOperationException(TextCatalog.Text("作品身份重复，请使用异常作品的删除入口。"));
            var old=matches.FirstOrDefault();
            if(old!=null && (long?)old["Revision"]!=doc.Revision)throw new InvalidOperationException(TextCatalog.Text("作品已被其他编辑修改，请重新打开。"));
            if(old!=null)snapshot.Value.Items.Remove(old);snapshot.Value.SchemaVersion=3;
            var result=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,snapshot.Value,snapshot.Revision,3);
            if(!result.Success)throw new IOException(result.Message);
            AuraToolConfigChangeBus.Publish(AuraToolModuleIds.CustomCards,result.Revision);
        }
    }
    internal static string Export(CustomCardDocument doc)=>ExportWithReferences(doc,null);
    internal static string ExportWithReferences(CustomCardDocument doc,IReadOnlyList<CardBlueprintReference>? references)
    {
        var copy=doc.Copy();
        if(references!=null)copy.References=references.ToList();
        var json=CardBlueprintStoragePolicy.Serialize(copy);
        var directory=Path.Combine(AuraToolsConfigService.DataRootDirectory,"Exports","CustomCards");
        var path=Path.Combine(directory,doc.Id+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".auracard.json");
        AuraSharedFileStore.WriteAllText(AuraToolsIds.ModId,path,json);
        return path;
    }
    internal static CustomCardDocument Import(string path)
    {
        var info=new FileInfo(path);
        if(!info.Exists || info.Length<2 || info.Length>CardBlueprintStoragePolicy.MaximumDocumentBytes)throw new InvalidOperationException(TextCatalog.Text("作品文件无效或超过 12 MiB。"));
        var doc=CardBlueprintMigration.Read(File.ReadAllText(path));
        doc.Id=Guid.NewGuid().ToString("N");doc.Revision=0;
        return doc;
    }
    internal static string ExportRaw(CustomCardLibraryEntry entry)
    {
        var path=Path.Combine(AuraToolsConfigService.DataRootDirectory,"Exports","CustomCards","recovery-"+Guid.NewGuid().ToString("N")+".json");
        AuraSharedFileStore.WriteAllText(AuraToolsIds.ModId,path,entry.Raw.ToString(Formatting.None));
        return path;
    }
    internal static void DeleteUnreadable(CustomCardLibraryEntry entry)
    {
        if(entry.Document!=null)throw new InvalidOperationException(TextCatalog.Text("请使用普通作品删除入口。"));
        lock(Gate)
        {
            var snapshot=Read();
            if(snapshot.Revision!=entry.LibraryRevision || entry.Index<0 || entry.Index>=snapshot.Value.Items.Count
                || !JToken.DeepEquals(snapshot.Value.Items[entry.Index],entry.Raw))
                throw new InvalidOperationException(TextCatalog.Text("作品库已变化，请刷新后重试。"));
            snapshot.Value.Items.RemoveAt(entry.Index);
            var result=AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,FileName,snapshot.Value,snapshot.Revision,3);
            if(!result.Success)throw new IOException(result.Message);
            AuraToolConfigChangeBus.Publish(AuraToolModuleIds.CustomCards,result.Revision);
        }
    }
}
