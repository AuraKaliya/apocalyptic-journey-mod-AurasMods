using System;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Replay.LegacyV17;
using Aura.Core.Replay.LegacyV17.Movies;
using UnityEngine;

namespace Aura.Core.Replay;

internal sealed partial class ReplayService
{
    private sealed partial class Api
    {
        private static V17MovieStore Store(V17Timeline document) => new(Application.dataPath,document.Document.Header.RecordId,
            document.OriginalRoot,document.Document.Header.PerspectivePlayerId);
        private bool SamePlayer(PlaybackSession session,Player expected)
        {var live=Find(session);return live.IsSuccess&&ReferenceEquals(live.Value,expected);}
        public Result<IDisposable> ListV17Movies(PlaybackSession session,Action<Result<HistoricalReplayMovieList>> completed)
        {
            var live=Find(session,true);if(!live.IsSuccess)return Result<IDisposable>.Failure(live.Error);
            var player=live.Value;
            if(player.Historical==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"只能查询这份 V17 原战斗登记的录像。");
            var store=Store(player.Historical);
            var work=BeginHistory(store.List,rows=>
            {
                if(!SamePlayer(session,player))throw new OperationCanceledException("原回放已经关闭。");
                player.Movies=rows;return rows;
            },completed);
            if(work.IsSuccess)player.MovieRead=work.Value;
            return work;
        }
        public Result<IDisposable> OpenV17Movie(PlaybackSession session,HistoricalReplayMovie original,Action<Result<HistoricalMoviePlayback>> completed)
        {
            var live=Find(session,true);if(!live.IsSuccess)return Result<IDisposable>.Failure(live.Error);
            var player=live.Value;
            if(original==null||player.Historical==null||player.Movies==null||!System.Linq.Enumerable.Contains(player.Movies.Items,original))
                return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"请选取本会话本人目录里的已登记录像。");
            var store=Store(player.Historical);var pin=new V17MoviePin();
            var work=BeginHistory(()=>pin.Verify(store,original),_ignored=>
            {
                if(!SamePlayer(session,player))throw new OperationCanceledException("原回放已经关闭。");
                // Prepare can finish synchronously. The original authenticated session must still be live at the decoder callback.
                var next=new V17OriginalMovie(original,pin.Take(),()=>SamePlayer(session,player),service.clock.ElapsedMilliseconds);
                player.Pause();player.Movie?.Dispose();player.Movie=next;
                Diag.For(service.log, "replay.v17-movie-open")?.Write(
                    ("record", player.Historical.Document.Header.RecordId), ("player", session.Perspective), ("media", original.Id),
                    ("sha256", original.Sha256));
                return next.Session;
            },completed,pin.Dispose);
            if(work.IsSuccess)player.MovieRead=work.Value;else pin.Dispose();
            return work;
        }
        private Result<V17OriginalMovie> OriginalMovie(PlaybackSession session,HistoricalMoviePlayback original,bool write=false)
        {
            var live=Find(session,write);if(!live.IsSuccess)return Result<V17OriginalMovie>.Failure(live.Error);
            return live.Value.Movie is V17OriginalMovie view&&ReferenceEquals(view.Session,original)?Result<V17OriginalMovie>.Success(view):
                Result<V17OriginalMovie>.Failure(CoreErrorCode.ScopeClosed,"该原录像已经关闭、换片或属于另一会话。");
        }
        public Result<HistoricalMovieStatus> GetV17MovieStatus(PlaybackSession session,HistoricalMoviePlayback movie)
        {var view=OriginalMovie(session,movie);return view.IsSuccess?Result<HistoricalMovieStatus>.Success(view.Value.Status):Result<HistoricalMovieStatus>.Failure(view.Error);}
        public Result<ViewBitmap> GetV17MoviePicture(PlaybackSession session,HistoricalMoviePlayback movie)
        {
            var view=OriginalMovie(session,movie);if(!view.IsSuccess)return Result<ViewBitmap>.Failure(view.Error);
            try{return Result<ViewBitmap>.Success(view.Value.Picture());}
            catch(Exception e){return Result<ViewBitmap>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        public Result<Unit> SetV17MoviePlayback(PlaybackSession session,HistoricalMoviePlayback movie,bool playing,bool muted)
        {
            var view=OriginalMovie(session,movie,true);if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);
            try{if(playing)players[session].Pause();view.Value.Control(playing,muted);return Result<Unit>.Success(Unit.Value);}
            catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        public Result<Unit> SeekV17Movie(PlaybackSession session,HistoricalMoviePlayback movie,long milliseconds)
        {
            var view=OriginalMovie(session,movie,true);if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);
            try{view.Value.Seek(milliseconds);return Result<Unit>.Success(Unit.Value);}
            catch(Exception e){return Result<Unit>.Failure(e is ArgumentOutOfRangeException?CoreErrorCode.InvalidInput:CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        public Result<IDisposable> ObserveV17Movie(PlaybackSession session,HistoricalMoviePlayback movie,Action<HistoricalMovieStatus> listener)
        {var view=OriginalMovie(session,movie);return view.IsSuccess?Listen(view.Value.Listeners,listener):Result<IDisposable>.Failure(view.Error);}
        public Result<Unit> CloseV17Movie(PlaybackSession session,HistoricalMoviePlayback movie)
        {
            var view=OriginalMovie(session,movie,true);if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);
            players[session].Movie=null;view.Value.Dispose();return Result<Unit>.Success(Unit.Value);
        }
    }
}
