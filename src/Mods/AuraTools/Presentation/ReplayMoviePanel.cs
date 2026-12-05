using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed class ReplayMoviePanel:IDisposable
{
    private readonly IHistoricalReplayMovieApi? source;
    private readonly Action refresh;
    private PlaybackSession? battle;
    private HistoricalReplayMovieList? list;
    private HistoricalMoviePlayback? movie;
    private IDisposable? pending,watch;
    private string message="";
    private int page;
    internal bool Available=>source!=null;
    internal bool Active=>battle!=null;
    internal ReplayMoviePanel(IReplayApi api,Action repaint){source=api as IHistoricalReplayMovieApi;refresh=repaint;}
    private void Show(Result<Unit> result){if(!result.IsSuccess)message=result.Error.Message;refresh();}
    internal void Open(PlaybackSession session)
    {
        Dispose();battle=session;
        var work=source!.ListV17Movies(session,result=>
        {
            if(!ReferenceEquals(session,battle))return;
            pending=null;
            if(result.IsSuccess){list=result.Value;message="";}else message=result.Error.Message;
            refresh();
        });
        if(work.IsSuccess){pending=work.Value;message="正在核对原战斗与本人录像目录…";}else message=work.Error.Message;
        refresh();
    }
    private void Play(HistoricalReplayMovie item)
    {
        var original=battle!;
        var work=source!.OpenV17Movie(original,item,result=>
        {
            if(!ReferenceEquals(original,battle))return;
            pending=null;
            if(!result.IsSuccess)message=result.Error.Message;
            else
            {
                movie=result.Value;message="";
                var observed=source.ObserveV17Movie(original,movie,_=>refresh());
                if(observed.IsSuccess)watch=observed.Value;else message=observed.Error.Message;
            }
            refresh();
        });
        if(work.IsSuccess){pending=work.Value;message="正在读取完整 MP4 并核对原 SHA-256…";}else message=work.Error.Message;
        refresh();
    }
    private static string Time(long ms)=>TimeSpan.FromMilliseconds(ms).ToString(ms>=3600000?@"hh\:mm\:ss":@"mm\:ss",CultureInfo.InvariantCulture);
    private static string Origin(HistoricalReplayMovie movie)=>movie.Origin switch
    {HistoricalMovieOrigin.OriginalExport=>"原版导出",HistoricalMovieOrigin.NormalizedImport=>"本人库导入",_=>"本人库登记"};
    internal void Render(List<ViewComponent> rows,Dictionary<string,Action<string?>> actions,Action<string> label,Action<string,string,Action> button)
    {
        var session=battle!;var original=movie;
        label("本人旧库登记的 MP4");
        if(original!=null)
        {
            var read=source!.GetV17MovieStatus(session,original);
            if(!read.IsSuccess)label(read.Error.Message);
            else
            {
                var state=read.Value;var info=original.Movie;
                label(Origin(info)+"　"+info.Width+" × "+info.Height+"　"+Time(state.Milliseconds)+" / "+Time(info.DurationMilliseconds));
                if(state.Phase==HistoricalMoviePhase.Failed)label("原录像播放失败　"+state.Reason);
                else
                {
                    var image=source.GetV17MoviePicture(session,original);
                    if(image.IsSuccess)rows.Add(new ViewComponent("OriginalMovieImage",image.Value,"原库存 MP4 的已解码画面"));
                    else label(image.Error.Message);
                    bool playing=state.Phase==HistoricalMoviePhase.Playing;
                    if(state.Phase!=HistoricalMoviePhase.Preparing)
                    {
                        button("OriginalMoviePlay",playing?"暂停原录像":"播放原录像",()=>Show(source.SetV17MoviePlayback(session,original,!playing,state.Muted)));
                        button("OriginalMovieMute",state.Muted?"恢复原声":"静音",()=>Show(source.SetV17MoviePlayback(session,original,playing,!state.Muted)));
                        rows.Add(new ViewComponent("OriginalMovieSeek",ComponentKind.Slider,fraction:(double)state.Milliseconds/info.DurationMilliseconds,accessibleName:"原录像进度"));
                        actions["OriginalMovieSeek"]=v=>
                        {
                            if(double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var ratio)&&ratio>=0&&ratio<=1)
                                Show(source.SeekV17Movie(session,original,(long)Math.Round(ratio*info.DurationMilliseconds)));
                        };
                    }
                }
            }
            button("OriginalMovieClose","关闭原录像，返回列表",()=>{CloseMovie();refresh();});
        }
        else if(list!=null&&pending==null)
        {
            if(list.Items.Count==0)label("本人旧库没有给这份已核实的战斗登记可读取的 MP4。");
            foreach(var item in list.Items.Skip(page*8).Take(8))
                button("OriginalMovie"+item.Id,Origin(item)+"　"+item.CreatedUtc+"　"+item.Width+" × "+item.Height+"　"+Time(item.DurationMilliseconds),()=>Play(item));
            if(page>0)button("OriginalMoviePrev","上一页",()=>{page--;refresh();});
            if((page+1)*8<list.Items.Count)button("OriginalMovieNext","下一页",()=>{page++;refresh();});
            foreach(var issue in list.Issues.Take(6))label(issue);
        }
        if(message.Length!=0)label(message);
        button("LeaveOriginalMovies",pending!=null?"取消读取，返回战斗回放":"返回战斗回放",()=>{Dispose();refresh();});
    }
    private void CloseMovie()
    {
        watch?.Dispose();watch=null;
        if(movie!=null&&battle!=null)source?.CloseV17Movie(battle,movie);
        movie=null;message="";
    }
    public void Dispose()
    {
        pending?.Dispose();pending=null;CloseMovie();battle=null;list=null;page=0;
    }
}
