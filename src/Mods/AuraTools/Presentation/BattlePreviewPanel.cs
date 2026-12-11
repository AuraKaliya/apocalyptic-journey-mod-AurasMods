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
        private bool visible;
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
                new MountSpec(ViewSurface.Overlay,new ViewRect(.19f,.14f,.81f,.86f)),capturesInput:true),RenderLibrary,ClickLibrary);
            if(!archive.IsSuccess)return Result<Unit>.Failure(archive.Error);
            samplePanel=archive.Value;
            var watch=lifetime.Observe(()=>{Clear();views.Refresh(samplePanel);});
            if(!watch.IsSuccess)return watch;
            var gui=((IGuiSource)views).Gui;
            void Leave(bool end){Clear();views.Refresh(samplePanel!);}
            var load=gui.Register(new GuiEntry("SimulationSamples","实况样本与试算",GuiArea.Settings,Leave,order:40,group:"记录与回放"),_=>OpenLibrary());
            if(!load.IsSuccess)return Result<Unit>.Failure(load.Error);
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
            history.Clear(); random.Clear(); message = "";
            return Result<Unit>.Success(Unit.Value);
        }

        private ViewComponent Render(ViewContext ctx)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || ctx.Scope.Kind != ScopeKind.Runtime) return new ViewComponent("Hidden", ComponentKind.Hidden);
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
                rows.Add(new ViewComponent("Play" + i, ComponentKind.Button, card.Name + " → " + target + "　门槛 " + card.RequiredPower + "，实扣 " + card.ChargedPower));
            }
            if (actions.Any(a => a.TargetInstance == null) || random.Count > 0)
            {
                Label("已知随机目标　" + (random.Count == 0 ? "尚未指定" : string.Join("、", random.Select(id => current.Units.First(u => u.InstanceId == id).Name))));
                for (int i = 0; i < current.Units.Count; i++)
                    if (current.Units[i].Active && current.Units[i].Side == VisibleSide.Enemy)
                        rows.Add(new ViewComponent("Random" + i, ComponentKind.Button, "追加目标 · " + current.Units[i].Name));
                rows.Add(new ViewComponent("ClearRandom", ComponentKind.Button, "清除随机输入",enabled:random.Count > 0));
            }
            return new ViewComponent("Panel", ComponentKind.Column, children: new[] { new ViewComponent("Details", ComponentKind.Scroll, children: rows),
                new ViewComponent("Controls", ComponentKind.Row, children: new[] { new ViewComponent("Reset", ComponentKind.Button, "从样本起点重算"),
                    new ViewComponent("Close", ComponentKind.Button, "返回样本列表") }) });
        }

        private Result<Unit> Click(ViewContext ctx, ViewAction action)
        {
            if (!visible || current == null || session == null || !current.Player.Equals(scopes.LocalPlayer) || ctx.Scope.Kind != ScopeKind.Runtime) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "战斗试算已关闭。");
            if(action.Key=="Close")return OpenLibrary();
            if(action.Key=="Reset"){var fresh=LoadSample(selectedSample);if(!fresh.IsSuccess)message=fresh.Error.Message;}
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
            if(capturing.HasValue)return new ViewComponent("Capture",ComponentKind.Column,children:new[]{
                GuiControls.Label("Title","保存本人结构化战斗样本"),
                new ViewComponent("SampleName",ComponentKind.Input,sampleName,accessibleName:"样本名称"),
                GuiControls.Label("Result",message),GuiControls.Action("SaveSample","保存当前实况"),
                GuiControls.Action("CloseLibrary","关闭")});
            if (selectedSample.Length > 0) return Render(ctx);
            var rows = new List<ViewComponent>();
            if (samples.Count == 0) rows.Add(new ViewComponent("Empty", ComponentKind.Text, "尚无样本。战斗中可从设置的记录与回放分类保存当前实况。"));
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
            if (action.Key=="CloseLibrary"||!visible||!scopes.HasLocalPlayer||!sampleAuthor.Equals(scopes.LocalPlayer))
            { Clear(); return views.Refresh(samplePanel!); }
            if (choices.HasPendingInput) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先完成当前选择。");
            if(capturing.HasValue)
            {
                if(action.Key=="SampleName"){sampleName=action.Value??"";return Result<Unit>.Success(Unit.Value);}
                if(action.Key=="SaveSample")
                {
                    var saved=((ISimulationSamplesApi)simulations).CaptureSample(capturing.Value,sampleName);
                    message=saved.IsSuccess?"已保存 · "+saved.Value.Name:saved.Error.Message;
                }
                return views.Refresh(samplePanel!);
            }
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
            lifetime.Close();
            visible = false; capturing = null; selectedSample = ""; samples = Array.Empty<SimulationSample>(); sampleAuthor = null;
            if (session != null) simulations.CloseSimulation(session);
            session = null; current = null; history.Clear(); random.Clear(); actions.Clear();
        }
        public void Dispose() { lifetime.Dispose(); Clear(); }
    }
}
