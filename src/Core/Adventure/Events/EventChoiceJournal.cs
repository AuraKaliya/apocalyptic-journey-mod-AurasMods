using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Events
{
    internal enum EventRecovery { None, ExitOnly, EntryReady }

    // A page can contain several choices. The file per operation remains readable across restarts.
    internal sealed class EventChoiceJournal
    {
        private readonly string folder;
        internal EventChoiceJournal(string root) => folder=Path.Combine(root,"Events");

        // Short lookup keys for Windows Mono. Always compare the embedded identities as well.
        private static string Key(string save,OwnerRef player,string id) =>
            AtomicFileStore.Key(new JArray(save,player.Id,id).ToString(Formatting.None)).Substring(0,24);
        private static string FileName(string save,OwnerRef player,string page,string operation) =>
            Key(save,player,page)+"."+Key(save,player,operation)+".json";

        internal void Write(string save,EventChoiceReceipt receipt,bool entryReady=false)
        {
            string path=Path.Combine(folder,FileName(save,receipt.Player,receipt.PageId,receipt.Operation.Value));
            AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject {
                ["format"]=1,["save"]=save,["page"]=receipt.PageId,["player"]=receipt.Player.Id,
                ["operation"]=receipt.Operation.Value,["option"]=receipt.OptionId,["status"]=receipt.Status.ToString(),
                ["before"]=receipt.WalletBefore,["after"]=receipt.WalletAfter,["reason"]=receipt.Reason,
                ["entryReady"]=entryReady
            }.ToString()));
        }

        private static EventChoiceReceipt ReadFile(string path,string save,OwnerRef player,out bool entryReady)
        {
            var r=JObject.Parse(File.ReadAllText(path));
            string? page=(string?)r["page"],op=(string?)r["operation"],option=(string?)r["option"];
            if((int?)r["format"]!=1||(string?)r["save"]!=save||(string?)r["player"]!=player.Id||
               string.IsNullOrWhiteSpace(page)||string.IsNullOrWhiteSpace(op)||string.IsNullOrWhiteSpace(option)||
               Path.GetFileName(path)!=FileName(save,player,page!,op!)||
               !Enum.TryParse<EventChoiceState>((string?)r["status"],out var status)||status.ToString()!=(string?)r["status"]||
               !Enum.IsDefined(typeof(EventChoiceState),status))
                throw new InvalidDataException("Event journal identity or state mismatch.");
            entryReady=status==EventChoiceState.Submitted&&r["entryReady"]?.Type==JTokenType.Boolean&&(bool)r["entryReady"]!;
            return new EventChoiceReceipt(page!,option!,player,new OperationId(op!),status,
                (int)r["before"]!,(int)r["after"]!,(string?)r["reason"]??"");
        }

        // Never infer a live native counter, wallet or reward from a previous window's receipt.
        internal EventRecovery Inspect(EventPageModel model,OperationId? pending=null)
        {
            string prefix=Key(model.Save,model.Owner,model.Id)+".";
            var missing=new HashSet<string>(model.Continued,StringComparer.Ordinal);
            var recovery=EventRecovery.None;
            if(Directory.Exists(folder))
            {
                foreach(string path in Directory.EnumerateFiles(folder,prefix+"*.json"))
                {
                    var row=ReadFile(path,model.Save,model.Owner,out bool entryReady);
                    if(row.PageId!=model.Id||pending.HasValue&&row.Operation.Equals(pending.Value))
                        throw new InvalidDataException("Event operation already exists or belongs to another page.");
                    if(row.Status==EventChoiceState.Submitted&&missing.Remove(row.Operation.Value))continue;
                    if(row.Status!=EventChoiceState.Submitted&&row.Status!=EventChoiceState.NeedsReconciliation)
                        throw new InvalidDataException("Event choice cannot be resumed.");
                    // Restoring the final button of a one-shot page requires unambiguous proof.
                    recovery=entryReady&&recovery==EventRecovery.None?EventRecovery.EntryReady:EventRecovery.ExitOnly;
                }
            }
            if(missing.Count!=0)throw new InvalidDataException("A live event choice receipt is missing.");
            return recovery;
        }

        internal EventChoiceReceipt? Find(string save,OwnerRef player,OperationId op)
        {
            if(save.Length==0||!Directory.Exists(folder))return null;
            string? path=Directory.EnumerateFiles(folder,"*."+Key(save,player,op.Value)+".json").SingleOrDefault();
            if(path==null)return null;
            var row=ReadFile(path,save,player,out _);
            if(!row.Operation.Equals(op))throw new InvalidDataException("Event journal operation mismatch.");
            return row;
        }
    }
}
