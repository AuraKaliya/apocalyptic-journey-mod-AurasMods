using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace AuraTools.Tools.Settings;

/// <summary>Only placement and display metadata live here. Field keys, tool registrations and detail controllers belong to their providers.</summary>
[DataContract] internal sealed class SettingsDirectory
{
    [DataContract] internal sealed class Category
    {
        [DataMember(Name="id",IsRequired=true)] public string Id="";
        [DataMember(Name="title",IsRequired=true)] public string Title="";
        [DataMember(Name="groups",IsRequired=true)] public Group[] Groups=Array.Empty<Group>();
        [DataMember(Name="icon")] public string? Icon {get;set;}
    }
    [DataContract] internal sealed class Group
    {
        [DataMember(Name="id",IsRequired=true)] public string Id="";
        [DataMember(Name="title",IsRequired=true)] public string Title="";
        [DataMember(Name="icon",IsRequired=true)] public string Icon="";
        [DataMember(Name="toggle")] public string? Toggle {get;set;}
        [DataMember(Name="entry")] public string? Entry {get;set;}
        [DataMember(Name="items",IsRequired=true)] public Placement[] Items=Array.Empty<Placement>();
    }
    [DataContract] internal sealed class Placement
    {
        [DataMember(Name="key",IsRequired=true)] public string Key="";
        [DataMember(Name="title")] public string? Title {get;set;}
        [DataMember(Name="hint")] public string? Hint {get;set;}
        [DataMember(Name="terms")] public string? Terms {get;set;}
    }
    [DataMember(Name="initial",IsRequired=true)] public string Initial="";
    [DataMember(Name="fallback",IsRequired=true)] public string Fallback="";
    [DataMember(Name="categories",IsRequired=true)] public Category[] Categories=Array.Empty<Category>();
    internal sealed class Position
    {
        internal readonly Category Category;
        internal readonly Group Group;
        internal readonly Placement Item;
        internal readonly int Order;
        internal Position(Category category,Group group,Placement item,int order)
        {Category=category;Group=group;Item=item;Order=order;}
    }
    private Dictionary<string,Position> exact=null!;
    private Position[] prefixes=null!;
    private Category fallback=null!;
    internal static SettingsDirectory Load()
    {
        using var stream=typeof(SettingsDirectory).Assembly.GetManifestResourceStream("AuraTools.Settings.Directory.json")
            ??throw new InvalidDataException("缺少设置分类目录。");
        var directory=(SettingsDirectory)new DataContractJsonSerializer(typeof(SettingsDirectory)).ReadObject(stream)!;
        directory.Index();return directory;
    }
    private void Index()
    {
        var byId=Categories.ToDictionary(c=>c.Id,StringComparer.Ordinal);
        if(!byId.ContainsKey(Initial)||!byId.TryGetValue(Fallback,out fallback!))throw new InvalidDataException("设置目录缺少首屏或提供者分类。");
        exact=new Dictionary<string,Position>(StringComparer.Ordinal);
        int order=0;
        foreach(var c in Categories)
        {
            if(c.Groups.Select(g=>g.Id).Distinct(StringComparer.Ordinal).Count()!=c.Groups.Length)throw new InvalidDataException("二级分类 ID 重复："+c.Id);
            foreach(var g in c.Groups)
            {
                if(string.IsNullOrWhiteSpace(g.Icon)||g.Items.Length==0 || g.Toggle!=null&&!g.Items.Any(i=>i.Key==g.Toggle&&i.Key.StartsWith("field:",StringComparison.Ordinal)) ||
                    g.Entry!=null&&!g.Items.Any(i=>i.Key==g.Entry&&!i.Key.StartsWith("field:",StringComparison.Ordinal)))
                    throw new InvalidDataException("工具定义无效："+g.Id);
                foreach(var p in g.Items)exact.Add(p.Key,new Position(c,g,p,order++));
            }
        }
        prefixes=exact.Values.Where(p=>p.Item.Key.EndsWith("*",StringComparison.Ordinal)).OrderByDescending(p=>p.Item.Key.Length).ToArray();
    }
    internal Position Locate(string key)
    {
        if(exact.TryGetValue(key,out var placed))return placed;
        foreach(var prefix in prefixes)
            if(key.StartsWith(prefix.Item.Key.Substring(0,prefix.Item.Key.Length-1),StringComparison.Ordinal))return prefix;
        int from=key.IndexOf(':')+1,slash=key.IndexOf('/',from);
        var provider=slash>from?key.Substring(from,slash-from):"AuraTools";
        return new Position(fallback,new Group{Id="provider."+provider,Title=provider},new Placement{Key=key},int.MaxValue);
    }
    internal static bool Matches(string query,params string?[] fields)
    {
        string text=string.Join(" ",fields).Normalize(NormalizationForm.FormKC);
        return query.Normalize(NormalizationForm.FormKC).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)
            .All(word=>text.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0);
    }
}
