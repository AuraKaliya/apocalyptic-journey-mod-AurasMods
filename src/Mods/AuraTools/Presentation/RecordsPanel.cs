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
        private readonly Aura.Core.Api.Capabilities.IBusinessCapabilities capabilities;
        private Aura.Core.Api.Capabilities.CapabilityCall<ContributionSummary,string?> score=null!;
        private readonly IRecordApi records;
        private readonly IContentApi? content;
        private int battleNumber;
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
        private ContributionGroup group=ContributionGroup.Player;
        private string? battle,row;
        private int page;
        private bool facts,choosingBattle,journal,showTechnicalDetail;
        private long? detail;
        private string message="";

        private readonly ToolPreferences tools;
        private readonly PlayerWindowLifetime lifetime;
        internal RecordsPanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;
            var catalog=session.GetService<IContentApi>();if(catalog.IsSuccess)content=catalog.Value;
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
            battleNumber=0;
            var cp=records.GetCheckpoint(selected.Id,long.MaxValue);
            if(cp.IsSuccess)battle=cp.Value.BattleId;
        }
        private void Clear()
        {
            lifetime.Close();
            playback.Dispose();
            playback.ResetHistory();
            readOnly?.Dispose();readOnly=null;opened=null;selected=null;row=null;battle=null;detail=null;
            facts=false;choosingBattle=false;journal=false;showTechnicalDetail=false;page=0;actions.Clear();factHistory.Clear();factCursor=0;message="";
        }
        private ViewComponent Render(ViewContext context)
        {
            if(!opened.HasValue)return new ViewComponent("Hidden",ComponentKind.Hidden);
            if(playback.Visible)return playback.Render();
            actions.Clear();
            int keySeq=0;
            string NextKey(string prefix)=>prefix+(keySeq++);
            ViewComponent Text(string text)=>GuiControls.Label(NextKey("Text"),text);
            ViewComponent Btn(string key,string label,Action action,GuiActionRole role=GuiActionRole.Standard,bool selectedFlag=false,bool enabled=true)
            {
                actions.Add(key,action);
                return role switch
                {
                    GuiActionRole.Primary=>GuiControls.Primary(key,label,enabled),
                    GuiActionRole.Danger=>GuiControls.Danger(key,label,enabled),
                    GuiActionRole.Choice=>GuiControls.Choice(key,label,selectedFlag,enabled),
                    GuiActionRole.Switch=>GuiControls.Switch(key,label,selectedFlag,enabled),
                    _=>GuiControls.Action(key,label,enabled)
                };
            }
            void AddPages(List<ViewComponent> target,int count,string prevKey="Prev",string nextKey="Next")
            {
                if(page>0)target.Add(Btn(prevKey,"上一页",()=>page--));
                if((page+1)*PageSize<count)target.Add(Btn(nextKey,"下一页",()=>page++));
            }
            var footerItems=new List<ViewComponent>();
            if(selected==null)
            {
                var header=new ViewComponent("RecordsHeader",ComponentKind.Column,children:new[]{
                    GuiControls.Heading("RecordsTitle","冒险资料库 · 选择场次"),
                    Text("请先选择一场冒险记录，再查看战况统计、时间线或进入回放。")});
                var bodyItems=new List<ViewComponent>();
                var list=records.ListRecords();
                if(!list.IsSuccess)bodyItems.Add(Text(list.Error.Message));
                else if(list.Value.Count==0)bodyItems.Add(Text("这个玩家尚无冒险记录。"));
                else
                {
                    bodyItems.Add(GuiControls.TableRow("RecordsTableHeader",Text("场次名称"),Text("状态"),Text("记录进度"),Text("操作")));
                    foreach(var item in list.Value.Skip(page*PageSize).Take(PageSize))
                    {
                        string name=SafeText(item.Name,"未命名冒险");
                        if(!item.Readable)
                        {
                            bodyItems.Add(GuiControls.TableRow(NextKey("RecordRow"),Text(name),Text("不可读"),Text(SafeText(item.StatusReason,"无法读取")),Text("—")));
                            continue;
                        }
                        bodyItems.Add(GuiControls.TableRow(NextKey("RecordRow"),Text(name),Text(item.Sealed?"已封存":"进行中"),
                            Text(item.LastSequence+" 步"),Btn("Record"+item.Id,"选择场次",()=>{selected=item;page=0;showTechnicalDetail=false;},GuiActionRole.Primary)));
                    }
                    AddPages(footerItems,list.Value.Count);
                }
                if(message.Length!=0)footerItems.Add(Text(message));
                footerItems.Add(Btn("Refresh","刷新",()=>{}));
                footerItems.Add(Btn("Close","关闭",Clear));
                return GuiControls.Workspace("RecordsWorkspace",header,GuiControls.List("RecordList",bodyItems),GuiControls.Row("RecordsFooter",footerItems.ToArray()));
            }
            string id=selected.Id;
            string recordTitle=SafeText(selected.Name,"未命名冒险");
            var headerLines=new List<ViewComponent>{
                GuiControls.Heading("RecordTitle",recordTitle+" · "+(selected.Sealed?"已封存":"进行中")+(selected.Perspective==scopes.LocalPlayer.Id?" · 本人视角":""))};
            var navButtons=new List<ViewComponent>{
                Btn("OpenReplay","回放、导出及隔离分析",()=>message=playback.Open(selected,scopes.LocalPlayer,detail),GuiActionRole.Primary),
                Btn("Records","切换场次",()=>{journal=false;selected=null;page=0;row=null;detail=null;battle=null;facts=false;choosingBattle=false;showTechnicalDetail=false;message="";})};
            if(!detail.HasValue&&!choosingBattle)
            {
                var modeTabs=new List<ViewComponent>{
                    Btn("Statistics","贡献统计",()=>{journal=false;facts=false;page=0;detail=null;showTechnicalDetail=false;},GuiActionRole.Choice,!journal&&!facts),
                    Btn("Timeline","冒险时间线",()=>{journal=false;facts=true;factCursor=0;factHistory.Clear();detail=null;showTechnicalDetail=false;},GuiActionRole.Choice,!journal&&facts)};
                if(records is IAdventureJournalApi)
                    modeTabs.Add(Btn("Journal","本人历程与有效时长",()=>{journal=true;facts=false;page=0;detail=null;showTechnicalDetail=false;},GuiActionRole.Choice,journal));
                navButtons.Add(GuiControls.Segments("RecordModeTabs",modeTabs.ToArray()));
            }
            headerLines.Add(GuiControls.Row("RecordHeaderNav",navButtons.ToArray()));
            var recordHeader=new ViewComponent("RecordHeader",ComponentKind.Column,children:headerLines);
            var rows=new List<ViewComponent>();
            if(records is IAdventureJournalApi history&&journal)
            {
                var data=history.ReadJournal(id,page*PageSize,PageSize);
                if(!data.IsSuccess)rows.Add(Text(data.Error.Message));
                else
                {
                    var model=data.Value;
                    rows.Add(Text(model.PlayedMilliseconds.HasValue?(model.PartialDuration?"已记录游玩时间　":"有效游玩时间　")+
                        TimeSpan.FromMilliseconds(model.PlayedMilliseconds.Value).ToString("c"):"有效游玩时间未知"));
                    rows.Add(Btn("ToggleTechDetail",showTechnicalDetail?"收起技术详情":"展开技术详情",()=>showTechnicalDetail=!showTechnicalDetail,GuiActionRole.Switch,showTechnicalDetail));
                    foreach(var entry in model.Entries)
                    {
                        rows.Add(GuiControls.Section(NextKey("JournalTitle"),entry.TimeUtc+"　"+entry.Title+(showTechnicalDetail?"　"+entry.Subject+"　"+entry.Choice:"")));
                        if(entry.WalletBefore.HasValue&&entry.WalletAfter.HasValue)rows.Add(Text("结算前后观察到的钱包　"+entry.WalletBefore+" → "+entry.WalletAfter));
                        if(showTechnicalDetail&&entry.OriginalOperation.Length>0)rows.Add(Text("原订单　"+entry.OriginalOperation));
                        foreach(var change in entry.Changes)rows.Add(Text(AssetTitle(change.Container,change.Definition,context.Scope)+"　"+change.Before+" → "+change.After+
                            (showTechnicalDetail&&change.Instance.Length>0?"　"+change.Instance:"")));
                    }
                    if(page>0)footerItems.Add(Btn("PrevJournal","上一页",()=>page--));
                    if(model.HasMore)footerItems.Add(Btn("NextJournal","下一页",()=>page++));
                }
                if(message.Length!=0)footerItems.Add(Text(message));
                footerItems.Add(Btn("Refresh","刷新",()=>{}));
                footerItems.Add(Btn("CloseJournal","关闭",Clear));
                return GuiControls.Workspace("RecordsWorkspace",recordHeader,GuiControls.List("Body",rows),GuiControls.Row("RecordsFooter",footerItems.ToArray()));
            }
            if(detail.HasValue)
            {
                var query=records.QueryRecords(id,detail.Value-1,1);
                var item=query.IsSuccess?query.Value.FirstOrDefault(f=>f.Sequence==detail.Value):null;
                if(item==null)rows.Add(Text("这一步的原始记录暂不可读。"));
                else
                {
                    string unitName=SafeText(item.Before?.Name,"未命名对象");
                    rows.Add(GuiControls.Section("DetailHeading",unitName+" · "+EventTitle(item.Kind)));
                    if(item.Before!=null&&item.After!=null)
                        rows.Add(Text(unitName+"　生命 "+item.Before.Health+" → "+item.After.Health+"　护盾 "+item.Before.Shield+" → "+item.After.Shield));
                    if(item.Effect.HasValue)
                        rows.Add(Text("结算结果："+(item.Outcome?.ToString() switch{"Applied"=>"已生效","Immune"=>"免疫","Resisted"=>"抵抗","ReviveHeal"=>"复苏","Unapplied"=>"未生效",_=>"待核对"})+"　损血 "+item.HealthLost+"　破盾 "+item.ShieldAbsorbed+"　过量 "+item.Overkill+"　限伤 "+item.Limited));
                    if(item.Draw!=null)
                        rows.Add(Text("随机选中结果："+(item.Draw.Selected.Count>0?(showTechnicalDetail?string.Join("、",item.Draw.Selected):item.Draw.Selected.Count+" 项"):"无")));
                    if(showTechnicalDetail&&item.Detail.Length!=0)rows.Add(Text("说明　"+item.Detail));
                    rows.Add(Btn("ToggleTechDetail",showTechnicalDetail?"收起技术详情":"展开技术详情",()=>showTechnicalDetail=!showTechnicalDetail,GuiActionRole.Switch,showTechnicalDetail));
                    if(showTechnicalDetail)
                    {
                        rows.Add(Text("步骤序号 #"+item.Sequence+"　回合 "+(item.RoundId??"未分配")));
                        rows.Add(Text("操作 "+item.OperationId+"　步骤 "+item.StepId));
                        rows.Add(Text("来源 "+item.Source+"　执行者 "+item.ExecutorId+"　主人 "+(item.OwnerId??"未归属")+"　控制者 "+(item.ControllerId??"未归属")));
                        if(item.Draw!=null)rows.Add(Text("随机流 "+item.Draw.Stream+"　游标 "+item.Draw.CursorBefore+" → "+item.Draw.CursorAfter));
                    }
                }
                footerItems.Add(Btn("Back","返回明细",()=>{detail=null;showTechnicalDetail=false;}));
            }
            else if(choosingBattle)
            {
                rows.Add(GuiControls.Section("ScopeHeading","选择战斗范围"));
                rows.Add(Btn("AllBattles","全部战斗",()=>{battle=null;row=null;page=0;choosingBattle=false;},GuiActionRole.Choice,battle==null));
                var available=records.QueryContributions(id,new ContributionRange(),ContributionGroup.Battle);
                if(!available.IsSuccess)rows.Add(Text(available.Error.Message));
                else
                {
                    rows.Add(GuiControls.TableRow("BattleScopeHeader",Text("战斗场次"),Text("已记录轮次"),Text("团队表现"),Text("操作")));
                    int number=page*PageSize;
                    foreach(var item in available.Value.Rows.Skip(page*PageSize).Take(PageSize))
                    {
                        int position=++number;
                        rows.Add(GuiControls.TableRow(NextKey("BattleRow"),Text("战斗 "+position),Text(item.StartedRounds+" 轮"),
                            Text(Format(item)),Btn("Battle"+item.Id,battle==item.Id?"当前范围":"选择",()=>{battle=item.Id;battleNumber=position;row=null;page=0;choosingBattle=false;},GuiActionRole.Choice,battle==item.Id)));
                    }
                    AddPages(footerItems,available.Value.Rows.Count);
                }
                footerItems.Add(Btn("CancelBattleScope","返回统计",()=>{choosingBattle=false;page=0;}));
            }
            else if(facts)
            {
                var pageRows=records.QueryRecords(id,factCursor,PageSize+1);
                if(!pageRows.IsSuccess)rows.Add(Text(pageRows.Error.Message));
                else
                {
                    foreach(var item in pageRows.Value.Take(PageSize))
                        rows.Add(Btn("Fact"+item.Sequence,LabelFact(item),()=>{detail=item.Sequence;showTechnicalDetail=false;}));
                    if(factHistory.Count>0)footerItems.Add(Btn("PrevFacts","上一页",()=>factCursor=factHistory.Pop()));
                    if(pageRows.Value.Count>PageSize)footerItems.Add(Btn("NextFacts","下一页",()=>{factHistory.Push(factCursor);factCursor=pageRows.Value[PageSize-1].Sequence;}));
                }
            }
            else
            {
                var toolbar=new List<ViewComponent>{
                    Btn("Scope",battle==null?"范围 · 全部战斗":battleNumber>0?"范围 · 战斗 "+battleNumber:"范围 · 当前战斗",()=>{choosingBattle=true;page=0;})};
                if(row==null)toolbar.Add(Btn("Group","按"+GroupName(group)+"查看 · 切换",()=>{group=(ContributionGroup)(((int)group+1)%Enum.GetValues(typeof(ContributionGroup)).Length);page=0;}));
                if(!selected.Sealed)toolbar.Add(Btn("Seal","封存到当前步骤",()=>
                {var saved=records.SealRecording(id);if(saved.IsSuccess){selected=saved.Value;message="已封存到当前最新步骤。";}else message=saved.Error.Message;}));
                rows.Add(GuiControls.Row("StatsToolbar",toolbar.ToArray()));
                var result=records.QueryContributions(id,new ContributionRange(battle),group);
                if(!result.IsSuccess)rows.Add(Text(result.Error.Message));
                else
                {
                    var stats=result.Value;
                    string Subject(string key,int position)
                    {
                        if(key=="Unattributed"||key.Length==0)return "归属未知";
                        if(group==ContributionGroup.Player&&key==scopes.LocalPlayer.Id)return "本人";
                        if(group==ContributionGroup.Source)return Lookup(ContentKind.Card,key,context.Scope,"来源 "+position);
                        if(group==ContributionGroup.DamageType&&key.All(c=>char.IsLetter(c))&&key.Any(c=>c>127))return key;
                        return GroupName(group)+" "+position;
                    }
                    if(stats.Team.OutputDpt==null)rows.Add(Text(stats.Team.StartedRounds==0?"尚无可确认的团队回合分母。":"部分回合起点缺失，仅显示已知分子和回合数。"));
                    if(stats.Opening.Sequences.Count>0)rows.Add(Text("开场段　损血 "+stats.Opening.HealthLost+"　破盾 "+stats.Opening.ShieldAbsorbed));
                    if(stats.Unattributed.Sequences.Count>0)rows.Add(Text("队内未归属　损血 "+stats.Unattributed.HealthLost+"　破盾 "+stats.Unattributed.ShieldAbsorbed));
                    if(stats.Unverified.Sequences.Count>0)rows.Add(Text("阵营、结算或原轮次待核对　"+stats.Unverified.Sequences.Count+" 步"));
                    if(row==null)
                    {
                        rows.Add(GuiControls.TableRow("StatsHeader",Text("对象"),Text("输出 DPT"),Text("生命 DPT"),Text("破盾 DPT"),Text("损血 / 护盾 / 轮次")));
                        rows.Add(GuiControls.TableRow("TeamSummary",Text("全队合计"),Text(NumberText(stats.Team.OutputDpt)),Text(NumberText(stats.Team.HealthDpt)),
                            Text(NumberText(stats.Team.ShieldDpt)),Text(stats.Team.HealthLost+" / "+stats.Team.ShieldAbsorbed+" / "+stats.Team.StartedRounds+" 轮")));
                        int ordinal=page*PageSize;
                        foreach(var item in stats.Rows.Skip(page*PageSize).Take(PageSize))
                            rows.Add(GuiControls.TableRow(NextKey("StatRow"),
                                Btn(NextKey("Row"),Subject(item.Id,++ordinal),()=>{row=item.Id;page=0;},GuiActionRole.Choice),
                                Text(NumberText(item.OutputDpt)),Text(NumberText(item.HealthDpt)),Text(NumberText(item.ShieldDpt)),
                                Text(item.HealthLost+" / "+item.ShieldAbsorbed+" / "+item.StartedRounds+" 轮")));
                        AddPages(footerItems,stats.Rows.Count);
                    }
                    else
                    {
                        rows.Add(GuiControls.Section("RowDetailHeading","分项结算明细 · "+Subject(row,stats.Rows.TakeWhile(x=>x.Id!=row).Count()+1)));
                        var selectedRow=stats.Rows.FirstOrDefault(r=>r.Id==row);
                        int itemNumber=page*PageSize;
                        if(selectedRow!=null)foreach(long sequence in selectedRow.Sequences.Skip(page*PageSize).Take(PageSize))
                            rows.Add(Btn("Step"+sequence,"结算记录 "+(++itemNumber)+"（点击查看详情）",()=>{detail=sequence;showTechnicalDetail=false;}));
                        AddPages(footerItems,selectedRow?.Sequences.Count??0);
                        footerItems.Add(Btn("AllRows","返回分项",()=>{row=null;page=0;}));
                    }
                }
            }
            if(message.Length!=0)footerItems.Add(Text(message));
            footerItems.Add(Btn("Refresh","刷新",()=>{}));
            footerItems.Add(Btn("Close","关闭",Clear));
            return GuiControls.Workspace("RecordsWorkspace",recordHeader,GuiControls.List("RecordsBody",rows),GuiControls.Row("RecordsFooter",footerItems.ToArray()));
        }
        private long factCursor;
        private readonly Stack<long> factHistory=new Stack<long>();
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
            "Enchantment"=>Lookup(ContentKind.Enchantment,id,scope,"附魔"),_=>"物品"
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
