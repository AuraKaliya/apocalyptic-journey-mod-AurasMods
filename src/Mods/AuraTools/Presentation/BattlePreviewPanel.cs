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
        private readonly List<SimulationAction> actions = new List<SimulationAction>();
        private readonly List<string> random = new List<string>();
        private readonly List<string> history = new List<string>();
        private ViewRegistration? samplePanel;
        private readonly PlayerWindowLifetime lifetime;
        private readonly ScopeRef runtime;

        private OwnerRef? sampleAuthor;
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
            history.Clear(); random.Clear(); message = ""; showTechnicalDetails = false;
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
                    GuiControls.Switch("ToggleTech", showTechnicalDetails ? "收起技术详情" : "展开技术详情", showTechnicalDetails))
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

            if (actions.Any(a => a.TargetInstance == null) || random.Count > 0)
            {
                leftItems.Add(GuiControls.Section("RandomHeading", "随机目标假设（按顺序点选）"));
                if (random.Count == 0) leftItems.Add(Text("当前尚未指定随机目标。"));
                else
                {
                    for (int i = 0; i < random.Count; i++)
                    {
                        string unitName = SafeText(current.Units.FirstOrDefault(u => u.InstanceId == random[i])?.Name, "未知单位");
                        leftItems.Add(Text((i + 1) + ". " + unitName));
                    }
                }
                for (int i = 0; i < current.Units.Count; i++)
                    if (current.Units[i].Active && current.Units[i].Side == VisibleSide.Enemy)
                        leftItems.Add(GuiControls.Action("Random" + i, "追加目标 · " + SafeText(current.Units[i].Name, "未命名单位")));
                leftItems.Add(GuiControls.Action("ClearRandom", "清除随机输入", enabled: random.Count > 0));
            }

            leftItems.Add(GuiControls.Section("HistoryHeading", "试算结果记录"));
            if (history.Count == 0) leftItems.Add(Text("尚未执行出牌试算。"));
            else foreach (string line in history) leftItems.Add(Text(line));

            var rightItems = new List<ViewComponent>
            {
                GuiControls.Section("ActionsHeading", "手牌与合法目标")
            };
            if (!options.IsSuccess) rightItems.Add(Text(options.Error.Message));
            if (actions.Count == 0) rightItems.Add(Text("当前没有可试算的出牌动作。"));
            for (int i = 0; i < actions.Count; i++)
            {
                var option = actions[i];
                var card = current.Hand.Single(c => c.InstanceId == option.CardInstance);
                string cardName = SafeText(card.Name, "未命名卡牌");
                string target = option.TargetInstance == null ? "随机目标" : SafeText(current.Units.FirstOrDefault(u => u.InstanceId == option.TargetInstance)?.Name, "未命名单位");
                rightItems.Add(GuiControls.Primary("Play" + i, cardName + " → " + target + "（门槛 " + card.RequiredPower + " · 实扣 " + card.ChargedPower + "）"));
            }
            foreach (var card in current.Hand.Where(h => h.UnavailableReason != null))
                rightItems.Add(Text(SafeText(card.Name, "未命名卡牌") + "（门槛 " + card.RequiredPower + "）· " + card.UnavailableReason));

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
            if(action.Key=="Close")return OpenLibrary();
            if(action.Key=="Reset"){var fresh=LoadSample(selectedSample);if(!fresh.IsSuccess)message=fresh.Error.Message;}
            else if (action.Key == "ToggleTech") showTechnicalDetails = !showTechnicalDetails;
            else if (action.Key == "ClearRandom") random.Clear();
            else if (Index(action.Key, "Random", current.Units.Count, out int unit) && current.Units[unit].Active && current.Units[unit].Side == VisibleSide.Enemy)
                random.Add(current.Units[unit].InstanceId);
            else if (Index(action.Key, "Play", actions.Count, out int card))
            {
                var play = actions[card];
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
                    current = step.Value.Snapshot; random.RemoveRange(0, step.Value.UsedRandomInputs.Count); message = "";
                }
            }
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
            int keySeq = 0;
            string NextKey(string prefix) => prefix + (keySeq++);
            ViewComponent Text(string text) => GuiControls.Label(NextKey("Text"), text);

            var libHeader = new ViewComponent("LibraryHeader", ComponentKind.Column, children: new[]
            {
                GuiControls.DetailHeader("LibraryBar",GuiControls.Heading("LibraryTitle", "实况样本库"),
                    GuiControls.Action("CloseLibrary","关闭"))
            });
            var rows = new List<ViewComponent>();
            if (samples.Count == 0) rows.Add(new ViewComponent("Empty", ComponentKind.Text, "暂时没有保存的战斗样本。"));
            else
            {
                rows.Add(GuiControls.TableRow("SampleTableHeader", Text("样本名称"), Text("采集时间 / 状态"), Text("操作")));
                for (int i = 0; i < samples.Count; i++)
                {
                    var item = samples[i];
                    string name = SafeText(item.Name, "未命名样本");
                    string status = item.Issue.Length == 0 ? item.CapturedUtc.ToLocalTime().ToString("g") : item.Issue;
                    rows.Add(GuiControls.TableRow(NextKey("SampleRow"),
                        Text(name),
                        Text(status),
                        GuiControls.Row("SampleActions/"+i,GuiControls.Primary("Open/" + i, "打开试算", enabled: item.Issue.Length == 0),
                            GuiControls.Action("Export/"+i,"导出状态与规则",item.Issue.Length==0))));
                }
            }
            var libFooterItems = new List<ViewComponent>();
            if (message.Length != 0) libFooterItems.Add(new ViewComponent("Message", ComponentKind.Text, message));

            return GuiControls.Detail("SampleLibraryWorkspace",GuiDetailLayout.Records, libHeader, GuiControls.List("SampleLibrary", rows), libFooterItems.Count==0?null:GuiControls.Row("SampleLibraryFooter", libFooterItems.ToArray()),"CloseLibrary");
        }
        private Result<Unit> ClickLibrary(ViewContext ctx, ViewAction action)
        {
            if (action.Key=="CloseLibrary"||!visible||!scopes.HasLocalPlayer||!sampleAuthor.Equals(scopes.LocalPlayer))
            { Clear(); return views.Refresh(samplePanel!); }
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
            if(Index(action.Key,"Export/",samples.Count,out int at))
            {
                var api=(ISimulationSamplesApi)simulations;
                var source=api.OpenSample(samples[at].Id);
                var saved=source.IsSuccess?api.ExportBattleState(source.Value):Result<string>.Failure(source.Error);
                message=saved.IsSuccess?"已导出到 Exports/States":saved.Error.Message;
                return views.Refresh(samplePanel!);
            }
            if (Index(action.Key, "Open/", samples.Count, out int index))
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
            visible = false; showTechnicalDetails = false; capturing = null; selectedSample = ""; samples = Array.Empty<SimulationSample>(); sampleAuthor = null;
            if (session != null) simulations.CloseSimulation(session);
            session = null; current = null; history.Clear(); random.Clear(); actions.Clear();
        }
        public void Dispose() { lifetime.Dispose(); Clear(); }
    }
}
