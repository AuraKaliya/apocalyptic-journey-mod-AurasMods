using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage
{
    internal sealed class OrdinaryStartPresets
    {
        [DataContract] private sealed class Data
        {
            [DataMember(Name="career")] public string Career="";
            [DataMember(Name="familiar")] public string Familiar="";
            [DataMember(Name="replaceDeck")] public bool ReplaceDeck;
            [DataMember(Name="replaceRelics")] public bool ReplaceRelics;
            [DataMember(Name="cards")] public string[] Cards=Array.Empty<string>();
            [DataMember(Name="relics")] public string[] Relics=Array.Empty<string>();
        }
        private readonly ISystemFileApi files;
        private readonly IOperationApi operations;
        private readonly IScopeLifecycle scopes;
        internal OrdinaryStartPresets(ICoreSession session)
        {files=session.GetService<ISystemFileApi>().Value;operations=session.GetService<IOperationApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;}
        private SystemFileId Id(string name)=>new SystemFileId("OrdinaryStartPreset",name,scopes.LocalPlayer);
        internal Result<OrdinaryStartChoice> Load(string name)
        {
            var open=files.OpenSystemFile(Id(name),true);if(!open.IsSuccess)return Result<OrdinaryStartChoice>.Failure(open.Error);
            try{
                var read=files.ReadSystemFile(open.Value);if(!read.IsSuccess)return Result<OrdinaryStartChoice>.Failure(read.Error);
                using var input=new MemoryStream(Encoding.UTF8.GetBytes(read.Value.Json));
                var doc=(Data)new DataContractJsonSerializer(typeof(Data)).ReadObject(input)!;
                if(doc==null||doc.ReplaceDeck&&doc.Cards==null||doc.ReplaceRelics&&doc.Relics==null)
                    return Result<OrdinaryStartChoice>.Failure(CoreErrorCode.InvalidInput,"开局预设缺少已启用的卡组或遗物清单。");
                return Result<OrdinaryStartChoice>.Success(new OrdinaryStartChoice(string.IsNullOrEmpty(doc.Career)?null:doc.Career,
                    string.IsNullOrEmpty(doc.Familiar)?null:doc.Familiar,doc.ReplaceDeck?doc.Cards:null,doc.ReplaceRelics?doc.Relics:null));
            }catch(Exception e){return Result<OrdinaryStartChoice>.Failure(CoreErrorCode.InvalidInput,e.GetBaseException().Message);}
            finally{files.CloseSystemFile(open.Value,DirtyFilePolicy.RequireClean);}
        }
        internal Result<Unit> Save(ScopeRef scope,string name,OrdinaryStartChoice choice)
        {
            var data=new Data{Career=choice.Career??"",Familiar=choice.Familiar??"",ReplaceDeck=choice.Deck!=null,ReplaceRelics=choice.Relics!=null,
                Cards=choice.Deck?.ToArray()??Array.Empty<string>(),Relics=choice.Relics?.ToArray()??Array.Empty<string>()};
            using var buffer=new MemoryStream();new DataContractJsonSerializer(typeof(Data)).WriteObject(buffer,data);
            string json=Encoding.UTF8.GetString(buffer.ToArray());
            var file=files.OpenSystemFile(Id(name));
            if(!file.IsSuccess&&file.Error.Code==CoreErrorCode.SourceUnavailable)file=files.CreateSystemFile(Id(name),json);
            if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
            try{
                var read=files.ReadSystemFile(file.Value);if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
                var request=operations.BeginOperation(new OperationRequest(scope,"ordinary-preset/"+Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.OrdinaryPreset"));
                if(!request.IsSuccess)return Result<Unit>.Failure(request.Error);
                var tx=request.Value.Transaction!;var step=files.SaveSystemFile(tx,file.Value,read.Value.Revision,json);
                if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(step.Error);}
                var receipt=operations.Commit(tx);if(!receipt.IsSuccess)return Result<Unit>.Failure(receipt.Error);
                return receipt.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,receipt.Value.Reason);
            }finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
        }
    }
}
