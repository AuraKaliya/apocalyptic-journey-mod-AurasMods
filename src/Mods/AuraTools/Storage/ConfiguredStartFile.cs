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
    [DataMember(Name="perRole")] public bool PerRole;
    [DataMember(Name="global")] public StartLoadout Global=new();
    [DataMember(Name="roles")] public List<StartLoadout> Roles=new();
    [DataMember(Name="labels")] public List<StartLabel> Labels=new();
    // Preview metadata travels only with a selected document, never with the editable or applied copy.
    internal string PresetName="",PresetRole="";
    [OnDeserializing]
    private void ResetPreview(StreamingContext context){PresetName="";PresetRole="";}
    internal Dictionary<(StartSlot Slot,string Id),string>? Problems;
    internal string Reason(StartSlot slot,string id,string fallback)=>Problems!=null&&Problems.TryGetValue((slot,id),out var reason)?reason:fallback;
    internal StartLabel? Label(StartSlot slot,string id)=>Labels.FirstOrDefault(item=>item.Kind==slot.ToString()&&item.Id==id);
    internal IEnumerable<(StartSlot Slot,string Id)> References()
    {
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
    internal OrdinaryStartChoice Resolve(string role,Func<StartSlot,string,bool> available)
    {
        var local=PerRole?Roles.FirstOrDefault(r=>r.Role==role):null;
        IReadOnlyList<string>? Items(bool deck)
        {
            var source=local==null||local.Mode(deck)=="inherit"?Global:local;
            if(source.Mode(deck)=="native")return null;
            if(source.Mode(deck)=="empty")return Array.Empty<string>();
            if(source.Mode(deck)!="replace"||source.Items(deck).Count==0)
                throw new InvalidOperationException("替换清单为空，请明确选择清空或沿用备战。");
            var result=OpeningEquipment.Resolve(source.Items(deck),!deck,id=>available(deck?StartSlot.Deck:StartSlot.Relics,id));
            return result.Fallback?null:result.Items;
        }
        return new OrdinaryStartChoice(null,null,Items(true),Items(false));
    }
}
// One transaction protects the two snapshots. A draft write never advances AppliedRevision.
[DataContract]
internal sealed class StartWorkspace
{
    [DataMember(Name="draft",IsRequired=true)] public StartProfile Draft=new();
    [DataMember(Name="applied",IsRequired=true)] public StartProfile Applied=new();
    [DataMember(Name="appliedRevision",IsRequired=true)] public long AppliedRevision;
    internal long Revision;
    internal OwnerRef? Owner;
    internal StartWorkspace Update(StartProfile draft,bool apply)
    {
        return new StartWorkspace{Owner=Owner,Revision=Revision,Draft=ConfiguredStartFile.Copy(draft),
            Applied=ConfiguredStartFile.Copy(apply?draft:Applied),AppliedRevision=apply?checked(AppliedRevision+1):AppliedRevision};
    }
}

internal sealed partial class ConfiguredStartFile
{
    private readonly ISystemFileApi files;
    private readonly IOperationApi operations;
    private readonly IScopeLifecycle scopes;
    private readonly ISystemFileManagementApi? management;
    private SystemFileId Workspace=>new("StartWorkspace","Personal",scopes.LocalPlayer);
    internal ConfiguredStartFile(ICoreSession session)
    {
        files=session.GetService<ISystemFileApi>().Value;
        operations=session.GetService<IOperationApi>().Value;
        scopes=session.GetService<IScopeLifecycle>().Value;
        var service=session.GetService<ISystemFileManagementApi>();
        if(service.IsSuccess)management=service.Value;
    }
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
        model.Labels??=new();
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
    internal Result<StartWorkspace> Load()
    {
        if(!scopes.HasLocalPlayer)return Result<StartWorkspace>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        var data=Read(Workspace,(json,revision)=>
        {
            var state=Decode<StartWorkspace>(json);Validate(state.Draft);Validate(state.Applied);
            if(state.AppliedRevision<0||state.AppliedRevision>revision)
                throw new SerializationException("生效版本记录无法核对，请检查原件。");
            state.Revision=revision;state.Owner=scopes.LocalPlayer;return state;
        });
        return !data.IsSuccess&&data.Error.FieldPath=="systemFile.missing"
            ?Result<StartWorkspace>.Success(new StartWorkspace{Owner=scopes.LocalPlayer}):data;
    }
    internal Result<Unit> Save(ScopeRef scope,StartWorkspace model)
    {
        if(!scopes.HasLocalPlayer||!scopes.LocalPlayer.Equals(model.Owner))
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"本人档案已切换，请重新打开自定义开局。");
        return Save(scope,Workspace,Encode(model),model.Revision,next=>model.Revision=next);
    }
    private Result<Unit> Save(ScopeRef scope,SystemFileId id,string json,long expected,Action<long> success,SystemFileEntry? existing=null)
    {
        var file=expected==0?files.CreateSystemFile(id,json):files.OpenSystemFile(id);
        if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
        try
        {
            if(file.Value.IsReadOnly)return Result<Unit>.Failure(CoreErrorCode.Conflict,"这份开局记录正在被编辑，请稍后重试。");
            if(existing!=null)
            {
                // Verify the exact document generation under the writer lease. A deleted and
                // recreated preset can have the same name and revision as its predecessor.
                var checkedEntry=CheckEntry(scope,existing);
                if(!checkedEntry.IsSuccess)return checkedEntry;
            }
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
