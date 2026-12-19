#nullable enable
using System;
using System.IO;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.State.Files;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api:IWorkshopRecoveryApi
    {
        private string DamagePath(string resource,bool editor)=>
            AtomicFileStore.Resolve(owner.storageRoot,SystemFileStore.Relative(owner.storage.Provider.Value,
                new SystemFileId(editor?WorkshopFiles.Editor:WorkshopFiles.Draft,resource,access.LocalPlayer)));

        // A failure to acquire a file is not evidence that the document is corrupt.
        private static bool Malformed(Exception error)=>Recoverable(error)&&error is not UnauthorizedAccessException&&
            (error is not IOException||error is InvalidDataException);

        public Result<CardDamage?> InspectDamage(string localId)=>Run(false,()=>
        {
            if(!access.HasLocalPlayer||!CatalogRules.Identifier(localId))
                return Result<CardDamage?>.Failure(CoreErrorCode.NotAuthorized,"请重新选择本机作品。");
            var id=WorkFormat.Id(access.Provider,access.LocalPlayer,WorkKind.Card,localId);
            var catalog=owner.files.Open(WorkshopFiles.Index,"library");
            if(!catalog.IsSuccess)return Result<CardDamage?>.Failure(catalog.Error);
            using var index=catalog.Value;
            if(Entries(index,"drafts")[id.ToString()] is not JObject row||(string?)row["local"]!=localId||
                (string?)row["provider"]!=access.Provider.Value||(string?)row["kind"]!="Card")
                return Result<CardDamage?>.Failure(CoreErrorCode.NotAuthorized,"作品不在本人的作品库。");
            Result<CardDamage?> Broken(bool editor)
            {
                string hash=AtomicFileStore.Fingerprint(DamagePath(id.LocalId,editor));
                return Result<CardDamage?>.Success(new CardDamage(localId,id.ToString(),AtomicFileStore.Key(row.ToString())+hash,editor,hash.Length==0));
            }
            WorkDraft saved;
            try
            {
                var original=owner.OpenDraft(access,WorkKind.Card,localId,false);
                if(!original.IsSuccess)return WorkshopFiles.Missing(original.Error)||original.Error.Code==CoreErrorCode.InvalidInput?
                    Broken(false):Result<CardDamage?>.Failure(original.Error);
                saved=original.Value;
            }
            catch(Exception error)when(Malformed(error)){return Broken(false);}
            try
            {
                var editing=owner.files.Open(WorkshopFiles.Editor,id.LocalId);
                if(!editing.IsSuccess)return WorkshopFiles.Missing(editing.Error)?Result<CardDamage?>.Success(null):
                    editing.Error.Code==CoreErrorCode.InvalidInput?Broken(true):Result<CardDamage?>.Failure(editing.Error);
                using var editor=editing.Value;
                if((bool?)editor.Data["active"]==true)
                {
                    var ledger=new WorkEditorLedger(WorkKind.Card,editor.Data);
                    ledger.Check(saved);ledger.State(saved,editor.Revision);
                }
                else if(editor.Data["active"]?.Type!=JTokenType.Boolean)return Broken(true);
            }
            catch(Exception error)when(Malformed(error)){return Broken(true);}
            return Result<CardDamage?>.Success(null);
        });

        private string Recheck(CardDamage damage,bool editor)
        {
            if(damage==null||damage.EditorOnly!=editor||InspectDamage(damage.LocalId) is not {IsSuccess:true,Value:{} fresh}||
                fresh.Resource!=damage.Resource||fresh.EditorOnly!=editor||fresh.Stamp!=damage.Stamp)
                throw new InvalidDataException("作品或异常记录已变化，请重新读取。");
            return WorkFormat.Id(access.Provider,access.LocalPlayer,WorkKind.Card,damage.LocalId).LocalId;
        }

        public Result<string> BackupDamage(CardDamage damage)=>Run(true,()=>
        {
            if(damage==null)throw new InvalidDataException("未选择异常记录。");
            var name=Recheck(damage,damage.EditorOnly);
            using var input=File.OpenRead(DamagePath(name,damage.EditorOnly));
            var digest=FileFingerprint.Sha256(input);
            if(!damage.Stamp.EndsWith(digest,StringComparison.Ordinal))
                throw new InvalidDataException("原件已变化，请重新读取。");
            return Result<string>.Success(WorkshopExchangeFiles.Backup(owner.exportRoot,access.Provider.Value,access.LocalPlayer.Id,input,digest));
        });
        public Result<WorkEditSession> CopySaved(CardDamage damage)=>Run(true,()=>
        {
            Recheck(damage,true);
            var saved=owner.OpenDraft(access,WorkKind.Card,damage.LocalId,false);
            if(!saved.IsSuccess)return Result<WorkEditSession>.Failure(saved.Error);
            return NewCopy(saved.Value.Content);
        });

        public Result<Unit> RemoveDamage(CardDamage damage)=>Run(true,()=>
        {
            var key=Recheck(damage,false);
            var catalog=owner.files.Open(WorkshopFiles.Index,"library",true);
            if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
            using var index=catalog.Value;
            if(Entries(index,"drafts")[damage.Resource] is not JObject row||
                AtomicFileStore.Key(row.ToString())+AtomicFileStore.Fingerprint(DamagePath(key,false))!=damage.Stamp||
                !Entries(index,"drafts").Remove(damage.Resource))throw new InvalidDataException("作品记录已变化，请重新读取。");
            // Preserve raw bytes for recovery, even when the document envelope itself is unreadable.
            var recent=owner.files.Open(WorkshopFiles.Recent,RecentKey(WorkKind.Card),true);
            if(!recent.IsSuccess)return WorkshopFiles.Missing(recent.Error)?owner.files.Commit("RemoveDamaged",index):Result<Unit>.Failure(recent.Error);
            using var pointer=recent.Value;
            if((string?)pointer.Data["resource"]!=damage.Resource)return owner.files.Commit("RemoveDamaged",index);
            pointer.Data.RemoveAll();
            return owner.files.Commit("RemoveDamaged",index,pointer);
        });
    }
}
