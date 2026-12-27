using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation
{
    internal sealed partial class RecordsPanel : IDisposable
    {
        private const int PageSize=12;
        private const string TempNotice="从开启后首个可确认的回合起统计。收起后继续，停止或战斗结束时清除，不写入历史。";
        private enum RecordTab { Statistics, Timeline, Journal, Growth }
        private enum DptMode { Table, Bars }
        private enum TeamFilter { All, Friendly, Enemy }
        private sealed class DptSection
        {
            internal readonly string Team;
            internal readonly ContributionSummary Summary;
            internal readonly ContributionGroup Group;
            internal long Total=>Summary.Team.HealthLost+Summary.Team.ShieldAbsorbed;
            internal DptSection(string team,ContributionSummary summary,ContributionGroup group)
            {Team=team;Summary=summary;Group=group;}
        }
        private sealed class DptEntry
        {
            internal readonly DptSection Section;
            internal readonly ContributionRow Row;
            internal readonly int Position;
            internal DptEntry(DptSection section,ContributionRow row,int position)
            {Section=section;Row=row;Position=position;}
        }
        private readonly Aura.Core.Api.Capabilities.IBusinessCapabilities capabilities;
        private Aura.Core.Api.Capabilities.CapabilityCall<ContributionSummary,string?> score=null!;
        private readonly IRecordApi records;
        private readonly IContentApi? content;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly ReplayPanel playback;
        private readonly IReplayApi replayApi;
        private RecordsBook? book;
        private readonly List<ViewRegistration> handles=new List<ViewRegistration>();
        private readonly Dictionary<string,Action> actions=new Dictionary<string,Action>(StringComparer.Ordinal);
        private ScopeRef? opened;
        private IDisposable? readOnly;
        private ViewRegistration? panel;
        private RecordInfo? selected;
        private readonly GuiPicker statsPicker=new();
        private ContributionGroup group=ContributionGroup.Player;
        private DptMode dptMode=DptMode.Table;
        private TeamFilter teamFilter=TeamFilter.All;
        private RecordTab tab=RecordTab.Statistics;
        private string? battle,row;
        private string currentBattleId="";
        private int battleNumber;
        private int page,recordPage;
        private string recordAnchor="";
        private bool choosingBattle,showTechnicalDetail;
        private long? detail;
        private string message="";
        private string? armedDelete;
        private bool confirmWithFavorites,armedRetention;
        private string reader="History";
        private long factCursor;
        private readonly Stack<long> factHistory=new Stack<long>();

        private readonly PlayerWindowLifetime lifetime;
        internal RecordsPanel(ICoreSession session,ToolPreferences tools)
        {
            var catalog=session.GetService<IContentApi>();if(catalog.IsSuccess)content=catalog.Value;
            capabilities=session.GetService<Aura.Core.Api.Capabilities.IBusinessCapabilities>().Value.CreateFeature();
            records=session.GetService<IRecordApi>().Value;views=session.GetService<IViewApi>().Value;
            choices=session.GetService<IChoiceApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;
            lifetime=new PlayerWindowLifetime(scopes,"AdventureRecords");
            replayApi=session.GetService<IReplayApi>().Value;
            playback=new ReplayPanel(session,()=>{if(panel!=null)views.Refresh(panel!);});
        }
        internal Result<Unit> Register()
        {
            var ranking=RecordCapabilities.Register(capabilities);
            if(!ranking.IsSuccess)return Result<Unit>.Failure(ranking.Error);
            score=ranking.Value;
            var window=views.RegisterView(new ViewDefinition("AdventureRecords","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),capturesInput:true),Render,Click);
            if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);
            panel=window.Value;handles.Add(panel);
            var gui=((IGuiSource)views).Gui;
            foreach(var entry in new[]{
                new GuiEntry("DamageHistory","DPT 统计",GuiArea.Settings,_=>{Clear();views.Refresh(panel!);},order:29,group:"记录与回放"),
                new GuiEntry("ReplayLibrary","战斗回放",GuiArea.Settings,_=>{Clear();views.Refresh(panel!);},order:32,group:"记录与回放"),
                new GuiEntry("History","场次信息",GuiArea.Settings,_=>{Clear();views.Refresh(panel!);},order:30,group:"记录与回放"),
                new GuiEntry("BattleStatistics","本场贡献与 DPT",GuiArea.Settings,_=>{Clear();views.Refresh(panel!);},lifetime:ScopeKind.Battle,order:31,group:"记录与回放")})
            {
                var result=gui.Register(entry,c=>{reader=entry.Id;return Open(c.Scope);});
                if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
            }
            var readers=RegisterReaders(gui);if(!readers.IsSuccess)return readers;
            return lifetime.Observe(()=>{Clear();views.Refresh(panel!);});
        }
        private Result<Unit> Open(ScopeRef scope)
        {
            Clear();
            var lease=lifetime.Open(scope);if(!lease.IsSuccess)return lease;
            opened=scope;
            if(choices.HasPendingInput)
            {
                var guard=choices.OpenReadOnly(scope);if(!guard.IsSuccess){Clear();return Result<Unit>.Failure(guard.Error);}
                readOnly=guard.Value;
            }
            if(scope.Kind is ScopeKind.Adventure or ScopeKind.Battle)
            {
                var current=records.ReadCurrentRecord(scope,scopes.LocalPlayer);
                if(current.IsSuccess)ApplyRecord(current.Value,preferCurrent:scope.Kind==ScopeKind.Battle);
                else if(scope.Kind==ScopeKind.Battle)
                {
                    message="本场未开启记录。可主动开启临时统计，关闭窗口后继续统计至战斗结束。";
                }
                else message="本局尚未生成可读记录："+current.Error.Message+" 可查看已有历史记录。";
            }
            else if(reader is "History" or "DamageHistory" or "ReplayLibrary")
            {
                book=new RecordsBook(this,scope);
                book.Load(reader);
            }
            return views.Refresh(panel!);
        }
        private string ResolveCurrentBattle(RecordInfo record)
        {
            if(record.Temporary||record.CurrentBattle.Length!=0)return record.CurrentBattle;
            var summary=RunSummary(record.Id);
            if(summary.IsSuccess)
            {
                var last=summary.Value.Battles.LastOrDefault();
                if(last!=null&&!string.IsNullOrEmpty(last.Id))return last.Id;
            }
            if(record.LastSequence>0)
            {
                var lastFact=records.QueryRecords(record.Id,record.LastSequence-1,1);
                if(lastFact.IsSuccess&&lastFact.Value.Count>0&&!string.IsNullOrEmpty(lastFact.Value[0].BattleId))return lastFact.Value[0].BattleId;
            }
            if(opened.HasValue&&opened.Value.Kind==ScopeKind.Battle)return opened.Value.InstanceId;
            var checkpoint=records.GetCheckpoint(record.Id,long.MaxValue);
            if(checkpoint.IsSuccess&&!string.IsNullOrEmpty(checkpoint.Value.BattleId))return checkpoint.Value.BattleId;
            return "";
        }
        private void ApplyRecord(RecordInfo item,bool preferCurrent)
        {
            selected=item;row=null;detail=null;battle=null;battleNumber=0;page=0;choosingBattle=false;tab=RecordTab.Statistics;showTechnicalDetail=false;
            factCursor=0;factHistory.Clear();
            currentBattleId=ResolveCurrentBattle(item);
            if(preferCurrent&&currentBattleId.Length>0)battle=currentBattleId;
        }
        private void ResetSelected()
        {

            selected=null;row=null;detail=null;battle=null;battleNumber=0;currentBattleId="";page=0;choosingBattle=false;tab=RecordTab.Statistics;showTechnicalDetail=false;
            factCursor=0;factHistory.Clear();
        }
        private void SelectRecord(RecordInfo item)
        {
            message="";armedDelete=null;confirmWithFavorites=false;armedRetention=false;
            recordAnchor="Record"+item.Id;
            ApplyRecord(item,preferCurrent:false);
            if(reader=="History")tab=RecordTab.Journal;
            if(reader=="ReplayLibrary")message=playback.Open(item,scopes.LocalPlayer,null);
        }
        private void SwitchTab(RecordTab value)
        {
            tab=value;page=0;detail=null;row=null;showTechnicalDetail=false;
            if(value==RecordTab.Timeline){factCursor=0;factHistory.Clear();}
        }
        private void Temporary(ScopeRef scope,bool start)
        {
            if(!scopes.HasLocalPlayer||scope.Kind!=ScopeKind.Battle)return;
            if(start)
            {
                var result=records.BeginTemporaryDpt(scope,scopes.LocalPlayer);
                if(!result.IsSuccess){message=result.Error.Message;return;}
                ApplyRecord(result.Value,true);message="";
            }
            else
            {
                var stopped=records.EndTemporaryDpt(scope,scopes.LocalPlayer);
                if(!stopped.IsSuccess){message=stopped.Error.Message;return;}
                ResetSelected();message="临时统计已停止。";
            }
        }
        private void ClearRecordCaches(){summaries.Clear();damageByRun.Clear();}
        private void Clear()
        {

            book?.Dispose();book=null;
            lifetime.Close();
            playback.Dispose();
            playback.ResetHistory();
            readOnly?.Dispose();readOnly=null;opened=null;selected=null;row=null;battle=null;battleNumber=0;currentBattleId="";detail=null;
            statsPicker.Close();choosingBattle=false;showTechnicalDetail=false;page=recordPage=0;recordAnchor="";actions.Clear();factHistory.Clear();factCursor=0;message="";
            dptMode=DptMode.Table;teamFilter=TeamFilter.All;tab=RecordTab.Statistics;
            armedDelete=null;confirmWithFavorites=false;armedRetention=false;
            ClearRecordCaches();
        }
        private void RefreshList()
        {
            ClearRecordCaches();message="";armedDelete=null;confirmWithFavorites=false;
        }
        private void RefreshSelected()
        {
            ClearRecordCaches();
            var current=selected;
            if(current==null)return;
            if(current.Temporary)
            {
                if(opened.HasValue&&opened.Value.Kind==ScopeKind.Battle)
                {
                    var live=records.ReadCurrentRecord(opened.Value,scopes.LocalPlayer);
                    if(!live.IsSuccess){ResetSelected();message="临时统计已结束。";}
                    else if(live.Value.Id!=current.Id||live.Value.CurrentBattle!=current.CurrentBattle)
                    {ApplyRecord(live.Value,preferCurrent:true);message="";}
                    else selected=live.Value;
                }
                return;
            }
            var list=records.ListRecords();
            if(!list.IsSuccess){message="刷新失败："+list.Error.Message;return;}
            var fresh=list.Value.FirstOrDefault(r=>r.Id==current.Id);
            if(fresh==null){ResetSelected();message="该记录已不存在，可能已被删除或清理。";return;}
            selected=fresh;currentBattleId=ResolveCurrentBattle(fresh);message="";
        }
        private void ToggleRecordFavorite(RecordInfo item)
        {
            bool favorite=IsFavorite(item);
            var result=records.SetRecordFavorite(item.Id,!favorite);
            armedDelete=null;confirmWithFavorites=false;
            if(!result.IsSuccess){message="收藏操作失败："+result.Error.Message;return;}
            ClearRecordCaches();
            var updated=result.Value;
            bool nowFavorite=!favorite;
            bool hasFavorites=nowFavorite||updated.HasFavorites;
            if(!hasFavorites)
            {
                var summary=RunSummary(updated.Id);
                hasFavorites=summary.IsSuccess&&(summary.Value.HasFavorites||summary.Value.Battles.Any(b=>b.Favorite));
            }
            message=nowFavorite?"已收藏该冒险记录。":hasFavorites?"已取消记录收藏；该冒险仍有收藏的战斗。":"已取消收藏。";
        }
        private void DeleteRecord(RecordInfo item,bool deleteFavorites)
        {
            var result=records.DeleteRecord(item.Id,deleteFavorites);
            armedDelete=null;confirmWithFavorites=false;
            if(!result.IsSuccess){message="删除失败："+result.Error.Message;return;}
            ClearRecordCaches();
            message=deleteFavorites?"已连同收藏删除该记录及其同档封存视图。":"已删除该记录及其同档封存视图。";
        }
        private bool HasRelatedFavorites(RecordInfo item)
        {
            if(HasFavoriteContent(item))return true;
            var list=records.ListRecords();
            if(!list.IsSuccess)return false;
            foreach(var other in list.Value)
                if(other.Id!=item.Id&&string.Equals(other.AdventureId,item.AdventureId,StringComparison.Ordinal)&&(IsFavorite(other)||HasFavoriteContent(other)))return true;
            return false;
        }
        private void CleanupRetention()
        {
            armedRetention=false;
            var result=records.EnforceRetention();
            if(!result.IsSuccess){message="清理失败："+result.Error.Message;return;}
            ClearRecordCaches();
            message="已按保留策略清理；收藏与进行中的记录已保留。";
        }
        private ViewComponent ActionButton(string key,string label,Action action,GuiActionRole role=GuiActionRole.Standard,bool selectedFlag=false,bool enabled=true)
        {
            actions[key]=action;
            return role switch
            {
                GuiActionRole.Primary=>GuiControls.Primary(key,label,enabled),
                GuiActionRole.Danger=>GuiControls.Danger(key,label,enabled),
                GuiActionRole.Choice=>GuiControls.Choice(key,label,selectedFlag,enabled),
                GuiActionRole.Switch=>GuiControls.Switch(key,label,selectedFlag,enabled),
                _=>GuiControls.Action(key,label,enabled)
            };
        }
        private void AddPageButtons(List<ViewComponent> target,int current,int pageSize,int count,Action<int> setPage,string prevKey="Prev",string nextKey="Next")
        {
            if(current>0)target.Add(ActionButton(prevKey,"上一页",()=>setPage(current-1)));
            if((current+1)*pageSize<count)target.Add(ActionButton(nextKey,"下一页",()=>setPage(current+1)));
        }
        private ViewComponent Render(ViewContext context)
        {
            if(!opened.HasValue)return new ViewComponent("Hidden",ComponentKind.Hidden);
            if(book is {Advanced:false})return book.Render();
            if(playback.Visible)return playback.Render();
            statsPicker.BeginFrame();actions.Clear();
            int keySeq=0;
            string NextKey(string prefix)=>prefix+(keySeq++);
            ViewComponent Text(string text)=>GuiControls.Label(NextKey("Text"),text);
            var footerItems=new List<ViewComponent>();
            if(selected==null)
            {
                var header=GuiControls.DetailHeader("RecordsHeader",
                    GuiControls.Heading("RecordsTitle",reader=="ReplayLibrary"?"战斗回放":reader=="History"?"冒险历程":"DPT 统计"),
                    ActionButton("Close","关闭",Clear));
                var bodyItems=new List<ViewComponent>();
                if(opened.Value.Kind==ScopeKind.Battle&&reader=="BattleStatistics")
                {
                    var activeScope=opened.Value;
                    bodyItems.Add(ActionButton("StartTemp","开启本场统计",()=>Temporary(activeScope,true),GuiActionRole.Primary));
                }
                RenderRecordList(bodyItems,footerItems);
                if(message.Length!=0)footerItems.Add(Text(message));
                footerItems.Add(ActionButton("Refresh","刷新",RefreshList));
                int first=bodyItems.FindIndex(item=>!item.Key.StartsWith("Retention",StringComparison.Ordinal));
                if(first<0)first=bodyItems.Count;
                var recordsBody=GuiControls.DetailSplit("RecordBrowser",new ViewComponent("RecordList",ComponentKind.Scroll,children:bodyItems.Skip(first),
                        resource:actions.ContainsKey(recordAnchor)?recordAnchor:""),
                    GuiControls.List("Retention",bodyItems.Take(first)),.76f);
                string cancelDelete="CancelDelete"+armedDelete;
                string back=armedRetention&&actions.ContainsKey("CancelCleanup")?"CancelCleanup":actions.ContainsKey(cancelDelete)?cancelDelete:"Close";
                statsPicker.EndFrame();
                return GuiControls.Detail("RecordsWorkspace",GuiDetailLayout.Records,header,recordsBody,
                    GuiControls.Row("RecordsFooter",footerItems.ToArray()),back);
            }
            var record=selected;
            string recordTitle=SafeText(record.Name,record.Temporary?"本场统计":"未命名冒险");
            string status=record.Temporary?"临时统计":record.Sealed?"已封存":"进行中";
            bool favorite=IsFavorite(record);
            bool hasFavorites=HasFavoriteContent(record);
            string title=recordTitle+" · "+status+(record.Perspective==scopes.LocalPlayer.Id?" · 本人视角":"")+(favorite?" · ★ 收藏":hasFavorites?" · ☆ 含收藏":"");
            var headerLines=new List<ViewComponent>{GuiControls.DetailHeader("RecordBar",
                GuiControls.Heading("RecordTitle",title),ActionButton("Close","关闭",Clear),
                ActionButton("Records","‹ 切换场次",()=>{ResetSelected();message="";}))};
            var navButtons=new List<ViewComponent>();
            if(!record.Temporary)navButtons.Add(ActionButton("OpenReplay","回放、导出及隔离分析",()=>message=playback.Open(record,scopes.LocalPlayer,detail),GuiActionRole.Primary));
            if(!record.Temporary&&!detail.HasValue&&!choosingBattle)
            {
                var modeTabs=new List<ViewComponent>{
                    ActionButton("Statistics","贡献统计",()=>SwitchTab(RecordTab.Statistics),GuiActionRole.Choice,tab==RecordTab.Statistics),
                    ActionButton("Timeline","冒险时间线",()=>SwitchTab(RecordTab.Timeline),GuiActionRole.Choice,tab==RecordTab.Timeline)};
                if(records is IAdventureJournalApi)modeTabs.Add(ActionButton("Journal","本人历程与有效时长",()=>SwitchTab(RecordTab.Journal),GuiActionRole.Choice,tab==RecordTab.Journal));
                if(records is IAdventureOverviewApi)modeTabs.Add(ActionButton("Growth","资产成长",()=>SwitchTab(RecordTab.Growth),GuiActionRole.Choice,tab==RecordTab.Growth));
                navButtons.Add(GuiControls.Segments("RecordModeTabs",modeTabs.ToArray()));
            }
            if(navButtons.Count>0)headerLines.Add(GuiControls.Row("RecordHeaderNav",navButtons.ToArray()));
            var recordHeader=new ViewComponent("RecordHeader",ComponentKind.Column,children:headerLines);
            var rows=new List<ViewComponent>();
            if(record.Temporary)
            {
                rows.Add(GuiControls.Label("TempNotice",TempNotice));
                if(opened.Value.Kind==ScopeKind.Battle)
                {
                    var activeScope=opened.Value;
                    rows.Add(ActionButton("StopTemp","停止临时统计",()=>Temporary(activeScope,false)));
                }
            }
            if(detail.HasValue)RenderStepDetail(rows,footerItems);
            else if(choosingBattle)RenderBattlePicker(rows,footerItems);
            else if(tab==RecordTab.Journal)RenderJournalBody(context,rows,footerItems);
            else if(tab==RecordTab.Timeline)RenderTimelineBody(rows,footerItems);
            else if(tab==RecordTab.Growth)RenderGrowthBody(context,rows,footerItems);
            else RenderStatisticsBody(context,rows,footerItems);
            if(message.Length!=0)footerItems.Add(Text(message));
            footerItems.Add(ActionButton("Refresh","刷新",RefreshSelected));
            statsPicker.EndFrame();
            return GuiControls.Detail("RecordsWorkspace",tab==RecordTab.Statistics?GuiDetailLayout.Comparison:GuiDetailLayout.Records,
                recordHeader,GuiControls.List("RecordsBody",rows),GuiControls.Row("RecordsFooter",footerItems.ToArray()),
                actions.ContainsKey("Back")?"Back":actions.ContainsKey("AllRows")?"AllRows":actions.ContainsKey("CancelBattleScope")?"CancelBattleScope":"Records");
        }
        private void RenderRecordList(List<ViewComponent> body,List<ViewComponent> footer)
        {
            var retention=records.ReadRetention();
            body.Add(GuiControls.Section("RetentionTitle","保留策略"));
            if(retention.IsSuccess)
            {
                var info=retention.Value;
                body.Add(GuiControls.Label("RetentionSummary",(info.Enabled?"记录已开启":"记录已关闭")+" · 记录级别 "+RetentionDetailName(info.Detail)+" · 保留最近 "+info.MaxAdventures+" 份冒险 / "+info.MaxReplays+" 场完整回放"));
                body.Add(GuiControls.Label("RetentionCounts","当前档案：冒险 "+info.Adventures+" 份 · 完整回放 "+info.CompleteReplays+" 场 · 收藏冒险 "+info.FavoriteAdventures+" 份 / 收藏战斗 "+info.FavoriteBattles+" 场"));
                if(armedRetention)
                {
                    body.Add(GuiControls.Label("RetentionConfirm","确认按保留策略清理？收藏、进行中的记录和待封存记录会保留。"));
                    body.Add(GuiControls.Row("RetentionConfirmActions",
                        ActionButton("ConfirmCleanup","确认清理",CleanupRetention,GuiActionRole.Danger),
                        ActionButton("CancelCleanup","取消",()=>armedRetention=false)));
                }
                else body.Add(GuiControls.Row("RetentionActions",ActionButton("CleanupRetention","保留收藏并清理",()=>armedRetention=true)));
            }
            else body.Add(GuiControls.Label("RetentionError","保留策略不可读："+retention.Error.Message));
            var list=records.ListRecords();
            if(!list.IsSuccess){body.Add(GuiControls.Label("RecordsError",list.Error.Message));return;}
            if(list.Value.Count==0){body.Add(GuiControls.Label("RecordsEmpty","这个玩家尚无冒险记录。"));return;}
            var items=list.Value;
            body.Add(GuiControls.TableRow("RecordsTableHeader",
                GuiControls.Label("RecordsTableHeader/Name","场次名称"),
                GuiControls.Label("RecordsTableHeader/Favorite","收藏与状态"),
                GuiControls.Label("RecordsTableHeader/Duration","时长与战果"),
                GuiControls.Label("RecordsTableHeader/Record","记录级别与回放"),
                GuiControls.Label("RecordsTableHeader/Action","操作")));
            recordPage=Math.Min(recordPage,(items.Count-1)/PageSize);
            int start=recordPage*PageSize;
            var pageRows=items.Skip(start).Take(PageSize).ToArray();
            if(pageRows.Length==0)body.Add(GuiControls.Label("RecordsEmptyPage","此页没有记录，请返回上一页。"));
            foreach(var item in pageRows)
            {
                string name=SafeText(item.Name,"未命名冒险")+(item.Perspective==scopes.LocalPlayer.Id?" · 本人视角":"");
                string rowKey="RecordRow/"+item.Id;
                if(!item.Readable)
                {
                    body.Add(GuiControls.TableRow(rowKey,
                        GuiControls.Label(rowKey+"/Name",name),
                        GuiControls.Label(rowKey+"/Favorite","不可读"),
                        GuiControls.Label(rowKey+"/Duration","—"),
                        GuiControls.Label(rowKey+"/Record","—"),
                        GuiControls.Label(rowKey+"/Action","—")));
                    body.Add(GuiControls.Label(rowKey+"/Reason",SafeText(item.StatusReason,"无法读取")));
                    continue;
                }
                var summary=RunSummary(item.Id);
                var data=summary.IsSuccess?summary.Value:null;
                bool favorite=IsFavorite(item);
                bool hasFavorites=HasFavoriteContent(item);
                string favoriteText=FavoriteMark(favorite,hasFavorites);
                string status=(item.Sealed?"已封存":"进行中")+" · "+favoriteText+"\n"+item.LastSequence+" 步";
                string duration=DurationFor(item,data);
                string battles=data==null?"—":data.Battles.Count+" 场 · 最近 "+BattleResultLabel(LatestResult(data));
                string recordInfo=data==null?"—":RecordLevelText(data)+" · "+ReplayText(data);
                body.Add(GuiControls.TableRow(rowKey,
                    GuiControls.Label(rowKey+"/Name",name),
                    GuiControls.Label(rowKey+"/Favorite",status),
                    new ViewComponent(rowKey+"/Stats",ComponentKind.Column,children:new[]{
                        GuiControls.Label(rowKey+"/Duration",duration),GuiControls.Label(rowKey+"/Battles",battles)}),
                    GuiControls.Label(rowKey+"/Record",recordInfo),
                    new ViewComponent(rowKey+"/Actions",ComponentKind.Column,children:new[]{
                        ActionButton("Record"+item.Id,"选择场次",()=>SelectRecord(item),GuiActionRole.Primary),
                        GuiControls.TableRow(rowKey+"/Manage",
                            ActionButton("Favorite"+item.Id,favorite?"取消收藏":"收藏",()=>ToggleRecordFavorite(item),GuiActionRole.Choice,favorite),
                            ActionButton("Delete"+item.Id,"删除",()=>{armedDelete=item.Id;confirmWithFavorites=false;message="";},GuiActionRole.Danger))})));
                if(!summary.IsSuccess)body.Add(GuiControls.Label(rowKey+"/SummaryError","摘要读取失败："+summary.Error.Message));
                if(armedDelete==item.Id)
                {
                    bool protectedFavorites=HasRelatedFavorites(item);
                    if(protectedFavorites)
                    {
                        if(confirmWithFavorites)
                        {
                            body.Add(GuiControls.Section("DeleteSection/"+item.Id,"删除记录 · 连同收藏"));
                            body.Add(GuiControls.Label("DeleteWarning/"+item.Id,"将同时删除该冒险记录、同档封存视图及其收藏标记，且无法恢复。"));
                            body.Add(GuiControls.Row("DeleteActions/"+item.Id,
                                ActionButton("ConfirmDeleteFavorites"+item.Id,"确认连同收藏删除",()=>DeleteRecord(item,true),GuiActionRole.Danger),
                                ActionButton("CancelDelete"+item.Id,"取消",()=>{armedDelete=null;confirmWithFavorites=false;})));
                        }
                        else
                        {
                            body.Add(GuiControls.Section("DeleteSection/"+item.Id,"删除记录"));
                            body.Add(GuiControls.Label("DeleteNote/"+item.Id,"该记录或其同档封存视图含收藏内容。可以保留整份记录，或确认连同收藏一并删除。"));
                            body.Add(GuiControls.Row("DeleteActions/"+item.Id,
                                ActionButton("SafeDelete"+item.Id,"保留收藏和记录",()=>{armedDelete=null;confirmWithFavorites=false;}),
                                ActionButton("DeleteFavorites"+item.Id,"连同收藏一并删除",()=>confirmWithFavorites=true,GuiActionRole.Danger),
                                ActionButton("CancelDelete"+item.Id,"取消",()=>{armedDelete=null;confirmWithFavorites=false;})));
                        }
                    }
                    else
                    {
                        body.Add(GuiControls.Section("DeleteSection/"+item.Id,"删除记录"));
                        body.Add(GuiControls.Label("DeleteConfirm/"+item.Id,"确认删除该记录及其同档封存视图？此操作不可恢复。"));
                        body.Add(GuiControls.Row("DeleteActions/"+item.Id,
                            ActionButton("ConfirmDelete"+item.Id,"确认删除",()=>DeleteRecord(item,false),GuiActionRole.Danger),
                            ActionButton("CancelDelete"+item.Id,"取消",()=>{armedDelete=null;confirmWithFavorites=false;})));
                    }
                }
            }
            AddPageButtons(footer,recordPage,PageSize,items.Count,p=>{recordPage=p;recordAnchor="";armedDelete=null;confirmWithFavorites=false;});
        }
        private void RenderStepDetail(List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null||!detail.HasValue)return;
            var query=records.QueryRecords(selected.Id,detail.Value-1,1);
            var item=query.IsSuccess?query.Value.FirstOrDefault(f=>f.Sequence==detail.Value):null;
            if(item==null)rows.Add(GuiControls.Label("Detail/Error","这一步的原始记录暂不可读。"));
            else
            {
                string unitName=SafeText(item.Before?.Name,"未命名对象");
                rows.Add(GuiControls.Section("Detail/Heading",unitName+" · "+EventTitle(item.Kind)));
                if(item.Before!=null&&item.After!=null)
                    rows.Add(GuiControls.Label("Detail/Health",unitName+"　生命 "+item.Before.Health+" → "+item.After.Health+"　护盾 "+item.Before.Shield+" → "+item.After.Shield));
                if(item.Effect.HasValue)
                    rows.Add(GuiControls.Label("Detail/Result","结算结果："+(item.Outcome?.ToString() switch{"Applied"=>"已生效","Immune"=>"免疫","Resisted"=>"抵抗","ReviveHeal"=>"复苏","Unapplied"=>"未生效",_=>"待核对"})+"　损血 "+item.HealthLost+"　破盾 "+item.ShieldAbsorbed+"　过量 "+item.Overkill+"　限伤 "+item.Limited));
                if(item.Draw!=null)
                    rows.Add(GuiControls.Label("Detail/Draw","随机选中结果："+(item.Draw.Selected.Count>0?(showTechnicalDetail?string.Join("、",item.Draw.Selected):item.Draw.Selected.Count+" 项"):"无")));
                if(showTechnicalDetail&&item.Detail.Length!=0)rows.Add(GuiControls.Label("Detail/Note","说明　"+item.Detail));
                rows.Add(ActionButton("ToggleTechDetail",showTechnicalDetail?"收起技术详情":"展开技术详情",()=>showTechnicalDetail=!showTechnicalDetail,GuiActionRole.Switch,showTechnicalDetail));
                if(showTechnicalDetail)
                {
                    rows.Add(GuiControls.Label("Detail/Sequence","步骤序号 #"+item.Sequence+"　回合 "+(item.RoundId??"未分配")));
                    rows.Add(GuiControls.Label("Detail/Operation","操作 "+item.OperationId+"　步骤 "+item.StepId));
                    rows.Add(GuiControls.Label("Detail/Source","来源 "+item.Source+"　执行者 "+item.ExecutorId+"　主人 "+(item.OwnerId??"未归属")+"　控制者 "+(item.ControllerId??"未归属")));
                    if(item.Draw!=null)rows.Add(GuiControls.Label("Detail/Stream","随机流 "+item.Draw.Stream+"　游标 "+item.Draw.CursorBefore+" → "+item.Draw.CursorAfter));
                }
            }
            footer.Add(ActionButton("Back","返回",()=>{detail=null;showTechnicalDetail=false;}));
        }
        private void RenderTimelineBody(List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null)return;
            var pageRows=records.QueryRecords(selected.Id,factCursor,PageSize+1);
            if(!pageRows.IsSuccess){rows.Add(GuiControls.Label("Timeline/Error",pageRows.Error.Message));return;}
            foreach(var item in pageRows.Value.Take(PageSize))
                rows.Add(ActionButton("Fact"+item.Sequence,LabelFact(item),()=>{detail=item.Sequence;showTechnicalDetail=false;}));
            if(pageRows.Value.Count==0)rows.Add(GuiControls.Label("Timeline/Empty",factCursor==0?"尚无记录事件。":"此页没有记录事件。"));
            if(factHistory.Count>0)footer.Add(ActionButton("PrevFacts","上一页",()=>factCursor=factHistory.Pop()));
            if(pageRows.Value.Count>PageSize)footer.Add(ActionButton("NextFacts","下一页",()=>{factHistory.Push(factCursor);factCursor=pageRows.Value[PageSize-1].Sequence;}));
        }
        private void RenderJournalBody(ViewContext context,List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null)return;
            var record=selected;
            if(records is not IAdventureJournalApi history){rows.Add(GuiControls.Label("Journal/Unavailable",record.Temporary?"临时统计不提供个人历程与有效时长。":"当前记录不支持个人历程。"));return;}
            var data=history.ReadJournal(record.Id,page*PageSize,PageSize);
            if(!data.IsSuccess){rows.Add(GuiControls.Label("Journal/Error",record.Temporary?"临时统计不提供个人历程与有效时长。":data.Error.Message));return;}
            var model=data.Value;
            rows.Add(GuiControls.Label("Journal/Duration",model.PlayedMilliseconds.HasValue?(model.PartialDuration?"已记录游玩时间　":"有效游玩时间　")+TimeSpan.FromMilliseconds(model.PlayedMilliseconds.Value).ToString("c"):"有效游玩时间未知"));
            rows.Add(ActionButton("ToggleTechDetail",showTechnicalDetail?"收起技术详情":"展开技术详情",()=>showTechnicalDetail=!showTechnicalDetail,GuiActionRole.Switch,showTechnicalDetail));
            if(model.Entries.Count==0)rows.Add(GuiControls.Label("Journal/Empty",record.Temporary?"临时统计不含个人历程条目。":IsBasicRecord(record)?"基础记录不采集个人历程。":"尚无个人历程条目。"));
            int index=page*PageSize;
            foreach(var entry in model.Entries)
            {
                string key="Journal/Entry/"+(index++);
                rows.Add(GuiControls.Section(key,entry.TimeUtc+"　"+entry.Title+(showTechnicalDetail?"　"+entry.Subject+"　"+entry.Choice:"")));
                if(entry.WalletBefore.HasValue&&entry.WalletAfter.HasValue)rows.Add(GuiControls.Label(key+"/Wallet","结算前后观察到的钱包　"+entry.WalletBefore+" → "+entry.WalletAfter));
                if(showTechnicalDetail&&entry.OriginalOperation.Length>0)rows.Add(GuiControls.Label(key+"/Operation","原订单　"+entry.OriginalOperation));
                int changeIndex=0;
                foreach(var change in entry.Changes)rows.Add(GuiControls.Label(key+"/Change/"+(++changeIndex),AssetTitle(change.Container,change.Definition,context.Scope)+"　"+change.Before+" → "+change.After+(showTechnicalDetail&&change.Instance.Length>0?"　"+change.Instance:"")));
            }
            if(page>0)footer.Add(ActionButton("PrevJournal","上一页",()=>page--));
            if(model.HasMore)footer.Add(ActionButton("NextJournal","下一页",()=>page++));
        }
        private void RenderGrowthBody(ViewContext context,List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null)return;
            var record=selected;
            if(records is not IAdventureOverviewApi overview){rows.Add(GuiControls.Label("Growth/Unavailable",record.Temporary?"临时统计不提供资产成长。":"当前记录不支持资产成长。"));return;}
            var grown=overview.ReadGrowth(record.Id,page*PageSize,PageSize);
            if(!grown.IsSuccess){rows.Add(GuiControls.Label("Growth/Error",record.Temporary?"临时统计不提供资产成长。":grown.Error.Message));return;}
            var model=grown.Value;
            bool basic=IsBasicRecord(record);
            rows.Add(GuiControls.Section("Growth/AssetsTitle","最近资产"));
            rows.Add(GuiControls.TableRow("Growth/AssetsHeader",
                GuiControls.Label("Growth/AssetsHeader/Wallet","金币"),
                GuiControls.Label("Growth/AssetsHeader/Deck","牌组"),
                GuiControls.Label("Growth/AssetsHeader/Relics","遗物")));
            rows.Add(GuiControls.TableRow("Growth/AssetsRow",
                GuiControls.Label("Growth/AssetsRow/Wallet",CountText(model.Wallet," 金币")),
                GuiControls.Label("Growth/AssetsRow/Deck",CountText(model.DeckSize," 张")),
                GuiControls.Label("Growth/AssetsRow/Relics",CountText(model.EquippedRelics," 件"))));
            if(model.Wallet==null&&model.DeckSize==null&&model.EquippedRelics==null)
                rows.Add(GuiControls.Label("Growth/AssetsNote",record.Temporary?"临时统计不含资产快照。":basic?"当前资产未记录；基础记录未采集个人历程与资产变化。":"当前资产未记录。"));
            if(model.PlayedMilliseconds.HasValue)rows.Add(GuiControls.Label("Growth/Duration",Duration(model.PlayedMilliseconds,model.PartialDuration)));
            rows.Add(ActionButton("ToggleTechDetail",showTechnicalDetail?"收起技术详情":"展开技术详情",()=>showTechnicalDetail=!showTechnicalDetail,GuiActionRole.Switch,showTechnicalDetail));
            rows.Add(GuiControls.Section("Growth/ChangesTitle","资产变化"));
            if(model.Changes.Count==0)
            {
                rows.Add(GuiControls.Label("Growth/Empty",record.Temporary?"临时统计不含资产变化。":basic?"基础记录未采集个人历程与资产变化。":"尚无资产变化。"));
                if(page>0)footer.Add(ActionButton("PrevGrowth","上一页",()=>page--));
                return;
            }
            rows.Add(GuiControls.TableRow("Growth/Header",
                GuiControls.Label("Growth/Header/Time","时间"),
                GuiControls.Label("Growth/Header/Title","变化"),
                GuiControls.Label("Growth/Header/Asset","资产"),
                GuiControls.Label("Growth/Header/Amount","数量")));
            int index=page*PageSize;
            foreach(var change in model.Changes)
            {
                string key="Growth/Row/"+(index++);
                string title=SafeText(change.Title,SafeText(change.Event,"资产变化"));
                if(showTechnicalDetail&&change.Instance.Length>0)title+="　"+change.Instance;
                bool noAsset=string.IsNullOrWhiteSpace(change.Container)&&string.IsNullOrWhiteSpace(change.Definition);
                string asset=noAsset?"—":AssetTitle(change.Container,change.Definition,context.Scope);
                string amount=noAsset?"—":change.Before+" → "+change.After;
                rows.Add(GuiControls.TableRow(key,
                    GuiControls.Label(key+"/Time",TimeLabel(change.TimeUtc)),
                    GuiControls.Label(key+"/Title",title),
                    GuiControls.Label(key+"/Asset",asset),
                    GuiControls.Label(key+"/Amount",amount)));
            }
            if(page>0)footer.Add(ActionButton("PrevGrowth","上一页",()=>page--));
            if(model.HasMore)footer.Add(ActionButton("NextGrowth","下一页",()=>page++));
        }
        private IEnumerable<(int Number,ContributionRow Row)> OrderedBattles(RecordInfo record,IReadOnlyList<ContributionRow> rows)
        {
            // Contribution rows are ranked by damage. Only the recorded timeline supplies battle numbers.
            var summary=RunSummary(record.Id);
            var numbers=new Dictionary<string,int>(StringComparer.Ordinal);
            if(summary.IsSuccess)
                foreach(var fight in summary.Value.Battles)numbers[fight.Id]=numbers.Count+1;
            return rows.Select(item=>(Number:numbers.TryGetValue(item.Id,out int n)?n:0,Row:item))
                .OrderBy(entry=>entry.Number==0?int.MaxValue:entry.Number);
        }
        private static string BattleLabel(int position)=>position>0?"战斗 "+position:"场次未记录";
        private void RenderBattlePicker(List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null)return;
            rows.Add(GuiControls.Section("ScopeHeading","选择战斗范围"));
            rows.Add(ActionButton("AllBattles","全部战斗",()=>{battle=null;battleNumber=0;row=null;page=0;choosingBattle=false;},GuiActionRole.Choice,battle==null));
            var available=records.QueryContributions(selected.Id,new ContributionRange(),ContributionGroup.Battle);
            if(!available.IsSuccess)rows.Add(GuiControls.Label("BattlePicker/Error",available.Error.Message));
            else
            {
                rows.Add(GuiControls.TableRow("BattleScopeHeader",
                    GuiControls.Label("BattleScopeHeader/Number","战斗场次"),
                    GuiControls.Label("BattleScopeHeader/Rounds","已记录轮次"),
                    GuiControls.Label("BattleScopeHeader/Team","团队表现"),
                    GuiControls.Label("BattleScopeHeader/Action","操作")));
                if(available.Value.Rows.Count==0)rows.Add(GuiControls.Label("BattlePicker/Empty","尚无已记录的战斗。"));
                var pageRows=OrderedBattles(selected,available.Value.Rows).Skip(page*PageSize).Take(PageSize).ToArray();
                if(pageRows.Length==0&&available.Value.Rows.Count>0)rows.Add(GuiControls.Label("BattlePicker/EmptyPage","此页没有战斗记录。"));
                foreach(var (position,item) in pageRows)
                {
                    string rowKey="BattleRow/"+item.Id;
                    rows.Add(GuiControls.TableRow(rowKey,
                        GuiControls.Label(rowKey+"/Number",BattleLabel(position)),
                        GuiControls.Label(rowKey+"/Rounds",item.StartedRounds+" 轮"),
                        GuiControls.Label(rowKey+"/Team",Format(item)),
                        ActionButton("Battle"+item.Id,battle==item.Id?"当前范围":"选择",()=>{battle=item.Id;battleNumber=position;row=null;page=0;choosingBattle=false;},GuiActionRole.Choice,battle==item.Id)));
                }
                AddPageButtons(footer,page,PageSize,available.Value.Rows.Count,p=>page=p);
            }
            footer.Add(ActionButton("CancelBattleScope","返回统计",()=>{choosingBattle=false;page=0;}));
        }
        private static string RowKey(string team,string id)=>team+"|"+id;
        private string Subject(DptSection section,ContributionRow item,int position,ScopeRef scope)
        {
            string key=item.Id;
            if(section.Team=="Enemies")
            {
                string unit=key;
                int slash=unit.LastIndexOf('/');
                if(slash>0)unit=unit.Substring(0,slash);
                string resolved=unit.Length==0?"":Lookup(ContentKind.Enemy,unit,scope,"");
                return resolved.Length>0?resolved+" "+position:"敌方单位 "+position;
            }
            if(key=="Unattributed"||key.Length==0)return "归属未知";
            if(section.Group==ContributionGroup.Battle)return selected?.Temporary==true?"本场":BattleLabel(position);
            if(section.Group==ContributionGroup.Player&&key==scopes.LocalPlayer.Id)return "本人";
            if(section.Group==ContributionGroup.Source)return Lookup(ContentKind.Card,key,scope,"来源 "+position);
            if(section.Group==ContributionGroup.DamageType&&key.All(c=>char.IsLetter(c))&&key.Any(c=>c>127))return key;
            return GroupName(section.Group)+" "+position;
        }
        private void RenderStatisticsBody(ViewContext context,List<ViewComponent> rows,List<ViewComponent> footer)
        {
            if(selected==null)return;
            var record=selected;
            string id=record.Id;
            var toolbar=new List<ViewComponent>();
            toolbar.Add(GuiControls.Segments("StatsDisplay",new[]{
                ActionButton("DisplayTable","表格",()=>dptMode=DptMode.Table,GuiActionRole.Choice,dptMode==DptMode.Table),
                ActionButton("DisplayBars","进度条",()=>dptMode=DptMode.Bars,GuiActionRole.Choice,dptMode==DptMode.Bars)}));
            bool current=battle!=null&&battle==currentBattleId;
            if(!record.Temporary)toolbar.Add(GuiControls.Segments("StatsScope",new[]{
                ActionButton("ScopeCurrent","本场",()=>{battle=currentBattleId.Length>0?currentBattleId:null;battleNumber=0;row=null;page=0;},GuiActionRole.Choice,current,currentBattleId.Length>0),
                ActionButton("ScopeRun","本局累计",()=>{battle=null;battleNumber=0;row=null;page=0;},GuiActionRole.Choice,battle==null)}));
            toolbar.Add(GuiControls.Segments("StatsTeam",new[]{
                ActionButton("TeamAll","全部",()=>{teamFilter=TeamFilter.All;row=null;page=0;},GuiActionRole.Choice,teamFilter==TeamFilter.All),
                ActionButton("TeamFriendly","友方",()=>{teamFilter=TeamFilter.Friendly;row=null;page=0;},GuiActionRole.Choice,teamFilter==TeamFilter.Friendly),
                ActionButton("TeamEnemy","敌方",()=>{teamFilter=TeamFilter.Enemy;row=null;page=0;},GuiActionRole.Choice,teamFilter==TeamFilter.Enemy)}));
            if(!record.Temporary)toolbar.Add(ActionButton("Scope",battle==null?"范围 · 全部战斗":current&&battleNumber==0?"范围 · 当前战斗":"范围 · "+BattleLabel(battleNumber),()=>{choosingBattle=true;page=0;}));
            if(teamFilter!=TeamFilter.Enemy)toolbar.Add(statsPicker.Field("Group","按"+GroupName(group)+"查看",
                ()=>Enum.GetValues(typeof(ContributionGroup)).Cast<ContributionGroup>().Select(by=>
                    ActionButton("Group/"+by,GroupName(by),()=>{group=by;row=null;page=0;},GuiActionRole.Choice,group==by))));
            if(!record.Sealed&&!record.Temporary)toolbar.Add(ActionButton("Seal","封存到当前步骤",()=>
            {
                var saved=records.SealRecording(id);
                if(saved.IsSuccess){selected=saved.Value;message="已封存到当前最新步骤。";}
                else message=saved.Error.Message;
            }));
            rows.Add(GuiControls.Row("StatsToolbar",toolbar.ToArray()));
            var sections=new List<DptSection>();
            var errors=new List<string>();
            if(teamFilter!=TeamFilter.Enemy)
            {
                var friendly=records.QueryContributions(id,new ContributionRange(battleId:battle,team:CombatTeam.Players),group);
                if(friendly.IsSuccess)sections.Add(new DptSection("Players",friendly.Value,group));
                else errors.Add("友方："+friendly.Error.Message);
            }
            if(teamFilter!=TeamFilter.Friendly)
            {
                var enemy=records.QueryContributions(id,new ContributionRange(battleId:battle,team:CombatTeam.Enemies),ContributionGroup.Executor);
                if(enemy.IsSuccess)sections.Add(new DptSection("Enemies",enemy.Value,ContributionGroup.Executor));
                else errors.Add("敌方："+enemy.Error.Message);
            }
            for(int i=0;i<errors.Count;i++)rows.Add(GuiControls.Label("Stats/Error/"+i,errors[i]));
            bool multi=sections.Count>1;
            foreach(var section in sections)
            {
                var stats=section.Summary;
                string prefix=multi?(section.Team=="Enemies"?"敌方：":"友方："):"";
                if(stats.Team.OutputDpt==null)rows.Add(GuiControls.Label("Stats/Note/"+section.Team+"/Dpt",prefix+(stats.Team.StartedRounds==0?"尚无可确认的团队回合分母。":"部分回合起点缺失，仅显示已知分子和回合数。")));
                if(stats.Opening.Sequences.Count>0)rows.Add(GuiControls.Label("Stats/Note/"+section.Team+"/Opening",prefix+"开场段　损血 "+stats.Opening.HealthLost+"　破盾 "+stats.Opening.ShieldAbsorbed));
                if(stats.Unattributed.Sequences.Count>0)rows.Add(GuiControls.Label("Stats/Note/"+section.Team+"/Unattributed",prefix+"队内未归属　损血 "+stats.Unattributed.HealthLost+"　破盾 "+stats.Unattributed.ShieldAbsorbed));
                if(stats.Unverified.Sequences.Count>0)rows.Add(GuiControls.Label("Stats/Note/"+section.Team+"/Unverified",prefix+"阵营、结算或原轮次待核对　"+stats.Unverified.Sequences.Count+" 步"));
                if(stats.Gaps.Count>0)rows.Add(GuiControls.Label("Stats/Note/"+section.Team+"/Gaps",prefix+"记录缺口　"+GapSummary(stats.Gaps)));
            }
            var entries=new List<DptEntry>();
            foreach(var section in sections)
            {
                if(section.Group==ContributionGroup.Battle&&!record.Temporary)
                {
                    foreach(var entry in OrderedBattles(record,section.Summary.Rows))
                        entries.Add(new DptEntry(section,entry.Row,entry.Number));
                    continue;
                }
                int position=0;
                foreach(var item in section.Summary.Rows)entries.Add(new DptEntry(section,item,++position));
            }
            if(row!=null)
            {
                DptEntry? chosen=null;
                foreach(var entry in entries)if(RowKey(entry.Section.Team,entry.Row.Id)==row){chosen=entry;break;}
                if(chosen==null)rows.Add(GuiControls.Label("RowDetail/Missing","该分项已变化或不存在。"));
                else
                {
                    var item=chosen.Row;
                    rows.Add(GuiControls.Section("RowDetail/Heading","分项结算明细 · "+Subject(chosen.Section,item,chosen.Position,context.Scope)));
                    rows.Add(GuiControls.Label("RowDetail/Summary",Format(item)));
                    if(item.Sequences.Count==0)rows.Add(GuiControls.Label("RowDetail/Empty","该分项没有可查看的结算记录。"));
                    int itemNumber=page*PageSize;
                    foreach(long sequence in item.Sequences.Skip(page*PageSize).Take(PageSize))
                        rows.Add(ActionButton("Step"+sequence,"结算记录 "+(++itemNumber)+"（点击查看详情）",()=>{detail=sequence;showTechnicalDetail=false;}));
                    AddPageButtons(footer,page,PageSize,item.Sequences.Count,p=>page=p);
                }
                footer.Add(ActionButton("AllRows","返回分项",()=>{row=null;page=0;}));
                return;
            }
            var pageEntries=entries.Skip(page*PageSize).Take(PageSize).ToArray();
            if(sections.Count>0)
            {
                if(dptMode==DptMode.Table)
                {
                    rows.Add(GuiControls.TableRow("Stats/Header",
                        GuiControls.Label("Stats/Header/Team","阵营"),
                        GuiControls.Label("Stats/Header/Subject","对象"),
                        GuiControls.Label("Stats/Header/Output","输出 DPT"),
                        GuiControls.Label("Stats/Header/Health","生命 DPT"),
                        GuiControls.Label("Stats/Header/Shield","破盾 DPT"),
                        GuiControls.Label("Stats/Header/Totals","损血 / 护盾 / 轮次")));
                    foreach(var section in sections)
                    {
                        var stats=section.Summary;
                        bool enemy=section.Team=="Enemies";
                        string key="Stats/Team/"+section.Team;
                        rows.Add(GuiControls.TableRow(key,
                            GuiControls.Label(key+"/Team",enemy?"敌":"友"),
                            GuiControls.Label(key+"/Subject",enemy?"敌方合计":"全队合计"),
                            GuiControls.Label(key+"/Output",NumberText(stats.Team.OutputDpt)),
                            GuiControls.Label(key+"/Health",NumberText(stats.Team.HealthDpt)),
                            GuiControls.Label(key+"/Shield",NumberText(stats.Team.ShieldDpt)),
                            GuiControls.Label(key+"/Totals",stats.Team.HealthLost+" / "+stats.Team.ShieldAbsorbed+" / "+stats.Team.StartedRounds+" 轮")));
                    }
                    foreach(var entry in pageEntries)
                    {
                        var section=entry.Section;var item=entry.Row;
                        bool enemy=section.Team=="Enemies";
                        string rowKey=RowKey(section.Team,item.Id);
                        string key="Stats/Row/"+rowKey;
                        rows.Add(GuiControls.TableRow(key,
                            GuiControls.Label(key+"/Team",enemy?"敌":"友"),
                            ActionButton("Stat."+rowKey,Subject(section,item,entry.Position,context.Scope),()=>{row=rowKey;page=0;},GuiActionRole.Choice),
                            GuiControls.Label(key+"/Output",NumberText(item.OutputDpt)),
                            GuiControls.Label(key+"/Health",NumberText(item.HealthDpt)),
                            GuiControls.Label(key+"/Shield",NumberText(item.ShieldDpt)),
                            GuiControls.Label(key+"/Totals",item.HealthLost+" / "+item.ShieldAbsorbed+" / "+item.StartedRounds+" 轮")));
                    }
                }
                else
                {
                    foreach(var section in sections)
                    {
                        var stats=section.Summary;bool enemy=section.Team=="Enemies";long total=section.Total;
                        string label=(enemy?"敌":"友")+" · "+(enemy?"敌方合计":"全队合计")+"　总伤害 "+total+"　DPT "+NumberText(stats.Team.OutputDpt)+"　占比 "+ShareText(total,total);
                        rows.Add(GuiControls.Progress("Stats/TeamBar/"+section.Team,label,total>0?1:0));
                    }
                    foreach(var entry in pageEntries)
                    {
                        var section=entry.Section;var item=entry.Row;bool enemy=section.Team=="Enemies";
                        string rowKey=RowKey(section.Team,item.Id);
                        long total=item.HealthLost+item.ShieldAbsorbed;
                        string label=(enemy?"敌":"友")+" · "+Subject(section,item,entry.Position,context.Scope)+"　总伤害 "+total+"　DPT "+NumberText(item.OutputDpt)+"　占比 "+ShareText(total,section.Total);
                        rows.Add(GuiControls.Row("Stats/BarRow/"+rowKey,
                            GuiControls.Progress("Stats/Bar/"+rowKey,label,section.Total>0?(double)total/section.Total:0),
                            ActionButton("Stat."+rowKey,"明细",()=>{row=rowKey;page=0;})));
                    }
                }
            }
            if(entries.Count==0)rows.Add(GuiControls.Label("Stats/Empty",sections.Count==0?"没有可读取的贡献统计。":"当前范围内没有可统计的伤害记录。"));
            else if(pageEntries.Length==0)rows.Add(GuiControls.Label("Stats/EmptyPage","此页没有分项记录，请返回上一页。"));
            AddPageButtons(footer,page,PageSize,entries.Count,p=>page=p);
        }
        private static string SafeText(string? value,string fallback)=>string.IsNullOrWhiteSpace(value)?fallback:value!;
        private static string NumberText(double? n)=>n?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
        private string Lookup(ContentKind kind,string id,ScopeRef scope,string fallback)
        {
            if(content==null||string.IsNullOrWhiteSpace(id))return fallback;
            var found=content.ResolveNative(kind,id,scope);
            return found.IsSuccess&&found.Value.IsAvailable&&found.Value.Name!=id?SafeText(found.Value.Name,fallback):fallback;
        }
        private string AssetTitle(string area,string id,ScopeRef scope)=>area switch
        {
            "Wallet"=>"金币","Shop"=>"占卜次数",
            "Deck" or "Reserve"=>(area=="Deck"?"牌组":"未装备")+" · "+Lookup(ContentKind.Card,id,scope,"卡牌"),
            "Relic" or "StoredRelic"=>(area=="Relic"?"已装备":"背包")+" · "+Lookup(ContentKind.Relic,id,scope,"遗物"),
            "Blessing"=>Lookup(ContentKind.Blessing,id,scope,"祝福"),
            "Enchantment"=>Lookup(ContentKind.Enchantment,id,scope,"附魔"),
            _=>string.IsNullOrWhiteSpace(area)?"物品":area
        };
        private static string RetentionDetailName(RecordDetailLevel level)=>level switch
        {
            RecordDetailLevel.Basic=>"基础",RecordDetailLevel.Detailed=>"详细",RecordDetailLevel.Complete=>"完整",_=>"未记录"
        };
        internal static string EventTitle(RecordEventKind kind)=>kind switch
        {
            RecordEventKind.AdventureOpened=>"开始冒险",RecordEventKind.AdventureResumed=>"继续冒险",
            RecordEventKind.AdventureClosed=>"结束冒险",RecordEventKind.BattleOpened=>"进入战斗",
            RecordEventKind.BattleClosed=>"战斗结束",RecordEventKind.RoundOpened=>"回合开始",
            RecordEventKind.EffectSettled=>"效果结算",RecordEventKind.UnitRetired=>"单位离场",
            RecordEventKind.MapAdvanced=>"地图推进",RecordEventKind.RandomDraw=>"随机抽取",
            RecordEventKind.CoverageGap=>"记录缺失",RecordEventKind.MediaCue=>"音画演出",
            RecordEventKind.CardPaid=>"打出卡牌",RecordEventKind.ActionSettled=>"行动结算",
            RecordEventKind.CardEffectProgress=>"卡牌效果",RecordEventKind.AttributionResolved=>"贡献归属",
            RecordEventKind.BattleResult=>"战斗结果",
            _=>"战斗记录"
        };
        private static string LabelFact(RecordFact f)
        {
            string subject=f.Before!=null?SafeText(f.Before.Name,"未命名对象")+" · ":"";
            string impact=(f.HealthLost>0?" · 损血 "+f.HealthLost:"")+(f.ShieldAbsorbed>0?" · 破盾 "+f.ShieldAbsorbed:"");
            return subject+EventTitle(f.Kind)+impact;
        }
        private static string GroupName(ContributionGroup group)=>group switch{ContributionGroup.Player=>"玩家",ContributionGroup.Executor=>"执行单位",ContributionGroup.Source=>"来源",
            ContributionGroup.DamageType=>"伤害类型",ContributionGroup.Round=>"回合",_=>"战斗"};
        private static string Format(ContributionRow row)
        {
            return "输出 DPT "+NumberText(row.OutputDpt)+"　生命 "+NumberText(row.HealthDpt)+"　破盾 "+NumberText(row.ShieldDpt)+
                "　损血 "+row.HealthLost+" + 护盾 "+row.ShieldAbsorbed+" / "+row.StartedRounds+" 轮";
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(book is {Advanced:false})
            {
                if(!book.Activate(action))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"对局记录已更新。");
                return views.Refresh(panel!);
            }
            if(playback.Visible)
            {
                var result=playback.Click(action);
                if(!playback.Visible)book?.ClosedAnalysis();
                return result;
            }
            if(opened.HasValue&&statsPicker.Handle(action.Key,action.Value))return views.Refresh(panel!);
            if(!opened.HasValue||!actions.TryGetValue(action.Key,out var apply))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该记录页已变化。");
            if(book is {Advanced:true}&&action.Key=="Close")
            {
                ResetSelected();RefreshList();
                book.ReturnFromTools();
            }
            else apply();
            return views.Refresh(panel!);
        }
        public void Dispose()
        {
            activity?.Dispose();lifetime.Dispose();Clear();
            foreach(var handle in handles.AsEnumerable().Reverse())views.Unregister(handle);
            handles.Clear();
        }
    }
}
