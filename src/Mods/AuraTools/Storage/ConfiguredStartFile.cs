using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage;

[DataContract]
internal sealed class StartLoadout
{
    [DataMember(Name="role")] public string Role="";
    [DataMember(Name="cardsMode")] public string CardsMode="native";
    [DataMember(Name="relicsMode")] public string RelicsMode="native";
    [DataMember(Name="cards")] public List<string> Cards=new();
    [DataMember(Name="relics")] public List<string> Relics=new();
    internal string Mode(bool deck)=>deck?CardsMode:RelicsMode;
    internal List<string> Items(bool deck)=>deck?Cards:Relics;
    internal void SetMode(bool deck,string value){if(deck)CardsMode=value;else RelicsMode=value;}
}
[DataContract]
internal sealed class StartLabel
{
    [DataMember(Name="kind")] public string Kind="";
    [DataMember(Name="id")] public string Id="";
    [DataMember(Name="name")] public string Name="";
    [DataMember(Name="source")] public string Source="";
    [DataMember(Name="pack")] public string Pack="";
}
[DataContract]
internal sealed class StartProfile
{
    [DataMember(Name="enabled")] public bool Enabled;
    [DataMember(Name="perRole")] public bool PerRole;
    [DataMember(Name="career")] public string Career="";
    [DataMember(Name="familiar")] public string Familiar="";
    [DataMember(Name="global")] public StartLoadout Global=new();
    [DataMember(Name="roles")] public List<StartLoadout> Roles=new();
    [DataMember(Name="labels")] public List<StartLabel> Labels=new();
    internal long Revision;
    internal Dictionary<(StartSlot Slot,string Id),string>? Problems;
    internal string Reason(StartSlot slot,string id,string fallback)=>Problems!=null&&Problems.TryGetValue((slot,id),out var reason)?reason:fallback;
    internal StartLabel? Label(StartSlot slot,string id)=>Labels.FirstOrDefault(item=>item.Kind==slot.ToString()&&item.Id==id);
    internal IEnumerable<(StartSlot Slot,string Id)> References()
    {
        if(Career!=""&&Career!="?")yield return(StartSlot.Career,Career);
        if(Familiar!=""&&Familiar!="?")yield return(StartSlot.Familiar,Familiar);
        foreach(var load in Roles.Prepend(Global))
        {
            if(load!=Global)yield return(StartSlot.Career,load.Role);
            foreach(string id in load.Cards)yield return(StartSlot.Deck,id);
            foreach(string id in load.Relics)yield return(StartSlot.Relics,id);
        }
    }
    internal StartLoadout Role(string id)
    {
        var role=Roles.FirstOrDefault(r=>r.Role==id);
        if(role!=null)return role;
        role=new StartLoadout{Role=id,CardsMode="inherit",RelicsMode="inherit"};Roles.Add(role);return role;
    }
    internal OrdinaryStartChoice Resolve(string role,bool equipment,bool randomCareer)
    {
        var local=PerRole?Roles.FirstOrDefault(r=>r.Role==role):null;
        List<string>? Items(bool deck)
        {
            var source=local==null||local.Mode(deck)=="inherit"?Global:local;
            if(!equipment||source.Mode(deck)=="native")return null;
            if(source.Mode(deck)=="empty")return new List<string>();
            if(source.Mode(deck)!="replace"||source.Items(deck).Count==0)
                throw new InvalidOperationException("替换清单为空，请明确选择清空或沿用备战。");
            return source.Items(deck);
        }
        return new OrdinaryStartChoice(Career==""||Career=="?"&&!randomCareer?null:Career,Familiar==""?null:Familiar,Items(true),Items(false));
    }
}
// One transaction protects the two snapshots. A draft write never advances AppliedRevision.
[DataContract]
internal sealed class StartWorkspace
{
    [DataMember(Name="draft",IsRequired=true)] public StartProfile Draft=new();
    [DataMember(Name="applied",IsRequired=true)] public StartProfile Applied=new();
    [DataMember(Name="appliedRevision",IsRequired=true)] public long AppliedRevision;
    [DataMember(Name="pending",IsRequired=true)] public bool Pending;
    internal long Revision;
    internal bool Legacy;
    internal StartWorkspace Update(StartProfile? draft,bool apply,bool disable)
    {
        var next=new StartWorkspace{Revision=Revision,Draft=ConfiguredStartFile.Copy(draft??Draft),
            Applied=ConfiguredStartFile.Copy(Applied),AppliedRevision=AppliedRevision,Pending=Pending};
        if(apply||disable)
        {
            if(apply)next.Applied=ConfiguredStartFile.Copy(next.Draft);
            if(disable)next.Applied.Enabled=false;
            next.AppliedRevision=checked(AppliedRevision+1);next.Pending=false;
        }
        return next;
    }
}

internal sealed class ConfiguredStartFile
{
    private readonly ISystemFileApi files;
    private readonly IOperationApi operations;
    private readonly IScopeLifecycle scopes;
    private SystemFileId Id(string? name)=>new("ConfiguredStart",name==null?"Active":"Preset/"+name,scopes.LocalPlayer);
    private SystemFileId Workspace=>new("StartWorkspace","Personal",scopes.LocalPlayer);
    internal ConfiguredStartFile(ICoreSession session)
    {files=session.GetService<ISystemFileApi>().Value;operations=session.GetService<IOperationApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;}
    internal static string Encode<T>(T value)
    {
        using var output=new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(output,value);
        return Encoding.UTF8.GetString(output.ToArray());
    }
    private static T Decode<T>(string json)
    {
        using var input=new MemoryStream(Encoding.UTF8.GetBytes(json));
        return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(input)!;
    }
    internal static StartProfile Copy(StartProfile value)=>Decode<StartProfile>(Encode(value));
    private static void Validate(StartProfile model)
    {
        if(model==null||model.Global==null||model.Roles==null||model.Roles.Any(r=>r==null||string.IsNullOrWhiteSpace(r.Role))||
            model.Roles.Select(r=>r.Role).Distinct(StringComparer.Ordinal).Count()!=model.Roles.Count)
            throw new SerializationException("角色开局配置损坏，原件已保留。");
        model.Labels??=new();model.Career??="";model.Familiar??="";
        if(model.Labels.Any(v=>v==null||v.Id==null||v.Name==null||v.Source==null||v.Pack==null))
            throw new SerializationException("开局条目来源记录无法读取。");
        foreach(var slot in model.Roles.Prepend(model.Global))
            if(slot.Cards==null||slot.Relics==null||slot.Cards.Any(s=>s==null)||slot.Relics.Any(s=>s==null)||
                !Valid(slot.CardsMode)||!Valid(slot.RelicsMode))throw new SerializationException("卡组或遗物的配置来源无效。");
        bool Valid(string kind)=>kind is "native" or "inherit" or "empty" or "replace";
    }
    private Result<T> Read<T>(SystemFileId id,Func<string,long,T> parse)
    {
        var file=files.OpenSystemFile(id,true);
        if(!file.IsSuccess)return Result<T>.Failure(file.Error);
        try
        {
            var data=files.ReadSystemFile(file.Value);if(!data.IsSuccess)return Result<T>.Failure(data.Error);
            return Result<T>.Success(parse(data.Value.Json,data.Value.Revision.Value));
        }
        catch(Exception ex){return Result<T>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
    }
    internal Result<StartProfile> ReadPreset(string name)=>ReadProfile(name);
    private Result<StartProfile> ReadProfile(string? name)=>Read(Id(name),(json,revision)=>
    {
        var model=Decode<StartProfile>(json);Validate(model);model.Revision=revision;return model;
    });
    internal Result<StartWorkspace> Load()
    {
        if(!scopes.HasLocalPlayer)return Result<StartWorkspace>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        var data=Read(Workspace,(json,revision)=>
        {
            var state=Decode<StartWorkspace>(json);Validate(state.Draft);Validate(state.Applied);
            if(state.AppliedRevision<0||state.Applied.Enabled&&(state.AppliedRevision==0||state.Pending))
                throw new SerializationException("生效版本记录无法核对，请检查原件。");
            state.Revision=revision;return state;
        });
        if(data.IsSuccess||data.Error.FieldPath!="systemFile.missing")return data;
        var old=ReadProfile(null);
        if(!old.IsSuccess)return old.Error.FieldPath=="systemFile.missing"?Result<StartWorkspace>.Success(new StartWorkspace()):Result<StartWorkspace>.Failure(old.Error);
        return Result<StartWorkspace>.Success(new StartWorkspace{Legacy=true,Draft=old.Value,Pending=old.Value.Enabled});
    }
    internal Result<Unit> SavePreset(ScopeRef scope,StartProfile model,string name,long revision)=>
        Save(scope,Id(name),Encode(model),revision,_=>{});
    internal Result<Unit> Save(ScopeRef scope,StartWorkspace model)=>
        Save(scope,Workspace,Encode(model),model.Revision,next=>{model.Revision=next;model.Legacy=false;});
    private Result<Unit> Save(ScopeRef scope,SystemFileId id,string json,long expected,Action<long> success)
    {
        var file=files.OpenSystemFile(id);
        if(!file.IsSuccess&&file.Error.FieldPath=="systemFile.missing"&&expected==0)file=files.CreateSystemFile(id,json);
        if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
        try
        {
            var current=files.ReadSystemFile(file.Value);if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
            if(current.Value.Revision.Value!=expected)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"开局记录已经改变，请重新载入或另存预设。");
            var begun=operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.ConfigureStart"));
            if(!begun.IsSuccess)return Result<Unit>.Failure(begun.Error);
            var tx=begun.Value.Transaction!;var step=files.SaveSystemFile(tx,file.Value,current.Value.Revision,json);
            if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(step.Error);}
            var committed=operations.Commit(tx);
            if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
            if(committed.Value.Status!=OperationStatus.Committed)return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,committed.Value.Reason);
            var after=files.ReadSystemFile(file.Value);if(!after.IsSuccess)return Result<Unit>.Failure(after.Error);
            success(after.Value.Revision.Value);return Result<Unit>.Success(Unit.Value);
        }
        finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
    }
}
