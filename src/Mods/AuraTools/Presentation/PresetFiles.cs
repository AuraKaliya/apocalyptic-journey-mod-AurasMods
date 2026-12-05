using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml.Linq;
using AuraTools.Storage;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;

namespace AuraTools.Presentation
{
    internal sealed class PresetFiles
    {
        [DataContract] private sealed class Document
        {
            [DataMember(Name="format")] public string Format="AuraTools.Preset";
            [DataMember(Name="schemaVersion")] public int Version=1;
            [DataMember(Name="presetId")] public string Id="";
            [DataMember(Name="modules")] public Module[] Modules=Array.Empty<Module>();
        }
        [DataContract] private sealed class Module
        {
            [DataMember(Name="moduleId")] public string Id="AuraTools.Settings";
            [DataMember(Name="payload")] public Data Payload=new Data();
        }
        [DataContract] private sealed class Data { [DataMember(Name="settings")] public Item[] Settings=Array.Empty<Item>(); }
        [DataContract] private sealed class Item
        { [DataMember(Name="key")] public string Key=""; [DataMember(Name="valueJson",EmitDefaultValue=false)] public string? Value; }
        private readonly ISystemFileApi files;
        private readonly IScopeLifecycle scopes;
        private readonly IOperationApi operations;
        internal PresetFiles(ICoreSession session)
        { files=session.GetService<ISystemFileApi>().Value; scopes=session.GetService<IScopeLifecycle>().Value; operations=session.GetService<IOperationApi>().Value; }
        private SystemFileId Id(string name)=>new SystemFileId("Preset",name,scopes.LocalPlayer);
        internal static string MergeSettings(string previous,string incoming)
        {
            var document=LegacySettings.Read(previous);
            var replacement=LegacySettings.Read(incoming).Element("modules")!.Elements().Single();
            var modules=document.Element("modules")!;
            var own=modules.Elements().SingleOrDefault(m=>(string?)m.Element("moduleId")=="AuraTools.Settings");
            if(own==null)modules.Add(new XElement(replacement));
            else
            {
                if(!LegacyPresetReader.ReadsSettings(own))throw new NotSupportedException("同名预设的设置模块需要更高版本才能写入，请另存为新名称。");
                var payload=own.Element("payload")!;
                var settings=replacement.Element("payload")!.Element("settings")!;
                var previousSettings=payload.Element("settings");
                if(previousSettings==null)payload.Add(new XElement(settings));
                else previousSettings.ReplaceWith(new XElement(settings));
            }
            return LegacySettings.Write(document);
        }
        internal Result<string> Load(string name)
        {
            var opened=files.OpenSystemFile(Id(name),true);
            if(!opened.IsSuccess)return Result<string>.Failure(opened.Error);
            try
            {
                var data=files.ReadSystemFile(opened.Value);
                return data.IsSuccess?Result<string>.Success(data.Value.Json):Result<string>.Failure(data.Error);
            }
            finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.RequireClean);}
        }
        internal Result<Unit> Save(string name,PresetData preset,ScopeRef scope)
        {
            if(string.IsNullOrWhiteSpace(name))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请填写预设名。");
            using var buffer=new MemoryStream();
            var payload=new Data{Settings=preset.Items.Select(i=>new Item{Key=i.Key,Value=i.ValueJson}).ToArray()};
            new DataContractJsonSerializer(typeof(Document)).WriteObject(buffer,new Document{Id=name,Modules=new[]{new Module{Payload=payload}}});
            string json=Encoding.UTF8.GetString(buffer.ToArray());
            var file=files.OpenSystemFile(Id(name));
            if(!file.IsSuccess && file.Error.Code==CoreErrorCode.SourceUnavailable)file=files.CreateSystemFile(Id(name),json);
            if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
            try
            {
                var snapshot=files.ReadSystemFile(file.Value);
                if(!snapshot.IsSuccess)return Result<Unit>.Failure(snapshot.Error);
                string merged;
                try{merged=MergeSettings(snapshot.Value.Json,json);}
                catch(NotSupportedException e){return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion,e.Message);}
                var begin=operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.SavePreset"));
                if(!begin.IsSuccess)return Result<Unit>.Failure(begin.Error);
                var tx=begin.Value.Transaction!;
                var step=files.SaveSystemFile(tx,file.Value,snapshot.Value.Revision,merged);
                if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(step.Error);}
                var receipt=operations.Commit(tx);
                if(!receipt.IsSuccess)return Result<Unit>.Failure(receipt.Error);
                return receipt.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):
                    Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"预设操作 "+receipt.Value.Operation+" 尚未提交。"+receipt.Value.Reason);
            }
            finally{files.CloseSystemFile(file.Value,DirtyFilePolicy.Discard);}
        }
    }
}
