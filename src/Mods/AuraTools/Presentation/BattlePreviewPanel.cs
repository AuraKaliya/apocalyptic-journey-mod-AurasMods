using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation
{
    // FightUI uses a 1920 × 1080 reference canvas. Keep the two groups tied to the
    // respective native edges, leaving the middle clear for Process and its tooltip.
    internal static class BattleHudButtons
    {
        internal static readonly ViewTheme Theme = new ViewTheme(accent: "#243957F2");
        internal static readonly ViewRect Ownership = Slot(0, 714);
        internal static readonly ViewRect Preview = Slot(0, 784);
        internal static readonly ViewRect Statistics = Slot(1, -736);
        internal static readonly ViewRect Workshop = Slot(1, -666);
        internal static readonly ViewRect Diagnostics = Slot(1, -596);

        private static ViewRect Slot(float edge, float left) => new ViewRect(edge, 1, edge, 1, left, -52, left + 64, -6);
        internal static ViewComponent Button(string label, string name) =>
            new ViewComponent("Open", ComponentKind.Button, label, accessibleName: name);
    }

    internal sealed class BattlePreviewPanel : IDisposable
    {
        private readonly ISimulationApi simulations;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly List<SimulationAction> actions = new List<SimulationAction>();
        private readonly List<string> random = new List<string>();
        private readonly List<string> history = new List<string>();
        private ViewRegistration? panel, samplePanel;
        private bool library;
        private OwnerRef? sampleAuthor;
        private string sampleName = "战斗样本", selectedSample = "";
        private IReadOnlyList<SimulationSample> samples = Array.Empty<SimulationSample>();
        private SimulationHandle? session;
        private BattleSnapshot? current;
        private IDisposable? watch, readOnly;
        private bool visible;
        private string message = "";

        internal BattlePreviewPanel(ICoreSession session)
        {
            simulations = session.GetService<ISimulationApi>().Value; views = session.GetService<IViewApi>().Value;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
        }

        internal Result<Unit> Register()
        {
            var window = views.RegisterView(new ViewDefinition("BattlePreview", "1", ScopeKind.Battle,
                new MountSpec(ViewSurface.Overlay, new ViewRect(.19f, .14f, .81f, .86f)), capturesInput: true), Render, Click);
            if (!window.IsSuccess) return Result<Unit>.Failure(window.Error);
            panel = window.Value;
            var button = views.RegisterView(new ViewDefinition("OpenBattlePreview", "1", ScopeKind.Battle,
                new MountSpec(ViewSurface.BattleHud, BattleHudButtons.Preview), BattleHudButtons.Theme),
                ctx => BattleHudButtons.Button("试算", "战斗试算"), (ctx, _) => Open(ctx.Scope));
            if (!button.IsSuccess) return Result<Unit>.Failure(button.Error);
            if (simulations is ISimulationSamplesApi)
            {
                var archive = views.RegisterView(new ViewDefinition("SimulationSamples", "1", ScopeKind.Runtime,
                    new MountSpec(ViewSurface.Overlay, new ViewRect(.19f,.14f,.81f,.86f)), capturesInput:true), RenderLibrary, ClickLibrary);
                if (!archive.IsSuccess) return Result<Unit>.Failure(archive.Error);
                samplePanel = archive.Value;
                foreach (var surface in new[] { ViewSurface.Menu, ViewSurface.Lobby })
                {
                    var launch = views.RegisterView(new ViewDefinition("OpenSimulationSamples" + surface, "1", ScopeKind.Runtime,
                        new MountSpec(surface, new ViewRect(.28f,.095f,.47f,.155f))), _ => new ViewComponent("Samples", ComponentKind.Button, "实况样本"),
                        (ctx, action) => OpenLibrary());
                    if (!launch.IsSuccess) return Result<Unit>.Failure(launch.Error);
                }
            }
            var monitor = scopes.Observe(change =>
            {
                if (!library && change.Kind == ScopeChangeKind.Closed && current?.Battle.Equals(change.Scope) == true) Clear();
            });
            if (!monitor.IsSuccess) return Result<Unit>.Failure(monitor.Error);
            watch = monitor.Value;
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Unit> Open(ScopeRef battle)
        {
            if (library) Clear();
            if (current == null || !current.Battle.Equals(battle))
            {
                var reset = Capture(battle);
                if (!reset.IsSuccess) return reset;
            }
            if (choices.HasPendingInput && readOnly == null)
            {
                var guard = choices.OpenReadOnly(battle);
                if (!guard.IsSuccess) return Result<Unit>.Failure(guard.Error);
                readOnly = guard.Value;
            }
            visible = true;
            return views.Refresh(library ? samplePanel! : panel!);
        }

        private Result<Unit> Capture(ScopeRef battle)
        {
            var snapshot = simulations.CaptureBattle(battle, scopes.LocalPlayer);
            if (!snapshot.IsSuccess) return Result<Unit>.Failure(snapshot.Error);
            return FromSnapshot(snapshot.Value);
        }

        private Result<Unit> FromSnapshot(BattleSnapshot snapshot)
        {
            var created = simulations.CreateSimulation(snapshot);
            if (!created.IsSuccess) return Result<Unit>.Failure(created.Error);
            if (session != null) simulations.CloseSimulation(session);
            current = snapshot; session = created.Value;
            history.Clear(); random.Clear(); message = "";
            return Result<Unit>.Success(Unit.Value);
        }

        private ViewComponent Render(ViewContext ctx)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || (library ? ctx.Scope.Kind != ScopeKind.Runtime : !current.Battle.Equals(ctx.Scope))) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>();
            void Label(string text) => rows.Add(new ViewComponent("Line" + rows.Count, ComponentKind.Text, text));
            Label("试算第 " + history.Count + " 步　能量 " + current.Power + "　手牌 " + current.Hand.Count + "　抽牌堆 " + current.DrawCount + "　弃牌堆 " + current.DiscardCount);
            foreach (var unit in current.Units) Label(unit.Name + "　生命 " + unit.Health + "/" + unit.MaxHealth + "　护盾 " + unit.Shield +
                (unit.Buffs.Count == 0 ? "" : "　" + string.Join("、", unit.Buffs.Select(b => b.Id + " × " + b.Stacks))));
            foreach (string line in history) Label(line);
            if (message.Length > 0) Label(message);
            actions.Clear();
            var options = simulations.ListCandidates(session);
            if (options.IsSuccess) actions.AddRange(options.Value); else Label(options.Error.Message);
            if (actions.Count == 0) Label("当前没有可试算的出牌动作。");
            foreach (var card in current.Hand.Where(h => h.UnavailableReason != null)) Label(card.Name + "　" + card.UnavailableReason);
            for (int i = 0; i < actions.Count; i++)
            {
                var option = actions[i]; var card = current.Hand.Single(c => c.InstanceId == option.CardInstance);
                string target = current.Units.FirstOrDefault(u => u.InstanceId == option.TargetInstance)?.Name ?? "随机目标";
                rows.Add(new ViewComponent("Play" + i, ComponentKind.Button, card.Name + " → " + target + "　门槛 " + card.RequiredPower + "，实扣 " + card.ChargedPower, enabled: readOnly == null));
            }
            if (actions.Any(a => a.TargetInstance == null) || random.Count > 0)
            {
                Label("已知随机目标　" + (random.Count == 0 ? "尚未指定" : string.Join("、", random.Select(id => current.Units.First(u => u.InstanceId == id).Name))));
                for (int i = 0; i < current.Units.Count; i++)
                    if (current.Units[i].Active && current.Units[i].Side == VisibleSide.Enemy)
                        rows.Add(new ViewComponent("Random" + i, ComponentKind.Button, "追加目标 · " + current.Units[i].Name, enabled: readOnly == null));
                rows.Add(new ViewComponent("ClearRandom", ComponentKind.Button, "清除随机输入", enabled: readOnly == null && random.Count > 0));
            }
            if (!library && simulations is ISimulationSamplesApi)
                rows.Add(new ViewComponent("SampleControls", ComponentKind.Row, children: new[] {
                    new ViewComponent("SampleName", ComponentKind.Input, sampleName, accessibleName:"样本名称"),
                    new ViewComponent("SaveSample", ComponentKind.Button, "保存当前实况", enabled: readOnly == null) }));
            return new ViewComponent("Panel", ComponentKind.Column, children: new[] { new ViewComponent("Details", ComponentKind.Scroll, children: rows),
                new ViewComponent("Controls", ComponentKind.Row, children: new[] { new ViewComponent("Reset", ComponentKind.Button, library ? "从样本起点重算" : "从当前实战重新试算", enabled: readOnly == null),
                    new ViewComponent("Close", ComponentKind.Button, library ? "返回样本列表" : "返回战斗") }) });
        }

        private Result<Unit> Click(ViewContext ctx, ViewAction action)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || (library ? ctx.Scope.Kind != ScopeKind.Runtime : !current.Battle.Equals(ctx.Scope))) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "战斗试算已关闭。");
            if (library && choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先完成当前选择。");
            if (action.Key == "Close" && library) return OpenLibrary();
            if (action.Key == "Close") { visible = false; readOnly?.Dispose(); readOnly = null; }
            else if (readOnly != null) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "完成当前选择后可继续试算。");
            else if (action.Key == "Reset") { var fresh = library ? LoadSample(selectedSample) : Capture(ctx.Scope); if (!fresh.IsSuccess) message = fresh.Error.Message; }
            else if (action.Key == "SampleName") sampleName = action.Value ?? "";
            else if (action.Key == "SaveSample" && !library && simulations is ISimulationSamplesApi files)
            {
                var saved = files.CaptureSample(ctx.Scope, sampleName);
                message = saved.IsSuccess ? "已保存至本人实况样本：" + saved.Value.Name : saved.Error.Message;
            }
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
                    string title = current.Hand.Single(c => c.InstanceId == play.CardInstance).Name;
                    var changes = step.Value.Changes.Where(d => d.Field == "Power" || d.Field == "Health" || d.Field == "Shield").Select(d =>
                        (current.Units.FirstOrDefault(u => u.InstanceId == d.ObjectId)?.Name ?? "") + " " +
                        (d.Field == "Power" ? "能量" : d.Field == "Health" ? "生命" : "护盾") + " " + d.Before + "→" + d.After);
                    history.Add(step.Value.Index + " · " + title + "　" + string.Join("，", changes));
                    current = step.Value.Snapshot; random.RemoveRange(0, step.Value.UsedRandomInputs.Count); message = "";
                }
            }
            return views.Refresh(library ? samplePanel! : panel!);
        }
        private Result<Unit> OpenLibrary()
        {
            if (!scopes.HasLocalPlayer || choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先载入档案并完成当前选择。");
            Clear(); sampleAuthor = scopes.LocalPlayer; library = visible = true;
            var files = ((ISimulationSamplesApi)simulations).ListSamples();
            message = files.IsSuccess ? "" : files.Error.Message;
            if (files.IsSuccess) samples = files.Value;
            return views.Refresh(samplePanel!);
        }
        private ViewComponent RenderLibrary(ViewContext ctx)
        {
            if (!visible || !library || !scopes.HasLocalPlayer || !sampleAuthor.Equals(scopes.LocalPlayer)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            if (selectedSample.Length > 0) return Render(ctx);
            var rows = new List<ViewComponent>();
            if (samples.Count == 0) rows.Add(new ViewComponent("Empty", ComponentKind.Text, "尚无样本。在战斗试算中可保存当前实况。"));
            for (int i = 0; i < samples.Count; i++)
            {
                var item = samples[i];
                rows.Add(new ViewComponent("Open/" + i, ComponentKind.Button, item.Name + "　" +
                    (item.Issue.Length == 0 ? item.CapturedUtc.ToLocalTime().ToString("g") : item.Issue), enabled: item.Issue.Length == 0));
            }
            if (message.Length != 0) rows.Add(new ViewComponent("Message", ComponentKind.Text, message));
            rows.Add(new ViewComponent("CloseLibrary", ComponentKind.Button, "关闭"));
            return new ViewComponent("SampleLibrary", ComponentKind.Scroll, children: rows);
        }
        private Result<Unit> ClickLibrary(ViewContext ctx, ViewAction action)
        {
            if (!library || !scopes.HasLocalPlayer || !sampleAuthor.Equals(scopes.LocalPlayer)) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "样本库已关闭。");
            if (action.Key == "CloseLibrary") { Clear(); return views.Refresh(samplePanel!); }
            if (choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先完成当前选择。");
            if (selectedSample.Length != 0) return Click(ctx, action);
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
        private static bool Index(string key, string prefix, int count, out int value)
        { value = -1; return key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(key.Substring(prefix.Length), out value) && value >= 0 && value < count; }
        private void Clear()
        {
            visible = false; library = false; selectedSample = ""; samples = Array.Empty<SimulationSample>(); sampleAuthor = null; readOnly?.Dispose(); readOnly = null;
            if (session != null) simulations.CloseSimulation(session);
            session = null; current = null; history.Clear(); random.Clear(); actions.Clear();
        }
        public void Dispose() { Clear(); watch?.Dispose(); watch = null; }
    }
}
