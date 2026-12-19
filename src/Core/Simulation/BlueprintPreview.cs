using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using Aura.Core.Workshop.Graph;

namespace Aura.Core.Simulation;

/// <summary>Visits the same lowered program as the native card compiler while operating on immutable visible snapshots.</summary>
internal sealed partial class BlueprintPreview
{
    private sealed class Missing : Exception
    {
        internal readonly string Node;
        internal Missing(string node, string reason) : base(reason) => Node = node;
    }
    private sealed class Frame
    {
        internal string? Current;
        internal readonly Dictionary<string, double> Numbers;
        internal readonly Dictionary<string, string?> Actors;
        internal Frame() { Numbers = new(); Actors = new(); }
        private Frame(Frame original) { Current = original.Current; Numbers = new(original.Numbers); Actors = new(original.Actors); }
        internal Frame Child() => new(this);
    }
    private readonly WorkDraft draft;
    private readonly WorkCompilation compiled;
    private readonly IReadOnlyList<string> random;
    private readonly List<string> consumed = new();
    private BattleSnapshot initial, state;
    private string? selected;
    private string node = "Entry";
    private int budget;
    private bool stop;

    private BlueprintPreview(WorkDraft draft, WorkCompilation compiled, BattleSnapshot source, IReadOnlyList<string> random)
    { this.draft = draft; this.compiled = compiled; this.random = random; initial = state = source; }
    private BattleRules Rules => (BattleRules)state.Boundary;
    internal static Result<SimulationStep> Run(WorkDraft draft, WorkCompilation compiled, BattleSnapshot source,
        WorkTrigger trigger, string? target, IReadOnlyList<string> random, Recording? recording=null)
    {
        if (random == null || random.Any(string.IsNullOrEmpty) || trigger != WorkTrigger.Use && target != null)
            return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "本入口的目标或随机输入无效。");
        if (trigger != WorkTrigger.Use && !compiled.Has(trigger))
            return Result<SimulationStep>.Failure(CoreErrorCode.SourceUnavailable, "作品没有此入口。");
        var preview = new BlueprintPreview(draft, compiled, source, random){recording=recording};
        try
        {
            if(!source.Units.Any(u=>u.InstanceId==source.ActorUnitId&&u.Active&&u.Health>0))
                return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput,"当前使用者已不在场，无法触发卡牌。");
            if (trigger == WorkTrigger.Use)
            {
                var rules = preview.Rules;
                if (!rules.WorkUseCount.HasValue) throw new Missing("UseToDiscard", "快照未证明使用次数及普通弃牌去向。");
                if (!rules.Units.TryGetValue(source.ActorUnitId, out var actor)) throw new Missing("Use", "缺少使用者的原身体。");
                if (actor.Gap != null) throw new Missing("Use", actor.Gap);
                var (threshold,debit)=BlueprintBattleFacts.BasePrice(draft.Content.Cost,actor);
                if (!source.CanPlay || !source.Units.Any(u => u.InstanceId == source.ActorUnitId && u.Active) || source.Power < threshold)
                    return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "本次行动窗口、资格门槛或可用能量不足。");
                if (compiled.BlueprintTargeted)
                {
                    if (source.Units.Any(u => u.InstanceId != source.ActorUnitId && !u.SelectableByCard.HasValue))
                        throw new Missing("Target", "快照缺少原生可选目标。");
                    var eligible = source.Units.Where(u => u.InstanceId != source.ActorUnitId && u.Active && u.SelectableByCard == true);
                    preview.selected = eligible.FirstOrDefault(u => target == null || u.InstanceId == target)?.InstanceId;
                    if (preview.selected == null) return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "没有匹配的原生可选目标。");
                }
                string id = recording?.Hand??("work-preview-"+(recording==null?source.DiscardCount:++recording.Source.Serial));
                if (recording?.Hand==null&&source.Hand.Any(h => h.InstanceId == id)) return Result<SimulationStep>.Failure(CoreErrorCode.Conflict, "草稿试算牌重复。");
                if(recording is {Hand:null}&&recording.Start.Practice)
                    id+="-"+draft.LocalId+"-"+draft.Revision.Value+"-"+Aura.Foundation.Storage.AtomicFileStore.Digest(
                        WorkFormat.Encode(WorkFormat.WriteContent(draft.Content)));
                string definition=draft.Resource.ToString();
                if(recording is {Hand:null}&&recording.Start.Practice&&!draft.Content.Burnout)
                {
                    definition="played/"+id;
                    recording.Source.Cards.Add(definition,TrialSource.Freeze(draft));
                }
                var card = new VisibleHandCard(id, definition, draft.Content.Name, threshold, debit, true, compiled.TargetFor(trigger));
                if(recording?.Hand==null)preview.initial=preview.Copy(hand:source.Hand.Concat(new[]{card}));
                else card=source.Hand.Single(h=>h.InstanceId==id);
                preview.state = preview.Copy(power:checked(source.Power-debit),hand:source.Hand.Where(h=>h.InstanceId!=id));
                preview.Record(draft.Content.Blueprint!.Nodes.FirstOrDefault(n=>n.TypeId=="entry.Use")?.Id??"",
                    preview.initial,"消耗 "+debit+" 点能量");
                void Throw()
                {
                    if(draft.Content.Burnout)return;
                    if(recording?.Start.Practice==true)recording.Discard.Add(card);
                    preview.state = preview.Copy(discard:checked(preview.state.DiscardCount+1));
                    var prior=preview.selected;preview.selected=null;
                    preview.Entry(CardRuleTrigger.Discard);
                    preview.selected=prior;
                }
                bool late=rules.Work?.LateThrow!=false;
                if(!late)Throw();
                else if(recording!=null&&!draft.Content.Burnout)
                    recording.OnSelection=()=>
                    {
                        if(rules.WorkUseCount!=1||compiled.Blueprint!.Program.Any(r=>r.Trigger==CardRuleTrigger.Discard))
                            throw new Missing(preview.node,"选牌期间存在额外使用或丢弃效果，需要原生续步。");
                        late=false;Throw();
                    };
                for(int i=0;i<rules.WorkUseCount.Value;i++)preview.Entry(CardRuleTrigger.Use);
                if(recording!=null)recording.OnSelection=null;
                if(late)Throw();
            }
            else preview.Entry(trigger == WorkTrigger.Draw ? CardRuleTrigger.Draw : CardRuleTrigger.Discard);
            return preview.Finish(null);
        }
        catch (Missing e) { return preview.Finish(new SimulationGap(e.Node, e.Message)); }
        catch (OverflowException) { return preview.Finish(new SimulationGap(preview.node, "该节点的数字超出试算范围。")); }
    }
    private Result<SimulationStep> Finish(SimulationGap? gap) => Result<SimulationStep>.Success(new SimulationStep(1, state,
        IsolatedBattle.Compare(initial, state), consumed, gap));
    private BattleSnapshot Copy(int? power = null, int? discard = null, IEnumerable<VisibleHandCard>? hand = null, IEnumerable<VisibleUnit>? units = null,int? draw=null) =>
        new(state.Battle, state.Player, state.Revision, state.ActorUnitId, state.CanPlay, power ?? state.Power, draw??state.DrawCount,
            discard ?? state.DiscardCount, hand ?? state.Hand, units ?? state.Units, state.Boundary);

    private void Entry(CardRuleTrigger trigger)
    {
        foreach (var rule in compiled.Blueprint!.Program.Where(r => r.Trigger == trigger))
        {
            if(trigger!=CardRuleTrigger.Use)Record(rule.Id,state,trigger==CardRuleTrigger.Draw?"已抽到本牌":"已丢弃本牌");
            stop=false; budget=0; Visit(rule.Blocks,new Frame());
        }
    }
    private void Count(string id)
    {
        if (id.Length > 0) node = id;
        if (++budget > 4096) throw new Missing(node, "该入口超出 4096 步试算预算。");
    }
    private void Visit(IEnumerable<CardRuleBlock> blocks, Frame frame)
    {
        foreach (var block in blocks)
        {
            if (stop) return;
            Count(block.Id);
            var prior=state;
            int outer=iteration;
            switch (block.Kind)
            {
                case CardBlockKind.If:
                    bool yes=Value(block.Condition,frame)!=0;
                    Record(block.Id,prior,yes?"成立":"不成立",yes?"then":"else");
                    Visit(yes?block.Then:block.Else,frame.Child()); break;
                case CardBlockKind.Repeat:
                    double repeat = Value(block.Value, frame);
                    if (repeat != Math.Floor(repeat) || repeat < 0 || repeat > 64) throw new Missing(block.Id, "重复次数需要 0–64 的整数。");
                    Record(block.Id,prior,"重复 "+repeat+" 次",repeat>0?"body":"next");
                    for (int i = 0; i < repeat && !stop; i++) { iteration=i+1; Count(block.Id); Visit(block.Then, frame.Child()); }
                    iteration=outer;
                    break;
                case CardBlockKind.ForEach:
                    var objects=Objects(block.Object,frame).ToArray();
                    Record(block.Id,prior,"遍历 "+objects.Length+" 名角色",objects.Length>0?"body":"next");iteration=0;
                    foreach (var id in objects)
                    {
                        if (stop) return;
                        iteration++; Count(block.Id); var child = frame.Child(); child.Current = id;
                        if (Alive(id) && Value(block.Condition, child) != 0) Visit(block.Then, child);
                    }
                    iteration=outer;break;
                case CardBlockKind.PickEnemy: case CardBlockKind.PickFriend: case CardBlockKind.PickFromSet:
                    var options = Objects(block.Object, frame).ToArray();
                    var chosen = frame.Child();
                    if (options.Length == 0) { Record(block.Id,prior,"无可选目标","else"); Visit(block.Else, chosen); }
                    else
                    {
                        if(recording==null&&(consumed.Count>=random.Count||!options.Contains(random[consumed.Count],StringComparer.Ordinal)))
                            throw new Missing(block.Id,"请依照本节点当时的候选次序提供一位原随机目标。");
                        string pick=recording==null?random[consumed.Count]:Ask(block.Id,TrialChoiceKind.Random,options,1)[0];
                        consumed.Add(pick);chosen.Actors[block.Id]=pick;
                        Record(block.Id,prior,"从 "+options.Length+" 名角色中选中","then",pick);Visit(block.Then,chosen);
                    }
                    break;
                case CardBlockKind.RememberNumber: frame.Numbers[block.Id] = Value(block.Value, frame); Record(block.Id,prior,"记住 "+frame.Numbers[block.Id]);break;
                case CardBlockKind.RememberObject: frame.Actors[block.Id] = Objects(block.Object, frame).FirstOrDefault(); Record(block.Id,prior,"记住角色","next",frame.Actors[block.Id]??"");break;
                case CardBlockKind.Stop: Record(block.Id,prior,"结束本次流程","");stop = true; break;
                case CardBlockKind.Effect:
                    var targets = Objects(block.Object, frame).ToArray();
                    double number = CustomCardNames.HasAmount(block.Effect) ? Value(block.Value, frame) : 0;
                    if (number < 0) throw new Missing(block.Id, "效果的数量不能是负数。");
                    int amount=checked((int)Math.Floor(number));
                    string detail=targets.Length==0?"无有效目标":amount+" 点";
                    if(targets.Length>0)
                    {
                        if(recording!=null && block.Effect is CardEffectKind.Draw or CardEffectKind.Discard or CardEffectKind.Burn or CardEffectKind.SelectFromDeck or CardEffectKind.SelectFromDiscard)
                        {
                            if(amount>64)throw new Missing(block.Id,"单次操作最多 64 张。");
                            detail=amount==0?"0 张":MoveCards(block,amount);
                        }
                        else Effect(block,targets,amount);
                    }
                    Record(block.Id,prior,detail,"next",targets.Length==1?targets[0]:"");
                    break;
                default: throw new Missing(block.Id, "此流程节点的规则未知。");
            }
        }
    }
    private bool Alive(string? id) => id != null && state.Units.Any(u => u.InstanceId == id && u.Active && u.Health > 0);
    private IEnumerable<string> Objects(CardObjectReference o, Frame frame)
    {
        if (o.Kind is CardObjectKind.Enemies or CardObjectKind.Friends or CardObjectKind.All)
        {
            var order = Rules.Work ?? throw new Missing(node, "该快照没有原生敌人、队伍与伙伴的遍历顺序。");
            return (o.Kind == CardObjectKind.Enemies ? order.Enemies : o.Kind == CardObjectKind.Friends ? order.Friends :
                order.Enemies.Concat(order.Friends)).Where(Alive);
        }
        string? one = o.Kind switch { CardObjectKind.Self => state.ActorUnitId, CardObjectKind.Target => selected,
            CardObjectKind.Current => frame.Current, CardObjectKind.Saved => frame.Actors.GetValueOrDefault(o.VariableId), _ => null };
        return Alive(one) ? new[]{one!} : Array.Empty<string>();
    }
    private double Read(CardValue value, Frame frame)
    {
        string? id = Objects(value.Object, frame).FirstOrDefault();
        var body = state.Units.FirstOrDefault(u => u.InstanceId == id);
        if (body == null) throw new Missing(value.NodeId, "该角色已经离场或当前入口没有选定目标。");
        return value.Field switch
        {
            CardDataField.Health => body.Health, CardDataField.MaxHealth => body.MaxHealth, CardDataField.Shield => body.Shield,
            CardDataField.MissingHealth => Math.Max(0, body.MaxHealth - body.Health),
            CardDataField.HealthPercent => body.MaxHealth > 0 ? (double)body.Health / body.MaxHealth : 0,
            CardDataField.BuffStacks => body.Buffs.FirstOrDefault(b => b.Id == value.ResourceId)?.Stacks ?? 0,
            _ when id != state.ActorUnitId => throw new Missing(value.NodeId, "这项牌区或能量数据仅属于原使用者。"),
            CardDataField.Energy => state.Power, CardDataField.MaxEnergy => Rules.Work?.MaxEnergy ?? throw new Missing(value.NodeId, "快照缺少能量上限。"),
            CardDataField.HandCount => state.Hand.Count, CardDataField.DeckCount => state.DrawCount,
            CardDataField.DiscardCount => state.DiscardCount, CardDataField.CardCost => draft.Content.Cost,
            _ => throw new Missing(value.NodeId, "没有这一项可见数据。")
        };
    }
    private double Value(CardValue value, Frame frame)
    {
        if (!CardBlueprintNumbers.Conversion(value.Kind)) Count(value.NodeId);
        double N(int i) => Value(value.Inputs[i], frame);
        double n;
        switch (value.Kind)
        {
            case CardValueKind.Number: n = value.Number; break;
            case CardValueKind.Read: n = Read(value, frame); break;
            case CardValueKind.Exists: n = Objects(value.Object, frame).Any() ? 1 : 0; break;
            case CardValueKind.Variable:
                if (!frame.Numbers.TryGetValue(value.VariableId, out n)) throw new Missing(node, "对应的数值捕获尚未执行。"); break;
            case CardValueKind.Add: n = N(0) + N(1); break;
            case CardValueKind.Subtract: n = N(0) - N(1); break;
            case CardValueKind.Multiply: n = N(0) * N(1); break;
            case CardValueKind.Divide:
                double dividend = N(0), divisor = N(1); if (divisor == 0) throw new Missing(value.NodeId, "除数为零。"); n = dividend / divisor; break;
            case CardValueKind.Minimum: n = Math.Min(N(0), N(1)); break;
            case CardValueKind.Maximum: n = Math.Max(N(0), N(1)); break;
            case CardValueKind.Floor: n = Math.Floor(N(0)); break;
            case CardValueKind.Ceiling: n = Math.Ceiling(N(0)); break;
            case CardValueKind.Clamp:
                double x = N(0), low = N(1), high = N(2);
                if (low > high) throw new Missing(value.NodeId, "范围上下限颠倒。"); n = Math.Max(low, Math.Min(x, high)); break;
            case CardValueKind.Approximately:
                double left = N(0), right = N(1), tolerance = N(2);
                if (tolerance < 0) throw new Missing(value.NodeId, "容差不能为负数。"); n = Math.Abs(left - right) <= tolerance ? 1 : 0; break;
            case CardValueKind.Equal: n = N(0) == N(1) ? 1 : 0; break;
            case CardValueKind.NotEqual: n = N(0) != N(1) ? 1 : 0; break;
            case CardValueKind.Greater: n = N(0) > N(1) ? 1 : 0; break;
            case CardValueKind.AtLeast: n = N(0) >= N(1) ? 1 : 0; break;
            case CardValueKind.Less: n = N(0) < N(1) ? 1 : 0; break;
            case CardValueKind.AtMost: n = N(0) <= N(1) ? 1 : 0; break;
            case CardValueKind.Or: n = N(0) != 0 || N(1) != 0 ? 1 : 0; break;
            case CardValueKind.And: n = N(0) != 0 && N(1) != 0 ? 1 : 0; break;
            case CardValueKind.Not: n = N(0) == 0 ? 1 : 0; break;
            case CardValueKind.AsNumber: case CardValueKind.AsRatio: n = N(0); break;
            case CardValueKind.PercentPoints: n = N(0) * 100; break;
            default: throw new Missing(value.NodeId, "此数据节点的规则未知。");
        }
        if (!double.IsFinite(n) || Math.Abs(n) > 1000000) throw new Missing(value.NodeId, "数值超过有限范围。");
        if(recording!=null && value.NodeId.Length>0)recording.Values[value.NodeId]=n;
        return n;
    }
    private void Effect(CardRuleBlock block, IReadOnlyList<string> targets, int amount)
    {
        var actor = Rules.Units[state.ActorUnitId];
        if (actor.Gap != null) throw new Missing(block.Id, actor.Gap);
        if (block.Effect is CardEffectKind.Damage or CardEffectKind.TrueDamage or CardEffectKind.Shield or CardEffectKind.Heal)
        {
            if(Rules.Work?.HasTransforms==true)throw new Missing(block.Id,"本场战斗有额外效果规则，需要原生结算。");
            if (block.Effect == CardEffectKind.Damage && targets.Count > 1 && actor.AfterAttack.Length > 0)
                throw new Missing(block.Id, "群体伤害后的原攻击完成监听须在全组结算后处理。");
            var kind = block.Effect switch { CardEffectKind.Damage => SimEffectKind.Damage,
                CardEffectKind.TrueDamage => SimEffectKind.TrueDamage, CardEffectKind.Shield => SimEffectKind.Shield, _ => SimEffectKind.Heal };
            var rule = new CardRule("", false, 1, new[]{new SimEffect(kind, amount, SimulationTarget.Selected)}, null);
            foreach (string target in targets)
            {
                var step = new IsolatedBattle(state).Trigger(draft.Resource.ToString(), rule, Array.Empty<string>(), target,describe:false);
                if (!step.IsSuccess) throw new Missing(block.Id, step.Error.Message);
                if (step.Value.FirstGap is {} gap) throw new Missing(block.Id, gap.Operation=="Death"?"目标濒死，需要在战斗中判定死亡或复活。":
                    gap.Reason.Any(ch=>ch>127)?gap.Reason:"此效果依赖原生战斗规则，无法继续试算。");
                state = step.Value.Snapshot;
            }
        }
        else if (block.Effect == CardEffectKind.Energy) state = Copy(power: checked(state.Power + amount));
        else if (block.Effect == CardEffectKind.MaxHealth)
        {
            var changed = state.Units.ToDictionary(u => u.InstanceId, StringComparer.Ordinal);
            foreach (string id in targets)
            {
                var r = Rules.Units[id]; var u = changed[id];
                if (r.Gap != null) throw new Missing(block.Id, r.Gap);
                int increase = r.Player ? checked((int)Math.Round(amount * (Rules.Work?.PlayerHealthGain ??
                    throw new Missing(block.Id, "快照缺少本人的生命上限倍率。")), MidpointRounding.ToEven)) : amount;
                changed[id] = new VisibleUnit(id, u.Name, u.Side, checked(u.Health + increase), checked(u.MaxHealth + increase),
                    u.Shield, u.Active, u.Buffs, u.SelectableByCard);
            }
            state = Copy(units: state.Units.Select(u => changed[u.InstanceId]));
        }
        else if (block.Effect is CardEffectKind.Draw or CardEffectKind.Discard or CardEffectKind.Burn or CardEffectKind.SelectFromDeck or CardEffectKind.SelectFromDiscard)
        {
            if (amount > 64) throw new Missing(block.Id, "单次操作最多 64 张。");
            if (amount == 0 || block.Effect is CardEffectKind.Discard or CardEffectKind.Burn && state.Hand.Count == 0 ||
                block.Effect == CardEffectKind.SelectFromDeck && state.DrawCount == 0 || block.Effect == CardEffectKind.SelectFromDiscard && state.DiscardCount == 0) return;
            throw new Missing(block.Id, block.Effect == CardEffectKind.Draw ? "后续牌面和抽到脚本需要原牌堆输入。" : "此步需要本人确认的具体实牌及其原生移区回执。");
        }
        else throw new Missing(block.Id, block.Effect is CardEffectKind.AddBuff or CardEffectKind.RemoveBuff ?
            "此步需要对应状态的原生监听、层数限制及原持有者回执。" : "此步需要原生洗牌结果或结束回合的续步。");
    }
}
