using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private const int LobbyPageSize=5;
    private const string MapNoRecordNotice="本局未开启记录；可查看已有历史记录。";
    private ViewRegistration lobbyPanel=null!,mapPanel=null!;
    private GuiRegistration mapDpt=null!,mapJourney=null!;
    private GuiRegistration dptTool=null!,journeyTool=null!;
    private IGuiFloatingApi floating=null!;
    private ScopeRef? room;
    private OwnerRef? lobbyPlayer;
    private bool journeyView;
    private string lobbyNotice="",libraryError="";
    private RecordInfo? run;
    private bool viewingCurrent,mapHasCurrent,lobbyBars;
    private string journalTab="概览",lobbyBattle="",member="";
    private int listPage,detailPage,interactionPage;
    private (string Record,string Battle,long End)? interactionKey;
    private IReadOnlyList<RecordObservation> interactions=Array.Empty<RecordObservation>();
    private IReadOnlyList<RecordInfo> library=Array.Empty<RecordInfo>();
    private readonly Dictionary<string,Action> lobbyActions=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Result<AdventureRunSummary>> summaries=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Result<AdventureDamageEvidence>> damageByRun=new(StringComparer.Ordinal);

    private Result<Unit> RegisterLobby(IGuiApi gui)
    {
        floating=(IGuiFloatingApi)gui;
        var detail=views.RegisterView(new ViewDefinition("LobbyRecordDetail","1",ScopeKind.Lobby,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
            LobbyRender,(ctx,action)=>{
                if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer)||!lobbyActions.TryGetValue(action.Key,out var work))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"记录小窗已改变。");
                work();return views.Refresh(lobbyPanel);
            });
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);lobbyPanel=detail.Value;handles.Add(lobbyPanel);
        var dpt=gui.Register(new GuiEntry("LobbyDpt","DPT 记录",10,"AuraTools/Gui.damage-statistics","LobbyRecordDetail",LeaveLobbyRecords).WithWideDetail(),c=>OpenLobbyRecords(c.Scope,false),_=>scopes.HasLocalPlayer);
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);dptTool=dpt.Value;
        var journey=gui.Register(new GuiEntry("LobbyJourney","冒险历程",20,"AuraTools/Gui.adventure-archive","LobbyRecordDetail",LeaveLobbyRecords).WithWideDetail(),c=>OpenLobbyRecords(c.Scope,true),_=>scopes.HasLocalPlayer);
        if(!journey.IsSuccess)return Result<Unit>.Failure(journey.Error);journeyTool=journey.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    // Only one floating detail can be active. Both hosts reuse the reader, never a historical
    // selection. Opening a map detail resolves the running record for this player; when recording
    // is off it falls back to the readable history list with a notice.
    private Result<Unit> RegisterMapRecords(IGuiApi gui)
    {
        var detail=views.RegisterView(new ViewDefinition("MapRecordDetail","1",ScopeKind.Adventure,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
            LobbyRender,(ctx,action)=>{
                if(!room.Equals(ctx.Scope)||!scopes.HasLocalPlayer||!lobbyPlayer.Equals(scopes.LocalPlayer)||!lobbyActions.TryGetValue(action.Key,out var work))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本局记录已改变。");
                work();return views.Refresh(mapPanel);
            });
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);
        mapPanel=detail.Value;handles.Add(mapPanel);
        var dpt=gui.Register(new GuiMapTool("MapDpt","本局 DPT",10,"AuraTools/Gui.damage-statistics","MapRecordDetail",LeaveLobbyRecords).WithWideDetail(),
            c=>OpenMapRecords(c.Scope,false),c=>scopes.HasLocalPlayer);
        if(!dpt.IsSuccess)return Result<Unit>.Failure(dpt.Error);mapDpt=dpt.Value;
        var journey=gui.Register(new GuiMapTool("MapJourney","本局冒险历程",20,"AuraTools/Gui.adventure-archive","MapRecordDetail",LeaveLobbyRecords).WithWideDetail(),
            c=>OpenMapRecords(c.Scope,true),_=>scopes.HasLocalPlayer);
        if(!journey.IsSuccess)return Result<Unit>.Failure(journey.Error);mapJourney=journey.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    private Result<Unit> OpenMapRecords(ScopeRef scope,bool journey)
    {
        if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        LeaveLobbyRecords();room=scope;lobbyPlayer=scopes.LocalPlayer;journeyView=journey;
        var current=records.ReadCurrentRecord(scope,scopes.LocalPlayer);
        if(current.IsSuccess){run=current.Value;viewingCurrent=true;mapHasCurrent=true;}
        else{run=null;viewingCurrent=false;mapHasCurrent=false;lobbyNotice=MapNoRecordNotice;ReloadLibrary();}
        return views.Refresh(mapPanel);
    }
    private Result<Unit> OpenLobbyRecords(ScopeRef scope,bool journey)
    {
        if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先载入本人档案。");
        var list=records.ListRecords();if(!list.IsSuccess)return Result<Unit>.Failure(list.Error);
        LeaveLobbyRecords();room=scope;lobbyPlayer=scopes.LocalPlayer;journeyView=journey;library=list.Value;return views.Refresh(lobbyPanel);
    }
    private void LeaveLobbyRecords()
    {
        interactionKey=null;interactions=Array.Empty<RecordObservation>();
        room=null;lobbyPlayer=null;lobbyNotice="";libraryError="";run=null;viewingCurrent=false;mapHasCurrent=false;lobbyBars=false;
        lobbyBattle=member="";journalTab="概览";listPage=detailPage=interactionPage=0;
        library=Array.Empty<RecordInfo>();viewedRun="";lobbyNames.Clear();lobbyActions.Clear();summaries.Clear();damageByRun.Clear();
        if(lobbyPanel!=null)views.Refresh(lobbyPanel);if(mapPanel!=null)views.Refresh(mapPanel);
    }
    private Result<AdventureRunSummary> RunSummary(string recordId)
    {
        if(!summaries.TryGetValue(recordId,out var value))
        {
            value=records is IAdventureEvidenceApi evidence?evidence.ReadRunSummary(recordId)
                :Result<AdventureRunSummary>.Failure(CoreErrorCode.CapabilityUnavailable,"当前记录服务不支持战况摘要。");
            summaries[recordId]=value;
        }
        return value;
    }
    private Result<AdventureRunSummary> Overview(RecordInfo item)=>RunSummary(item.Id);
    private Result<AdventureDamageEvidence> DamageFieldsFor(string recordId)
    {
        if(!damageByRun.TryGetValue(recordId,out var value))
        {
            value=records is IAdventureEvidenceApi evidence?evidence.ReadDamageEvidence(recordId)
                :Result<AdventureDamageEvidence>.Failure(CoreErrorCode.CapabilityUnavailable,"当前记录服务不支持伤害证据。");
            damageByRun[recordId]=value;
        }
        return value;
    }
    private void RefreshLive(ScopeRef scope)
    {
        interactionKey=null;interactions=Array.Empty<RecordObservation>();summaries.Clear();damageByRun.Clear();
        var current=records.ReadCurrentRecord(scope,scopes.LocalPlayer);
        if(current.IsSuccess){run=current.Value;viewingCurrent=true;mapHasCurrent=true;lobbyNotice="";return;}
        run=null;viewingCurrent=false;mapHasCurrent=false;lobbyBattle="";member="";detailPage=0;interactionPage=0;lobbyNotice=MapNoRecordNotice;ReloadLibrary();
    }
    // Refresh never creates or resolves a record: only the current run is re-read with
    // ReadCurrentRecord; historical views re-read their own document and the list only.
    private void RefreshLobbyView(ScopeRef scope,bool live)
    {
        if(live&&viewingCurrent){RefreshLive(scope);return;}
        interactionKey=null;interactions=Array.Empty<RecordObservation>();summaries.Clear();damageByRun.Clear();
        if(run!=null)
        {
            var list=records.ListRecords();
            if(!list.IsSuccess){lobbyNotice="刷新失败："+list.Error.Message;return;}
            library=list.Value;libraryError="";
            var fresh=list.Value.FirstOrDefault(r=>r.Id==run.Id);
            if(fresh==null){run=null;lobbyBattle="";member="";detailPage=0;interactionPage=0;lobbyNotice="记录已不存在，可能已被删除或清理。";return;}
            run=fresh;lobbyNotice="";
            return;
        }
        ReloadLibrary();
        lobbyNotice=live&&!mapHasCurrent?MapNoRecordNotice:"";
    }
    private bool ReloadLibrary()
    {
        var list=records.ListRecords();
        if(!list.IsSuccess){libraryError=list.Error.Message;return false;}
        libraryError="";library=list.Value;return true;
    }
    private void SelectLibraryRecord(RecordInfo item)
    {
        viewedRun=item.Id;run=item;viewingCurrent=false;lobbyBattle="";member="";detailPage=0;interactionPage=0;
        interactionKey=null;interactions=Array.Empty<RecordObservation>();journalTab="概览";lobbyNotice="";
    }
    private void ToggleRecordFavorite()
    {
        if(run==null)return;
        var current=run;
        bool favorite=IsFavorite(current);
        var result=records.SetRecordFavorite(current.Id,!favorite);
        if(!result.IsSuccess){lobbyNotice="收藏操作失败："+result.Error.Message;return;}
        summaries.Remove(current.Id);damageByRun.Remove(current.Id);
        bool nowFavorite=!favorite;
        var summary=RunSummary(current.Id);
        bool hasFavorites=nowFavorite||result.Value.HasFavorites||(summary.IsSuccess&&(summary.Value.HasFavorites||summary.Value.Battles.Any(b=>b.Favorite)));
        UpdateRunAfterFavorite(result.Value,nowFavorite?"已收藏本记录；收藏内容不受保留清理影响。":hasFavorites?"已取消记录收藏；仍有收藏的战斗。":"已取消收藏。");
    }
    private void ToggleBattleFavorite(RecordedBattleLink battle)
    {
        if(run==null)return;
        var current=run;
        bool favorite=!battle.Favorite;
        var result=records.SetBattleFavorite(current.Id,battle.Id,favorite);
        if(!result.IsSuccess){lobbyNotice="收藏操作失败："+result.Error.Message;return;}
        UpdateRunAfterFavorite(result.Value,favorite?"已收藏该场战斗。":"已取消该场战斗的收藏。");
    }
    private void UpdateRunAfterFavorite(RecordInfo updated,string message)
    {
        summaries.Remove(updated.Id);damageByRun.Remove(updated.Id);interactionKey=null;
        var list=records.ListRecords();
        if(list.IsSuccess)
        {
            library=list.Value;libraryError="";
            var fresh=list.Value.FirstOrDefault(r=>r.Id==updated.Id);
            run=fresh??updated;
        }
        else run=updated;
        lobbyNotice=message;
    }
    private static string BattleResultLabel(string? result)=>result switch{"Win"=>"胜利","Loss"=>"失败","Escape"=>"撤退",_=>"未记录"};
    private static string DetailTitle(string? detail)=>detail switch{"Basic"=>"基础","Detailed"=>"详细","Complete"=>"完整",_=>"未记录"};
    private static string RecordLevelText(AdventureRunSummary summary)
    {
        bool basic=false,detailed=false,complete=false;
        foreach(var battle in summary.Battles)
            switch(battle.Detail)
            {
                case "Basic":basic=true;break;
                case "Detailed":detailed=true;break;
                case "Complete":complete=true;break;
            }
        return complete?"完整":detailed?"详细":basic?"基础":"未记录";
    }
    private static string ReplayText(AdventureRunSummary summary)
    {
        int count=summary.Battles.Count(b=>b.ReplayRetained);
        return count>0?"可回放 "+count+" 场":"无完整回放";
    }
    private static string LatestResult(AdventureRunSummary summary)
    {
        if(!string.IsNullOrEmpty(summary.Result))return summary.Result;
        var last=summary.Battles.LastOrDefault();
        return last?.Result??"";
    }
    private static string GapName(RecordGapKind kind)=>kind switch
    {
        RecordGapKind.State=>"状态缺失",RecordGapKind.RoundStart=>"回合起点缺失",RecordGapKind.Attribution=>"归属待核对",
        RecordGapKind.Random=>"随机输入未覆盖",RecordGapKind.Rules=>"规则版本不可用",RecordGapKind.Audio=>"音频未采集",
        RecordGapKind.Visual=>"画面未采集",RecordGapKind.Storage=>"存储损坏或缺失",RecordGapKind.Recording=>"记录策略限制",_=>"记录缺口"
    };
    private static string GapSummary(IReadOnlyList<RecordGap>? gaps)
    {
        if(gaps==null||gaps.Count==0)return "未发现已知缺口";
        return string.Join("、",gaps.GroupBy(g=>g.Kind).OrderBy(g=>(int)g.Key).Select(g=>GapName(g.Key)+" "+g.Count()+" 处"));
    }
    private static string FavoriteMark(bool favorite,bool hasFavorites)=>favorite?"★ 已收藏":hasFavorites?"☆ 含收藏":"未收藏";
    private bool IsFavorite(RecordInfo item)
    {
        if(item.Favorite)return true;
        var summary=RunSummary(item.Id);
        return summary.IsSuccess&&summary.Value.Favorite;
    }
    private bool HasFavoriteContent(RecordInfo item)
    {
        if(item.HasFavorites)return true;
        var summary=RunSummary(item.Id);
        return summary.IsSuccess&&(summary.Value.Favorite||summary.Value.HasFavorites||summary.Value.Battles.Any(b=>b.Favorite));
    }
    private string DurationFor(RecordInfo item,AdventureRunSummary? summary)
    {
        if(summary?.DurationMilliseconds is long ms)return Duration(ms,summary.DurationPartial);
        if(records is IAdventureJournalApi journal)
        {
            var page=journal.ReadJournal(item.Id,0,1);
            if(page.IsSuccess&&page.Value.PlayedMilliseconds.HasValue)return Duration(page.Value.PlayedMilliseconds,page.Value.PartialDuration);
        }
        return "时长未记录";
    }
    private bool IsBasicRecord(RecordInfo item)
    {
        var summary=RunSummary(item.Id);
        return summary.IsSuccess&&summary.Value.Battles.Count>0&&summary.Value.Battles.All(b=>string.Equals(b.Detail,"Basic",StringComparison.Ordinal));
    }
    private static string Known(string? text)=>string.IsNullOrWhiteSpace(text)?"未记录":text!;
    private static string Rate(double? n)=>n?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
    private static string Duration(long? ms,bool partial)
    {
        if(!ms.HasValue)return "时长未记录";
        var elapsed=TimeSpan.FromMilliseconds(ms.Value);
        return (partial?"已记录游玩时间 ":"有效游玩时间 ")+$"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }
    private static string TimeLabel(string utc)=>DateTimeOffset.TryParse(utc,out var time)?time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"):Known(utc);
    private string DescribeInteraction(RecordObservation e)
    {
        string name=e.Detail switch
        {
            "Joined"=>"入场","Control"=>"控制变化","Restored"=>"恢复控制","Action"=>"行动","Skipped"=>"跳过",
            "Available"=>"生成","Claimed"=>"领取","TimedOut"=>"超时","Settling"=>"结算中","Cancelled"=>"取消",
            "Automatic"=>"自动选择","Random"=>"取消后随机","NeedsReconciliation"=>"待核对","Selected"=>"已选择","Empty"=>"无候选",_=>e.Detail.StartsWith("Exit/",StringComparison.Ordinal)?"离场":"已记录"
        };
        if(e.Kind==RecordObservationKind.CompanionChange)
            return "伙伴　"+name+"　归属 "+InteractionMember(e.OriginalOwner)+"　控制 "+InteractionMember(e.Controller)+
                (string.IsNullOrEmpty(e.Executor)?"":"　执行 "+MemberName(e.Executor!));
        if(e.Kind==RecordObservationKind.ShieldClaim)
            return "限时护盾　"+name+(string.IsNullOrEmpty(e.Executor)?"":"　领取 "+MemberName(e.Executor!))+"　护盾 "+e.ShieldAfter;
        string selection=e.Target;
        if(string.IsNullOrWhiteSpace(selection)||selection==e.SelectedDefinitions)
        {
            var ids=(e.SelectedDefinitions??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            selection=room.HasValue?string.Join("、",ids.Select(id=>Lookup(ContentKind.Card,id,room.Value,"未记录卡名"))):"";
        }
        return SafeText(e.Source,"选牌")+"　"+name+(selection.Length==0?"":"　"+selection);
    }
}
