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
internal sealed class StartProfile
{
    [DataMember(Name="enabled")] public bool Enabled;
    [DataMember(Name="perRole")] public bool PerRole;
    [DataMember(Name="career")] public string Career="";
    [DataMember(Name="familiar")] public string Familiar="";
    [DataMember(Name="global")] public StartLoadout Global=new();
    [DataMember(Name="roles")] public List<StartLoadout> Roles=new();
    internal long Revision;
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
            return source.Items(deck);
        }
        return new OrdinaryStartChoice(Career==""||Career=="?"&&!randomCareer?null:Career,Familiar==""?null:Familiar,Items(true),Items(false));
    }
}
internal sealed class ConfiguredStartFile
{
    private readonly ISystemFileApi files;
    private readonly IOperationApi operations;
    private readonly IScopeLifecycle scopes;
    private SystemFileId Id(string? name)=>new("ConfiguredStart",name==null?"Active":"Preset/"+name,scopes.LocalPlayer);
    private static readonly DataContractJsonSerializer Codec=new(typeof(StartProfile));
    internal ConfiguredStartFile(ICoreSession session)
    {files=session.GetService<ISystemFileApi>().Value;operations=session.GetService<IOperationApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;}
    internal Result<StartProfile> Read(string? name=null)
    {
        if(!scopes.HasLocalPlayer)return Result<StartProfile>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        var file=files.OpenSystemFile(Id(name),true);
        if(!file.IsSuccess)return name==null&&file.Error.FieldPath=="systemFile.missing"?Result<StartProfile>.Success(new StartProfile()):Result<StartProfile>.Failure(file.Error);
        try
        {
            var data=files.ReadSystemFile(file.Value);if(!data.IsSuccess)return Result<StartProfile>.Failure(data.Error);
            using var input=new MemoryStream(Encoding.UTF8.GetBytes(data.Value.Json));
            var model=(StartProfile)Codec.ReadObject(input)!;
            if(model==null||model.Global==null||model.Roles==null||model.Roles.Any(r=>r==null||string.IsNullOrWhiteSpace(r.Role))||
                model.Roles.Select(r=>r.Role).Distinct(StringComparer.Ordinal).Count()!=model.Roles.Count)
                throw new SerializationException("角色开局配置损坏。");
            foreach(var slot in model.Roles.Prepend(model.Global))
                if(slot.Cards==null||slot.Relics==null||!Valid(slot.CardsMode)||!Valid(slot.RelicsMode))
                    throw new SerializationException("卡组或遗物的配置来源无效。");
            bool Valid(string kind)=>kind is "native" or "inherit" or "empty" or "replace";
            model.Revision=data.Value.Revision.Value;return Result<StartProfile>.Success(model);
        }
        catch(Exception ex){return Result<StartProfile>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
    }
    internal Result<Unit> Save(ScopeRef scope,StartProfile model,string? name=null)
    {
        using var output=new MemoryStream();Codec.WriteObject(output,model);var json=Encoding.UTF8.GetString(output.ToArray());
        var file=files.OpenSystemFile(Id(name));
        if(!file.IsSuccess&&file.Error.FieldPath=="systemFile.missing"&&(name!=null||model.Revision==0))file=files.CreateSystemFile(Id(name),json);
        if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
        try
        {
            var current=files.ReadSystemFile(file.Value);if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
            if(name==null&&current.Value.Revision.Value!=model.Revision)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人开局方案已经改变，请重新打开。");
            var begun=operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.ConfigureStart"));
            if(!begun.IsSuccess)return Result<Unit>.Failure(begun.Error);
            var tx=begun.Value.Transaction!;var step=files.SaveSystemFile(tx,file.Value,current.Value.Revision,json);
            if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(step.Error);}
            var committed=operations.Commit(tx);
            if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
            if(committed.Value.Status!=OperationStatus.Committed)return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,committed.Value.Reason);
            var after=files.ReadSystemFile(file.Value);if(!after.IsSuccess)return Result<Unit>.Failure(after.Error);
            if(name==null)model.Revision=after.Value.Revision.Value;return Result<Unit>.Success(Unit.Value);
        }
        finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
    }
}
