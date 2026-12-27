using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation
{
    internal sealed class BattlePreviewPanel : IDisposable
    {
        private readonly ISimulationApi simulations;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly SimulationBoard board=new();
        private readonly Dictionary<string,Action> boardActions=new(StringComparer.Ordinal);
        private readonly List<SimulationAction> actions = new List<SimulationAction>();
        private readonly List<string> random = new List<string>();
        private readonly List<string> history = new List<string>();
        private ViewRegistration? samplePanel;
        private readonly PlayerWindowLifetime lifetime;
        private readonly ScopeRef runtime;

        private OwnerRef? sampleAuthor;
        private string sampleQuery="",sampleFocus="";
        private int samplePage;
        private string sampleName = "战斗样本", selectedSample = "";
        private IReadOnlyList<SimulationSample> samples = Array.Empty<SimulationSample>();
        private SimulationHandle? session;
        private BattleSnapshot? current;
        private ScopeRef? capturing;
        private bool visible, showTechnicalDetails;
        private string message = "";

        internal BattlePreviewPanel(ICoreSession session)
        {
            simulations = session.GetService<ISimulationApi>().Value; views = session.GetService<IViewApi>().Value;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
            lifetime=new PlayerWindowLifetime(scopes,"SimulationSamples");
            runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        }

        internal Result<Unit> Register()
        {
            if(simulations is not ISimulationSamplesApi)return Result<Unit>.Success(Unit.Value);
            var archive=views.RegisterView(new ViewDefinition("SimulationSamples","2",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),capturesInput:true),RenderLibrary,ClickLibrary);
            if(!archive.IsSuccess)return Result<Unit>.Failure(archive.Error);
            samplePanel=archive.Value;
            var watch=lifetime.Observe(()=>{Clear();views.Refresh(samplePanel);});
            if(!watch.IsSuccess)return watch;
            var gui=((IGuiSource)views).Gui;
            void Leave(bool end){Clear();views.Refresh(samplePanel!);}
            var load=gui.Register(new GuiEntry("SimulationSamples","实况样本与试算",GuiArea.Settings,Leave,order:40,group:"记录与回放"),_=>OpenLibrary());
            if(!load.IsSuccess)return Result<Unit>.Failure(load.Error);
            var export=gui.Register(new GuiEntry("ExportState","导出本局冒险状态",GuiArea.Settings,Leave,lifetime:ScopeKind.Adventure,order:42,group:"记录与回放"),ctx=>
            {
                var opened=OpenLibrary();if(!opened.IsSuccess)return opened;
                var saved=((ISimulationSamplesApi)simulations).ExportAdventureState(ctx.Scope);
                message=saved.IsSuccess?"已导出到 Exports/States":saved.Error.Message;
                return views.Refresh(samplePanel!);
            });
            if(!export.IsSuccess)return Result<Unit>.Failure(export.Error);
            var capture=gui.Register(new GuiEntry("CaptureSample","保存当前实况",GuiArea.Settings,Leave,lifetime:ScopeKind.Battle,order:41,group:"记录与回放"),ctx=>
            {
                if(!scopes.HasLocalPlayer||choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前无法取样。");
                Clear();
                var opened=lifetime.Open(ctx.Scope);if(!opened.IsSuccess)return opened;
                sampleAuthor=scopes.LocalPlayer;capturing=ctx.Scope;visible=true;message="";
                sampleName="战斗样本 "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                return views.Refresh(samplePanel);
            });
            return capture.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(capture.Error);
        }

        private Result<Unit> FromSnapshot(BattleSnapshot snapshot)
        {
            var created = simulations.CreateSimulation(snapshot);
            if (!created.IsSuccess) return Result<Unit>.Failure(created.Error);
            if (session != null) simulations.CloseSimulation(session);
            current = snapshot; session = created.Value;
            board.Reset();boardActions.Clear();history.Clear(); random.Clear(); message = ""; showTechnicalDetails = false;
            return Result<Unit>.Success(Unit.Value);
        }

        private ViewComponent Render(ViewContext ctx)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || ctx.Scope.Kind != ScopeKind.Runtime) return new ViewComponent("Hidden", ComponentKind.Hidden);
            int keySeq = 0;
            string NextKey(string prefix) => prefix + (keySeq++);
            ViewComponent Text(string text) => GuiControls.Label(NextKey("Text"), text);

            actions.Clear();
            var options = simulations.ListCandidates(session);
            if (options.IsSuccess) actions.AddRange(options.Value);

            string sampleTitle = SafeText(samples.FirstOrDefault(s => s.Id == selectedSample)?.Name, "实况试算");
            var header = new ViewComponent("PreviewHeader", ComponentKind.Column, children: new[]
            {
                GuiControls.Heading("PreviewTitle", sampleTitle),
                GuiControls.Row("PreviewSummaryRow",
                    Text("试算第 " + history.Count + " 步 · 能量 " + current.Power + " · 手牌 " + current.Hand.Count + " · 抽牌堆 " + current.DrawCount + " · 弃牌堆 " + current.DiscardCount),
                    GuiControls.DetailDisclosure("ToggleTech","技术详情",showTechnicalDetails))
            });

            var leftItems = new List<ViewComponent>
            {
                GuiControls.Section("UnitsHeading", "场上单位"),
                GuiControls.TableRow("PreviewUnitsHeader", Text("单位"), Text("阵营"), Text("生命"), Text("护盾"), Text("状态"))
            };
            foreach (var unit in current.Units)
            {
                string unitStatus = (unit.Active ? "存活" : "倒下") + (unit.Buffs.Count == 0 ? "" : " · " + (showTechnicalDetails?string.Join("、",unit.Buffs.Select(b=>b.Id+"×"+b.Stacks)):unit.Buffs.Count+" 种状态"));
                leftItems.Add(GuiControls.TableRow(NextKey("UnitRow"),
                    Text(SafeText(unit.Name, "未命名单位")),
                    Text(unit.Side == VisibleSide.Enemy ? "敌方" : "我方"),
                    Text(unit.Health + "/" + unit.MaxHealth),
                    Text(unit.Shield.ToString()),
                    Text(unitStatus)));
            }

            IEnumerable<ViewComponent> Assumptions()
            {
                if(random.Count!=0)
                {
                    yield return Text(string.Join(" → ",random.Select(id=>SimulationBoard.UnitName(current,id))));
                    yield return GuiControls.Row("QueueActions",GuiControls.Action("UndoRandom","撤回末位"),GuiControls.Action("ClearRandom","清空队列"));
                }
                yield return Text("按顺序添加假设目标，仅在规则需要时消耗。");
                for (int i=0;i<current.Units.Count;i++)
                    if(SimulationBoard.RandomTarget(current.Units[i]))
                        yield return GuiControls.DetailLink("Random"+i,"追加 "+SimulationBoard.UnitName(current,current.Units[i].InstanceId));
            }
            void Calculate(SimulationAction play,string name)
            {
                var step = simulations.StepSimulation(session, play, random);
                if (!step.IsSuccess) message = step.Error.Message;
                else if (step.Value.FirstGap is SimulationGap gap) message = "试算停在 " + gap.Operation + "。" + gap.Reason;
                else
                {
                    string title = SafeText(current.Hand.Single(c => c.InstanceId == play.CardInstance).Name, "未命名卡牌");
                    var changes = step.Value.Changes.Where(d => d.Field == "Power" || d.Field == "Health" || d.Field == "Shield").Select(d =>
                        SafeText(current.Units.FirstOrDefault(u => u.InstanceId == d.ObjectId)?.Name, "战局") + " " +
                        (d.Field == "Power" ? "能量" : d.Field == "Health" ? "生命" : "护盾") + " " + d.Before + "→" + d.After);
                    history.Add("第 " + step.Value.Index + " 步 · " + title + "　" + string.Join("，", changes));
                    board.Reset();current = step.Value.Snapshot; random.RemoveRange(0, step.Value.UsedRandomInputs.Count); message = "";
                }
            }
            leftItems.Add(GuiControls.Section("HistoryHeading", "试算结果记录"));
            if (history.Count == 0) leftItems.Add(Text("尚未执行出牌试算。"));
            else foreach (string line in history) leftItems.Add(Text(line));

            boardActions.Clear();
            var rightItems=new List<ViewComponent>();
            if(!options.IsSuccess)rightItems.Add(Text(options.Error.Message));
            else rightItems.AddRange(board.Draw(current,actions,boardActions.Add,Calculate,random.Count,Assumptions));

            if (showTechnicalDetails)
            {
                rightItems.Add(GuiControls.Section("TechHeading", "技术详情"));
                rightItems.Add(Text("样本 ID：" + selectedSample));
                foreach (var unit in current.Units)
                    rightItems.Add(Text("单位 ID：" + SafeText(unit.Name, "未命名单位") + " = " + unit.InstanceId));
                foreach (var card in current.Hand)
                    rightItems.Add(Text("手牌 ID：" + SafeText(card.Name, "未命名卡牌") + " = " + card.InstanceId + " (" + card.DefinitionId + ")"));
                if (random.Count > 0) rightItems.Add(Text("随机目标队列 ID：" + string.Join(" → ", random)));
            }

            var footerItems = new List<ViewComponent>();
            if (message.Length > 0) footerItems.Add(Text(message));
            footerItems.Add(GuiControls.Action("Reset", "从样本起点重算"));
            footerItems.Add(GuiControls.Action("Close", "返回样本列表"));

            return GuiControls.Detail("PreviewWorkspace",GuiDetailLayout.Editor, header,
                GuiControls.DetailSplit("PreviewSplit", GuiControls.List("PreviewLeft", leftItems), GuiControls.List("PreviewRight", rightItems)),
                GuiControls.Row("PreviewFooter", footerItems.ToArray()));
        }

        private Result<Unit> Click(ViewContext ctx, ViewAction action)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || ctx.Scope.Kind != ScopeKind.Runtime) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "战斗试算已关闭。");
            if(action.Key=="Close")
            {
                if(session!=null)simulations.CloseSimulation(session);
                board.Reset();boardActions.Clear();session=null;current=null;history.Clear();random.Clear();actions.Clear();
                selectedSample=message="";showTechnicalDetails=false;
                return views.Refresh(samplePanel!);
            }
            if(action.Key=="Reset"){var fresh=LoadSample(selectedSample);if(!fresh.IsSuccess)message=fresh.Error.Message;}
            else if (action.Key == "ToggleTech") showTechnicalDetails = !showTechnicalDetails;
            else if (action.Key == "ClearRandom") random.Clear();
            else if (Index(action.Key, "Random", current.Units.Count, out int unit) && SimulationBoard.RandomTarget(current.Units[unit]))
                random.Add(current.Units[unit].InstanceId);
            else if(action.Key=="UndoRandom"&&random.Count>0)random.RemoveAt(random.Count-1);
            else if(boardActions.TryGetValue(action.Key,out var operation))operation();
            return views.Refresh(samplePanel!);
        }
        private Result<Unit> OpenLibrary()
        {
            if (!scopes.HasLocalPlayer || choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先载入档案并完成当前选择。");
            Clear();
            var opened=lifetime.Open(runtime);if(!opened.IsSuccess)return opened;
            sampleAuthor = scopes.LocalPlayer; visible = true;
            var files = ((ISimulationSamplesApi)simulations).ListSamples();
            message = files.IsSuccess ? "" : files.Error.Message;
            if (files.IsSuccess) samples = files.Value;
            return views.Refresh(samplePanel!);
        }
        private ViewComponent RenderLibrary(ViewContext ctx)
        {
            if (!visible || !scopes.HasLocalPlayer || !sampleAuthor.Equals(scopes.LocalPlayer)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            if (capturing.HasValue)
            {
                var capHeader = GuiControls.Heading("CaptureTitle", "保存本人结构化战斗样本");
                var capBodyItems = new List<ViewComponent>
                {
                    GuiControls.SettingsLabel("SampleNameLabel", "样本名称\n用于在实况样本库中识别本次战局"),
                    new ViewComponent("SampleName", ComponentKind.Input, sampleName, accessibleName: "样本名称")
                };
                if (message.Length > 0) capBodyItems.Add(GuiControls.Label("Result", message));
                var capFooter = GuiControls.Row("CaptureFooter",
                    GuiControls.Primary("SaveSample", "保存当前实况"),
                    GuiControls.Action("CloseLibrary", "取消"));
                return GuiControls.Detail("CaptureWorkspace",GuiDetailLayout.Form, capHeader, GuiControls.List("CaptureBody", capBodyItems), capFooter);
            }
            if (selectedSample.Length > 0) return Render(ctx);
            const int size=12;
            var results=GuiDirectory.Filter(Enumerable.Range(0,samples.Count),sampleQuery,
                i=>SafeText(samples[i].Name,"未命名样本"),i=>samples[i].CapturedUtc.ToLocalTime().ToString("g")+" "+samples[i].Issue);
            samplePage=Math.Clamp(samplePage,0,Math.Max(0,results.Length-1)/size);
            var visibleRows=results.Skip(samplePage*size).Take(size).ToArray();
            int pick=visibleRows.FirstOrDefault(i=>samples[i].Id==sampleFocus);
            if(!visibleRows.Contains(pick)||samples[pick].Id!=sampleFocus)pick=visibleRows.Length==0?-1:visibleRows[0];
            sampleFocus=pick<0?"":samples[pick].Id;
            var header=GuiControls.DetailBlock("LibraryHeader","detail.header",
                GuiControls.DetailHeader("LibraryBar",GuiControls.Heading("LibraryTitle","实况样本库"),GuiControls.Action("CloseLibrary","关闭")),
                GuiControls.DetailLine("Filters","detail.filters",GuiControls.Search("SampleQuery",sampleQuery,"搜索样本名称或采集时间"),
                    GuiControls.Label("Total",results.Length+" 份样本")));
            var rows=new List<ViewComponent>();
            foreach(int i in visibleRows)
            {
                var entry=samples[i];
                rows.Add(GuiControls.SelectionCard("FocusSample/"+i,SafeText(entry.Name,"未命名样本"),
                    entry.CapturedUtc.ToLocalTime().ToString("g"),entry.Issue==""?"可用":"不可用",i==pick,icon:"Catalog"));
            }
            if(pick<0)rows.Add(GuiControls.ResultPanel("Empty",samples.Count==0?"还没有战斗样本":"没有匹配的样本",
                samples.Count==0?"战斗中从「战斗样本与导出」保存当前战况，之后可在这里反复试算。":"换个关键词或清空搜索。"));
            if(results.Length>size)rows.Add(GuiDirectory.Pages("SamplePages",samplePage,results.Length,size));
            var preview=new List<ViewComponent>{GuiControls.Section("SelectedSample",pick<0?"样本详情":SafeText(samples[pick].Name,"未命名样本"))};
            if(pick>=0)
            {
                var entry=samples[pick];
                preview.Add(GuiControls.Label("Captured",entry.CapturedUtc.ToLocalTime().ToString("F")));
                if(entry.Issue.Length>0)preview.Add(GuiControls.Label("Issue",entry.Issue));
                else
                {
                    preview.Add(GuiControls.Label("Isolation","试算只使用保存时的可见战况与规则，不影响本局。"));
                    preview.Add(GuiControls.Row("SampleActions",GuiControls.Primary("Open/"+pick,"打开试算"),
                        GuiControls.Action("Export/"+pick,"导出状态与规则")));
                }
            }
            return GuiControls.Detail("SampleLibraryWorkspace",GuiDetailLayout.Records,header,
                GuiControls.DetailSplit("Browser",GuiControls.List("SampleLibrary",rows),GuiControls.List("SamplePreview",preview),.46f),
                GuiControls.Label("Message",message),sampleQuery.Length>0?"SampleQuery":"CloseLibrary",sampleQuery.Length>0?"清空搜索":null);
        }
        private Result<Unit> ClickLibrary(ViewContext ctx, ViewAction action)
        {
            if (action.Key=="CloseLibrary"||!visible||!scopes.HasLocalPlayer||!sampleAuthor.Equals(scopes.LocalPlayer))
            { Clear(); return views.Refresh(samplePanel!); }
            if(selectedSample.Length!=0&&action.Key=="Close")return Click(ctx,action);
            if (choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先完成当前选择。");
            if(capturing.HasValue)
            {
                if(action.Key=="SampleName"){sampleName=action.Value??"";return Result<Unit>.Success(Unit.Value);}
                if(action.Key=="SaveSample")
                {
                    var saved=((ISimulationSamplesApi)simulations).CaptureSample(capturing.Value,sampleName);
                    message=saved.IsSuccess?"已保存 · "+SafeText(saved.Value.Name,"未命名样本"):saved.Error.Message;
                }
                return views.Refresh(samplePanel!);
            }
            if (selectedSample.Length != 0) return Click(ctx, action);
            if(action.Key=="SampleQuery"){sampleQuery=action.Value??"";samplePage=0;sampleFocus=message="";}
            if(action.Key=="SamplePages/Prev"||action.Key=="SamplePages/Next"){samplePage+=action.Key=="SamplePages/Next"?1:-1;sampleFocus=message="";}
            if(Index(action.Key,"FocusSample/",samples.Count,out int pick)){sampleFocus=samples[pick].Id;message="";}
            if(Index(action.Key,"Export/",samples.Count,out int at)&&sampleFocus==samples[at].Id)
            {
                var api=(ISimulationSamplesApi)simulations;
                var source=api.OpenSample(samples[at].Id);
                var saved=source.IsSuccess?api.ExportBattleState(source.Value):Result<string>.Failure(source.Error);
                message=saved.IsSuccess?"已导出到 Exports/States":saved.Error.Message;
                return views.Refresh(samplePanel!);
            }
            if (Index(action.Key, "Open/", samples.Count, out int index)&&sampleFocus==samples[index].Id)
            {
                var loaded = LoadSample(samples[index].Id); if (!loaded.IsSuccess) message = loaded.Error.Message;
            }
            return views.Refresh(samplePanel!);
        }
        private Result<Unit> LoadSample(string id)
        {
            var opened = ((ISimulationSamplesApi)simulations).OpenSample(id);
            if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
            var ready = FromSnapshot(opened.Value); if (ready.IsSuccess) selectedSample = id;
            return ready;
        }
        private static string SafeText(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value!;
        private static bool Index(string key, string prefix, int count, out int value)
        { value = -1; return key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(key.Substring(prefix.Length), out value) && value >= 0 && value < count; }
        private void Clear()
        {
            lifetime.Close();
            board.Reset();boardActions.Clear();samplePage=0;sampleQuery=sampleFocus="";
            visible = false; showTechnicalDetails = false; capturing = null; selectedSample = ""; samples = Array.Empty<SimulationSample>(); sampleAuthor = null;
            if (session != null) simulations.CloseSimulation(session);
            session = null; current = null; history.Clear(); random.Clear(); actions.Clear();
        }
        public void Dispose() { lifetime.Dispose(); Clear(); }
    }
}
