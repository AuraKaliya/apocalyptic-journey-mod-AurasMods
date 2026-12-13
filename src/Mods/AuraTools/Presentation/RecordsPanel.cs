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
        private readonly Aura.Core.Api.Capabilities.IBusinessCapabilities capabilities;
        private Aura.Core.Api.Capabilities.CapabilityCall<ContributionSummary,string?> score=null!;
        private readonly IRecordApi records;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly ReplayPanel playback;
        private readonly List<ViewRegistration> handles=new List<ViewRegistration>();
        private readonly Dictionary<string,Action> actions=new Dictionary<string,Action>(StringComparer.Ordinal);
        private ScopeRef? opened;
        private IDisposable? readOnly;
        private ViewRegistration? panel;
        private RecordInfo? selected;
        private HistoricalReplayList? historical;
        private IDisposable? readingHistory;
        private PlaybackSession? readyHistory;
        private string? historyOwner;
        private ContributionGroup group=ContributionGroup.Player;
        private string? battle,row;
        private int page;
        private bool facts,choosingBattle,journal;
        private long? detail;
        private string message="";

        private readonly ToolPreferences tools;
        private readonly PlayerWindowLifetime lifetime;
        internal RecordsPanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;
            capabilities=session.GetService<Aura.Core.Api.Capabilities.IBusinessCapabilities>().Value.CreateFeature();
            records=session.GetService<IRecordApi>().Value;views=session.GetService<IViewApi>().Value;
            choices=session.GetService<IChoiceApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;
            lifetime=new PlayerWindowLifetime(scopes,"AdventureRecords");
            playback=new ReplayPanel(session,()=>{if(panel!=null)views.Refresh(panel);});
        }
        internal Result<Unit> Register()
        {
            var ranking=RecordCapabilities.Register(capabilities);
            if(!ranking.IsSuccess)return Result<Unit>.Failure(ranking.Error);
            score=ranking.Value;
            var window=views.RegisterView(new ViewDefinition("AdventureRecords","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.12f,.10f,.88f,.88f)),capturesInput:true),Render,Click);
            if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);
            panel=window.Value;handles.Add(panel);
            var gui=((IGuiSource)views).Gui;
            foreach(var entry in new[]{
                new GuiEntry("History","冒险历程与回放",GuiArea.Settings,_=>{Clear();views.Refresh(panel);},order:30,group:"记录与回放"),
                new GuiEntry("BattleStatistics","本场贡献与 DPT",GuiArea.Settings,_=>{Clear();views.Refresh(panel);},lifetime:ScopeKind.Battle,order:31,group:"记录与回放")})
            {
                var result=gui.Register(entry,c=>Open(c.Scope),
                    c=>entry.Lifetime!=ScopeKind.Battle||tools.On(c.Scope,"Statistics"));
                if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
            }
            var lobby=RegisterLobby(gui);if(!lobby.IsSuccess)return lobby;
            var map=RegisterMapRecords(gui);if(!map.IsSuccess)return map;
            return lifetime.Observe(()=>{Clear();views.Refresh(panel);});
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
                var book=records.StartRecording(scope,scopes.LocalPlayer);
                if(book.IsSuccess){selected=book.Value;ShowCurrentBattle();}
                else message=book.Error.Message;
            }
            return views.Refresh(panel!);
        }
        private void ShowCurrentBattle()
        {
            if(selected==null||opened?.Kind!=ScopeKind.Battle)return;
            var cp=records.GetCheckpoint(selected.Id,long.MaxValue);
            if(cp.IsSuccess)battle=cp.Value.BattleId;
        }
        private void Clear()
        {
            lifetime.Close();
            LeaveHistory();
            playback.Dispose();
            readOnly?.Dispose();readOnly=null;opened=null;selected=null;historical=null;row=null;battle=null;detail=null;
            ResetHistorical();facts=false;choosingBattle=false;journal=false;page=0;actions.Clear();factHistory.Clear();factCursor=0;message="";
        }
        private ViewComponent Render(ViewContext context)
        {
            if(!opened.HasValue)return new ViewComponent("Hidden",ComponentKind.Hidden);
            if(historyOwner!=null&&(!scopes.HasLocalPlayer||historyOwner!=scopes.LocalPlayer.Id))LeaveHistory();
            if(playback.Visible)return playback.Render();
            actions.Clear();
            var rows=new List<ViewComponent>();
            void Label(string text)=>rows.Add(new ViewComponent("Line"+rows.Count,ComponentKind.Text,text));
            void Button(string key,string label,Action action){actions.Add(key,action);rows.Add(new ViewComponent(key,ComponentKind.Button,label));}
            void Pages(int count)
            {
                if(page>0)Button("Prev","上一页",()=>page--);
                if((page+1)*PageSize<count)Button("Next","下一页",()=>page++);
            }
            void LoadHistory()
            {
                LeaveHistory();historyOwner=scopes.HasLocalPlayer?scopes.LocalPlayer.Id:null;
                var job=playback.ListV17(found=>
                {
                    readingHistory=null;
                    if(found.IsSuccess){historical=found.Value;page=0;message="";}else message=found.Error.Message;
                    if(panel!=null&&opened.HasValue)views.Refresh(panel);
                });
                if(job.IsSuccess){readingHistory=job.Value;message="正在读取本人旧记录。";}else message=job.Error.Message;
            }
            void ReadOriginal(HistoricalReplay original)
            {
                var job=playback.OpenV17(original,result=>
                {
                    readingHistory=null;if(result.IsSuccess){readyHistory=result.Value;message=original.Title;}else message=result.Error.Message;
                    if(panel!=null&&opened.HasValue)views.Refresh(panel);
                });
                if(job.IsSuccess){readingHistory=job.Value;message="正在校验原时间线、检查点和附件。";}else message=job.Error.Message;
            }
            if(readingHistory!=null)
            {
                Button("CancelHistory","取消读取",()=>{readingHistory?.Dispose();readingHistory=null;message="";});
            }
            else if(readyHistory!=null)
            {
                Button("EnterV17","进入已校验的旧回放",()=>{var ready=readyHistory!;readyHistory=null;message=playback.EnterV17(ready);});
                Button("BackToV17","返回旧回放目录",()=>{playback.ReleaseV17(readyHistory!);readyHistory=null;message="";});
            }
            else if(historical!=null)
            {
                foreach(var issue in historical.Issues)Label(issue);
                if(historical.Items.Count==0)Label("未找到属于本人的 V17 旧回放。可将 .aurareplay 放入本人 ModsData/AuraCore/ReplayImports。");
                foreach(var item in historical.Items.Skip(page*PageSize).Take(PageSize))
                    Button("Legacy"+rows.Count,item.Title+"　"+item.Source+"　"+item.CreatedUtc,()=>ReadOriginal(item));
                Pages(historical.Items.Count);Button("LegacyRefresh","重新读取旧记录",LoadHistory);
                Button("CurrentLibrary","返回当前记录",LeaveHistory);
            }
            else if(selected==null)
            {
                if(records is IHistoricalAdventureJournalApi original)
                {
                    if(viewingOldJournal)
                    {
                        HistoricalJournal(original,Label,Button);Button("CloseHistorical","关闭",Clear);
                        return new ViewComponent("Body",ComponentKind.Scroll,children:rows);
                    }
                    Button("OriginalJournal","旧版冒险历程",()=>{viewingOldJournal=true;historicalOwner=scopes.HasLocalPlayer?scopes.LocalPlayer.Id:null;page=0;});
                }
                var list=records.ListRecords();
                if(!list.IsSuccess)Label(list.Error.Message);
                else if(list.Value.Count==0)Label("这个玩家尚无冒险记录。");
                else
                {
                    foreach(var item in list.Value.Skip(page*PageSize).Take(PageSize))
                    {
                        if(!item.Readable){Label(item.Name+"　"+item.StatusReason);continue;}
                        Button("Record"+item.Id,item.Name+"　"+(item.Sealed?"已封存":"冒险记录")+"　"+item.LastSequence+" 步",()=>{selected=item;page=0;});
                    }
                    Pages(list.Value.Count);
                }
            }
            else
            {
                string id=selected.Id;
                Label(selected.Name+"　"+(selected.Sealed?"已封存":"冒险记录")+"　视角 "+selected.Perspective);
                Button("OpenReplay","回放、导出及隔离分析",()=>message=playback.Open(selected,scopes.LocalPlayer,detail));
                Button("Records","所有冒险",()=>{journal=false;selected=null;page=0;row=null;detail=null;battle=null;facts=false;choosingBattle=false;message="";});
                if(records is IAdventureJournalApi history)
                {
                    Button("Journal",journal?"返回战斗记录":"本人历程与有效时长",()=>{journal=!journal;page=0;detail=null;});
                    if(journal)
                    {
                        var data=history.ReadJournal(id,page*PageSize,PageSize);
                        if(!data.IsSuccess)Label(data.Error.Message);
                        else
                        {
                            var model=data.Value;
                            Label(model.PlayedMilliseconds.HasValue?(model.PartialDuration?"已记录游玩时间　":"有效游玩时间　")+
                                TimeSpan.FromMilliseconds(model.PlayedMilliseconds.Value).ToString("c"):"有效游玩时间未知");
                            foreach(var entry in model.Entries)
                            {
                                Label(entry.TimeUtc+"　"+entry.Title+(entry.Subject.Length==0?"":"　"+entry.Subject)+(entry.Choice.Length==0?"":"　"+entry.Choice));
                                if(entry.WalletBefore.HasValue&&entry.WalletAfter.HasValue)Label("结算前后观察到的钱包　"+entry.WalletBefore+" → "+entry.WalletAfter);
                                if(entry.OriginalOperation.Length>0)Label("原订单　"+entry.OriginalOperation);
                                foreach(var change in entry.Changes)Label(change.Container+"　"+change.Definition+"　"+change.Before+" → "+change.After+
                                    (change.Instance.Length==0?"":"　"+change.Instance));
                            }
                            if(page>0)Button("PrevJournal","上一页",()=>page--);
                            if(model.HasMore)Button("NextJournal","下一页",()=>page++);
                        }
                        Button("CloseJournal","关闭",Clear);
                        return new ViewComponent("Body",ComponentKind.Scroll,children:rows);
                    }
                }
                if(detail.HasValue)
                {
                    var query=records.QueryRecords(id,detail.Value-1,1);
                    var item=query.IsSuccess?query.Value.FirstOrDefault(f=>f.Sequence==detail.Value):null;
                    if(item==null)Label("这一步的原始记录暂不可读。");
                    else
                    {
                        Label("第 "+item.Sequence+" 步　"+item.Kind+"　回合 "+(item.RoundId??"未分配"));
                        Label("操作 "+item.OperationId+"　步骤 "+item.StepId);
                        Label("来源 "+item.Source+"　执行者 "+item.ExecutorId+"　主人 "+(item.OwnerId??"未归属")+"　控制者 "+(item.ControllerId??"未归属"));
                        if(item.Before!=null&&item.After!=null)Label(item.Before.Name+"　生命 "+item.Before.Health+" → "+item.After.Health+"　护盾 "+item.Before.Shield+" → "+item.After.Shield);
                        if(item.Effect.HasValue)Label((item.Outcome?.ToString()??"待核对")+"　损血 "+item.HealthLost+"　破盾 "+item.ShieldAbsorbed+"　过量 "+item.Overkill+"　限伤 "+item.Limited);
                        if(item.Draw!=null)Label("随机流 "+item.Draw.Stream+"　游标 "+item.Draw.CursorBefore+" → "+item.Draw.CursorAfter+"　结果 "+string.Join("、",item.Draw.Selected));
                        if(item.Detail.Length!=0)Label(item.Detail);
                    }
                    Button("Back","返回明细",()=>detail=null);
                }
                else if(choosingBattle)
                {
                    Button("AllBattles","全部战斗",()=>{battle=null;row=null;page=0;choosingBattle=false;});
                    var available=records.QueryContributions(id,new ContributionRange(),ContributionGroup.Battle);
                    if(!available.IsSuccess)Label(available.Error.Message);
                    else
                    {
                        foreach(var item in available.Value.Rows.Skip(page*PageSize).Take(PageSize))
                            Button("Battle"+item.Id,"战斗 "+item.Id+"　"+item.StartedRounds+" 轮",()=>{battle=item.Id;row=null;page=0;choosingBattle=false;});
                        Pages(available.Value.Rows.Count);
                    }
                }
                else if(facts)
                {
                    var pageRows=records.QueryRecords(id,factCursor,PageSize+1);
                    if(!pageRows.IsSuccess)Label(pageRows.Error.Message);
                    else
                    {
                        foreach(var item in pageRows.Value.Take(PageSize))Button("Fact"+item.Sequence,LabelFact(item),()=>detail=item.Sequence);
                        if(factHistory.Count>0)Button("PrevFacts","上一页",()=>factCursor=factHistory.Pop());
                        if(pageRows.Value.Count>PageSize)Button("NextFacts","下一页",()=>{factHistory.Push(factCursor);factCursor=pageRows.Value[PageSize-1].Sequence;});
                    }
                    Button("Statistics","贡献统计",()=>{facts=false;page=0;});
                }
                else
                {
                    var result=records.QueryContributions(id,new ContributionRange(battle),group);
                    if(!result.IsSuccess)Label(result.Error.Message);
                    else
                    {
                        var stats=result.Value;
                        Label("队伍 "+Format(stats.Team));
                        if(stats.Team.OutputDpt==null)Label(stats.Team.StartedRounds==0?"尚无可确认的团队回合分母。":"部分回合起点缺失，仅显示已知分子和回合数。");
                        if(stats.Opening.Sequences.Count>0)Label("开场段　损血 "+stats.Opening.HealthLost+"　破盾 "+stats.Opening.ShieldAbsorbed);
                        if(stats.Unattributed.Sequences.Count>0)Label("队内未归属　损血 "+stats.Unattributed.HealthLost+"　破盾 "+stats.Unattributed.ShieldAbsorbed);
                        if(stats.Unverified.Sequences.Count>0)Label("阵营、结算或原轮次待核对　"+stats.Unverified.Sequences.Count+" 步");
                        if(row==null)
                        {
                            Button("Group","按"+GroupName(group)+"查看 · 切换",()=>{group=(ContributionGroup)(((int)group+1)%Enum.GetValues(typeof(ContributionGroup)).Length);page=0;});
                            foreach(var item in stats.Rows.Skip(page*PageSize).Take(PageSize))
                                Button("Row"+rows.Count,item.Id+"　"+Format(item),()=>{row=item.Id;page=0;});
                            Pages(stats.Rows.Count);
                        }
                        else
                        {
                            var selectedRow=stats.Rows.FirstOrDefault(r=>r.Id==row);
                            if(selectedRow!=null)foreach(long sequence in selectedRow.Sequences.Skip(page*PageSize).Take(PageSize))
                                Button("Step"+sequence,"原始步骤 #"+sequence,()=>detail=sequence);
                            Pages(selectedRow?.Sequences.Count??0);
                            Button("AllRows","返回分项",()=>{row=null;page=0;});
                        }
                    }
                    Button("Scope",battle==null?"范围 · 全部战斗":"范围 · 战斗 "+battle,()=>{choosingBattle=true;page=0;});
                    Button("Timeline","冒险时间线",()=>{facts=true;factCursor=0;factHistory.Clear();});
                    if(!selected.Sealed)Button("Seal","封存到当前步骤",()=>
                    {var saved=records.SealRecording(id);if(saved.IsSuccess){selected=saved.Value;message="已封存到第 "+selected.LastSequence+" 步。";}else message=saved.Error.Message;});
                }
            }
            if(message.Length!=0)Label(message);
            if(historical==null&&readingHistory==null&&readyHistory==null&&scopes.HasLocalPlayer)Button("LegacyLibrary","本人旧回放 · V17",LoadHistory);
            Button("Refresh","刷新",()=>{});
            Button("Close","关闭",Clear);
            return new ViewComponent("Window",ComponentKind.Column,children:new[]{new ViewComponent("Rows",ComponentKind.Scroll,children:rows)});
        }
        private long factCursor;
        private void LeaveHistory()
        {
            readingHistory?.Dispose();readingHistory=null;
            if(readyHistory!=null)playback.ReleaseV17(readyHistory);
            readyHistory=null;historyOwner=null;historical=null;message="";page=0;
        }
        private readonly Stack<long> factHistory=new Stack<long>();
        private static string LabelFact(RecordFact f)=>"#"+f.Sequence+"　"+f.Kind+(f.Source.Length==0?"":"　"+f.Source);
        private static string GroupName(ContributionGroup group)=>group switch{ContributionGroup.Player=>"玩家",ContributionGroup.Executor=>"执行单位",ContributionGroup.Source=>"来源",
            ContributionGroup.DamageType=>"伤害类型",ContributionGroup.Round=>"回合",_=>"战斗"};
        private static string Format(ContributionRow row)
        {
            string Number(double? n)=>n?.ToString("0.##",CultureInfo.CurrentCulture)??"—";
            return "输出 DPT "+Number(row.OutputDpt)+"　生命 "+Number(row.HealthDpt)+"　破盾 "+Number(row.ShieldDpt)+
                "　损血 "+row.HealthLost+" + 护盾 "+row.ShieldAbsorbed+" / "+row.StartedRounds+" 轮";
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(playback.Visible)return playback.Click(action);
            if(!opened.HasValue||!actions.TryGetValue(action.Key,out var apply))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该记录页已变化。");
            apply();return views.Refresh(panel!);
        }
        public void Dispose()
        {
            lifetime.Dispose();Clear();
            foreach(var handle in handles.AsEnumerable().Reverse())views.Unregister(handle);
            handles.Clear();
        }
    }
}
