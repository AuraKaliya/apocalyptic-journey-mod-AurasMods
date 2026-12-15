#nullable enable
using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Newtonsoft.Json;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed partial class Api
    {
        private Result<T> Mutate<T>(Func<string,Result<T>> action)
        {
            var health=access.CheckControl();
            if(!health.IsSuccess)return Result<T>.Failure(health.Error);
            if(!access.HasLocalPlayer)return Result<T>.Failure(CoreErrorCode.NotAuthorized,"No local archive perspective has been authenticated.");
            try{return action(access.LocalPlayer.Id);}
            catch(ArgumentException ex){return Result<T>.Failure(CoreErrorCode.InvalidInput,ex.Message);}
            catch(FileNotFoundException ex){return Result<T>.Failure(CoreErrorCode.SourceUnavailable,ex.Message);}
            catch(DirectoryNotFoundException ex){return Result<T>.Failure(CoreErrorCode.SourceUnavailable,ex.Message);}
            catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||ex is OverflowException||ex is InvalidOperationException)
            {return Result<T>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        }

        public Result<RecordInfo> SetRecordFavorite(string recordId,bool favorite)=>Mutate(owner=>
        {
            if(string.IsNullOrWhiteSpace(recordId)||recordId.Length>150)throw new ArgumentException("Invalid record identity.");
            var view=service.store.Resolve(owner,recordId);
            var marks=service.store.Favorites(owner);
            marks.RequireReadable();
            if(marks.SetRecord(recordId,favorite))service.store.SaveFavorites(owner,marks);
            var info=view.Info;
            info.Favorite=marks.IsRecordFavorite(recordId);
            info.HasFavorites=marks.HasFavorites(recordId);
            return Result<RecordInfo>.Success(info);
        });

        public Result<RecordInfo> SetBattleFavorite(string recordId,string battleId,bool favorite)=>Mutate(owner=>
        {
            if(string.IsNullOrWhiteSpace(recordId)||recordId.Length>150)throw new ArgumentException("Invalid record identity.");
            if(string.IsNullOrWhiteSpace(battleId)||battleId.Length>150)throw new ArgumentException("Invalid battle identity.");
            var view=service.store.Resolve(owner,recordId);
            long head=view.Info.LastSequence;
            bool exists=view.Book.Facts.Values.Any(entry=>entry.Fact.Sequence<=head&&entry.Fact.BattleId==battleId&&
                entry.Fact.Kind is RecordEventKind.BattleOpened or RecordEventKind.BattleResult or RecordEventKind.BattleClosed);
            if(!exists)throw new FileNotFoundException("The selected battle is not present in this record.");
            var marks=service.store.Favorites(owner);
            marks.RequireReadable();
            if(marks.SetBattle(recordId,battleId,favorite))service.store.SaveFavorites(owner,marks);
            var info=view.Info;
            info.Favorite=marks.IsRecordFavorite(recordId);
            info.HasFavorites=marks.HasFavorites(recordId);
            return Result<RecordInfo>.Success(info);
        });

        public Result<Unit> DeleteRecord(string recordId,bool deleteFavorites=false)=>Mutate(owner=>DeleteRecordCore(owner,recordId,deleteFavorites));

        public Result<RecordRetentionInfo> ReadRetention()=>Query(_=>service.ReadRetentionInfo());

        public Result<Unit> EnforceRetention()=>Mutate(_=>service.ApplyRetention(true));

        private Result<Unit> DeleteRecordCore(string owner,string recordId,bool deleteFavorites)
        {
            if(string.IsNullOrWhiteSpace(recordId)||recordId.Length>150)throw new ArgumentException("Invalid record identity.");
            string adventure=service.store.AdventureOf(owner,recordId);
            var view=service.store.Resolve(owner,recordId);
            var canonical=service.store.Resolve(owner,adventure);
            if(view.Info.Temporary||service.IsTemporaryRecord(view.Book))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"临时本场统计不属于持久记录，不能删除。");
            var related=service.store.RelatedIds(owner,adventure);
            var marks=service.store.Favorites(owner);
            marks.RequireReadable();
            bool favorite=false;
            foreach(string id in related)
                if(marks.IsRecordFavorite(id)||marks.HasFavorites(id)){favorite=true;break;}
            if(favorite&&!deleteFavorites)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"该记录包含收藏内容；默认保留收藏，请先取消收藏，或明确选择一并删除。");
            if(service.InUse(canonical.Book))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"该记录正在记录、封存或使用中，暂时不能删除。");
            RecordHistory.DeleteAdventure(service.store,owner,adventure,service.log);
            service.store.Evict(canonical.Book);
            bool changed=false;
            foreach(string id in related)changed|=marks.RemoveRecord(id);
            if(changed)service.store.SaveFavorites(owner,marks);
            Diag.For(service.log,"records.deleted")?.Write(("record",recordId),("adventure",adventure),("favorites",deleteFavorites));
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
