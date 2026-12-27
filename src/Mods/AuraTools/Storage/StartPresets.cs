using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Xml.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage;

internal sealed partial class ConfiguredStartFile
{
    internal const string PresetKind="ConfiguredStart";
    private const string PresetFormat="AuraTools.CustomStart";
    private const string InvalidName="请输入 1 至 32 字的预设名，避开文件名中的特殊符号。";
    private const string InvalidDocument="请选择当前版本的完整开局方案或单角色预设。";

    // A portable document has no owner, workspace, applied revision or global feature switch.
    [DataContract]
    private sealed class Document
    {
        [DataMember(Name="format",IsRequired=true)] public string Format=PresetFormat;
        [DataMember(Name="schemaVersion",IsRequired=true)] public int Version=1;
        [DataMember(Name="name",IsRequired=true)] public string Name="";
        [DataMember(Name="role",IsRequired=true)] public string Role="";
        [DataMember(Name="profile",IsRequired=true)] public StartProfile Profile=new();
    }

    private static bool ValidName(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=32&&name==name.Trim()&&
        !name.Any(c=>char.IsControl(c)||"<>:\"/\\|?*".Contains(c));

    private static void TrimLabels(StartProfile model)
    {
        var used=new HashSet<(string,string)>(model.References().Select(r=>(r.Slot.ToString(),r.Id)));
        model.Labels.RemoveAll(l=>!used.Contains((l.Kind,l.Id)));
    }

    private static Result<string> PreparePreset(StartProfile model,string name,string role)
    {
        name=name.Trim();
        if(!ValidName(name))return Result<string>.Failure(CoreErrorCode.InvalidInput,InvalidName);
        if(role.Length==0)role=model.PresetRole??"";
        if(role.Length!=0&&string.IsNullOrWhiteSpace(role))
            return Result<string>.Failure(CoreErrorCode.InvalidInput,"请选择要保存的角色。");
        var profile=Copy(model);
        if(role.Length!=0)
        {
            // A single character never depends on the recipient's global defaults.
            var local=profile.Role(role);
            foreach(bool deck in new[]{true,false})
            {
                if(local.Mode(deck)!="inherit")continue;
                local.SetMode(deck,profile.Global.Mode(deck));
                local.Items(deck).Clear();
                local.Items(deck).AddRange(profile.Global.Items(deck));
            }
            profile.PerRole=true;
            profile.Global=new StartLoadout();
            profile.Roles=new List<StartLoadout>{local};
        }
        TrimLabels(profile);
        string json=Encode(new Document{Name=name,Role=role,Profile=profile});
        var valid=ValidatePreset(json);
        return valid.IsSuccess?Result<string>.Success(json):Result<string>.Failure(valid.Error);
    }

    // DataContractJsonSerializer can coerce numbers into IDs and strings into booleans. Check the
    // portable wire types before allowing imported data to become editable settings.
    private static bool Shape(XElement root)
    {
        static bool Is(XElement? element,string kind)=>(string?)element?.Attribute("type")==kind;
        static bool Strings(XElement row,params string[] names)=>names.All(n=>Is(row.Element(n),"string"));
        static bool List(XElement row,string name,Func<XElement,bool> item)=>
            Is(row.Element(name),"array")&&row.Element(name)!.Elements().All(item);
        static bool Loadout(XElement row)=>Is(row,"object")&&row.Elements().Count()==5&&Strings(row,"role","cardsMode","relicsMode")&&
            List(row,"cards",e=>Is(e,"string"))&&List(row,"relics",e=>Is(e,"string"));
        return Is(root,"object")&&root.Elements().Count()==5&&Strings(root,"format","role","name")&&
            PresetReader.ReadsVersion(root,true)&&Is(root.Element("profile"),"object")&&
            root.Element("profile") is XElement profile&&profile.Elements().Count()==4&&Is(profile.Element("perRole"),"boolean")&&
            profile.Element("global") is XElement global&&Loadout(global)&&List(profile,"roles",Loadout)&&
            List(profile,"labels",l=>Is(l,"object")&&l.Elements().Count()==5&&Strings(l,"kind","id","name","source","pack"));
    }

    private static void ValidatePreview(StartProfile profile,string role)
    {
        Validate(profile);
        var global=profile.Global;
        if(global.Role!=""||global.CardsMode=="inherit"||global.RelicsMode=="inherit"||
            profile.Labels.GroupBy(l=>(l.Kind,l.Id)).Any(g=>g.Count()!=1)||
            profile.Roles.Prepend(global).Any(l=>l.Cards.Count>150||l.Relics.Count>150)||
            profile.References().Any(r=>string.IsNullOrWhiteSpace(r.Id)||r.Id.Length>180||r.Id.Any(char.IsControl)))
            throw new SerializationException(InvalidDocument);
        if(role=="")return;
        if(!profile.PerRole||profile.Roles.Count!=1||profile.Roles[0].Role!=role||
            profile.Roles[0].CardsMode=="inherit"||profile.Roles[0].RelicsMode=="inherit"||
            global.CardsMode!="native"||global.RelicsMode!="native"||global.Cards.Count!=0||global.Relics.Count!=0)
            throw new SerializationException(InvalidDocument);
    }

    internal static Result<StartProfile> ParsePreset(string json)
    {
        try
        {
            if(!Shape(SettingsFiles.Read(json)))return Result<StartProfile>.Failure(CoreErrorCode.InvalidInput,InvalidDocument);
            var doc=Decode<Document>(json);
            if(doc.Format!=PresetFormat||doc.Version!=1||!ValidName(doc.Name))
                return Result<StartProfile>.Failure(CoreErrorCode.InvalidInput,InvalidDocument);
            var model=doc.Profile;
            ValidatePreview(model,doc.Role);
            TrimLabels(model);
            model.PresetName=doc.Name;
            model.PresetRole=doc.Role;
            return Result<StartProfile>.Success(model);
        }
        catch(Exception ex) when(ex is SerializationException||ex is System.Xml.XmlException||ex is FormatException||ex is ArgumentException)
        {return Result<StartProfile>.Failure(CoreErrorCode.InvalidInput,InvalidDocument);}
    }

    internal static Result<Unit> ValidatePreset(string json)
    {
        var parsed=ParsePreset(json);
        return parsed.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(parsed.Error);
    }

    internal static Result<StartProfile> MergePreset(StartProfile draft,StartProfile imported)
    {
        string role=imported.PresetRole??"";
        try{ValidatePreview(imported,role);}
        catch(SerializationException){return Result<StartProfile>.Failure(CoreErrorCode.InvalidInput,InvalidDocument);}
        var incoming=Copy(imported);
        if(role=="")return Result<StartProfile>.Success(incoming);
        var next=Copy(draft);
        next.Roles.RemoveAll(r=>r.Role==role);
        TrimLabels(next);
        TrimLabels(incoming);
        foreach(var label in incoming.Labels)
        {
            var previous=next.Labels.FirstOrDefault(l=>l.Kind==label.Kind&&l.Id==label.Id);
            if(previous==null)next.Labels.Add(label);
            else if(previous.Source=="")previous.Source=label.Source;
            else if(previous.Source!=label.Source&&label.Source!="")
                return Result<StartProfile>.Failure(CoreErrorCode.Conflict,"与其他配置中同一条目的来源不同，请核对后再载入。");
        }
        next.Roles.Add(incoming.Roles.Single());
        next.PerRole=true;
        return Result<StartProfile>.Success(next);
    }

    private SystemFileId Preset(string name)=>new(PresetKind,name,scopes.LocalPlayer);
    private Result<T> Managed<T>(Func<ISystemFileManagementApi,Result<T>> action)
    {
        if(!scopes.HasLocalPlayer)return Result<T>.Failure(CoreErrorCode.NotAuthorized,"请先载入本人档案。");
        if(management==null)return Result<T>.Failure(CoreErrorCode.CapabilityUnavailable,"当前无法管理开局预设。");
        return action(management);
    }

    internal Result<IReadOnlyList<SystemFileEntry>> ListPresets(ScopeRef scope)=>
        Managed(api=>api.ListSystemFiles(scope,PresetKind,scopes.LocalPlayer));

    private Result<Unit> CheckEntry(ScopeRef scope,SystemFileEntry entry)
    {
        var current=Managed(api=>api.InspectSystemFile(scope,Preset(entry.Document)));
        if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
        if(current.Value.Revision.Value!=entry.Revision.Value||current.Value.Digest!=entry.Digest)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"预设已改变，请重新选择。");
        if(!current.Value.IsReadable)return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"预设暂时无法读取，原件已保留。");
        return Result<Unit>.Success(Unit.Value);
    }

    internal Result<StartProfile> ReadPreset(ScopeRef scope,SystemFileEntry entry)
    {
        var valid=CheckEntry(scope,entry);
        if(!valid.IsSuccess)return Result<StartProfile>.Failure(valid.Error);
        return Read(Preset(entry.Document),(json,revision)=>
        {
            if(revision!=entry.Revision.Value)throw new SerializationException("预设已改变，请重新选择。");
            return ParsePreset(json).Value;
        });
    }

    internal Result<Unit> SavePreset(ScopeRef scope,StartProfile model,string name,SystemFileEntry? existing=null,string role="")
    {
        var data=PreparePreset(model,name,role);
        if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        if(existing!=null&&existing.Document!=name.Trim())
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"覆盖前请重新核对预设名称。");
        return Managed(_=>Save(scope,Preset(name.Trim()),data.Value,existing?.Revision.Value??0,revision=>{},existing));
    }

    internal Result<Unit> RenamePreset(ScopeRef scope,SystemFileEntry entry,string name)
    {
        name=name.Trim();
        if(!ValidName(name))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,InvalidName);
        var renamed=Managed(api=>api.RenameSystemFile(scope,Preset(entry.Document),entry.Revision,entry.Digest,name));
        return renamed.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(renamed.Error);
    }

    internal Result<Unit> DeletePreset(ScopeRef scope,SystemFileEntry entry)=>
        Managed(api=>api.DeleteSystemFile(scope,Preset(entry.Document),entry.Revision,entry.Digest));

    internal Result<string> ExportPreset(ScopeRef scope,StartProfile model,string name,string role="")
    {
        if(files is not IPlayerJsonExport output)
            return Result<string>.Failure(CoreErrorCode.CapabilityUnavailable,"当前无法导出预设。");
        var data=PreparePreset(model,name,role);
        return data.IsSuccess?output.ExportJson(scope,name.Trim(),data.Value):Result<string>.Failure(data.Error);
    }

    internal Result<IDisposable> ChooseImport(ScopeRef scope,Action<Result<StartProfile>> completed)
    {
        if(files is not IPlayerJsonFiles picker)
            return Result<IDisposable>.Failure(CoreErrorCode.CapabilityUnavailable,"当前无法选择预设文件。");
        return picker.ChooseJson(scope,selected=>completed(selected.IsSuccess?ParsePreset(selected.Value.Json):
            FileSelection.IsCancelled(selected.Error)?Result<StartProfile>.Failure(selected.Error):
            Result<StartProfile>.Failure(selected.Error.Code,"无法读取所选预设文件。")));
    }
}
