using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Effects;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting;
using Witch.UI.Window;
using Data.Save;
using Witch.Core;

namespace Aura.Core.Simulation
{
    internal sealed class NativeSimulationSource : IZoneSimulationSource
    {
        internal static int StatusLimit(string id)
        {
            var row=GameConfigManager.Instance.AllowedRow(DataType.Buff,id);
            return row!=null&&row.TryGetValue("UpperBound",out var text)&&
                int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int value)?value:0;
        }

        // A complete native continuation. Unrecognized statements stay visible as the first rule gap.
        private static readonly Regex AttackDone = new Regex(@"^\s*SetStatus\(\s*""Self""\s*\)\s*;\s*AddEvent\(\s*""AttackDone""\s*,\s*\(\s*\)\s*=>\s*\{\s*SetStatus\(\s*""AllTarget""\s*\)\s*;\s*Damage\(\s*""(?<amount>[0-9]+)""\s*,\s*""True""\s*\)\s*;\s*\}\s*\)\s*;?\s*$", RegexOptions.CultureInvariant);
        private readonly CombatCardService cards;
        private readonly Func<CardItem, string?> battleCardId;
        private readonly Func<ScopeRef, bool> hasEffectTransforms;
        private readonly Func<ScopeRef,bool>? basePrices;
        internal NativeSimulationSource(CombatCardService cards, Func<CardItem, string?> battleCardId, Func<ScopeRef, bool> hasEffectTransforms,Func<ScopeRef,bool>? basePrices=null)
        { this.cards = cards; this.battleCardId = battleCardId; this.hasEffectTransforms = hasEffectTransforms; this.basePrices=basePrices; }

        public Result<SimulationCapture> Read(ScopeRef battle, OwnerRef player, object issuer)=>Read(battle,player,issuer,null);
        public Result<SimulationCapture> Read(ScopeRef battle,OwnerRef player,object issuer,Action<CardZoneSnapshot>? zones)
        {
            var fight = FightManager.Instance;
            var actor = FightPlayer.Instance;
            var piles = FightCardManager.Instance;
            if (fight == null || actor?.Status == null || piles == null || fight.statuses == null || FightUI.cardItemList == null)
                return Result<SimulationCapture>.Failure(CoreErrorCode.SourceUnavailable, "The native battle and local hand are not available.");
            if (!string.Equals(actor.Status.InstanceId, player.Id, StringComparison.Ordinal))
                return Result<SimulationCapture>.Failure(CoreErrorCode.NotAuthorized, "The native actor differs from the requested perspective.");
            // The advisor also supports a mid-battle attach, which has no recording-start SampleScene.
            var body=actor.Status;
            var role=RoleTable.Instance;
            var epoch=fight.TempVarsMap;
            bool Current()=>cards.CurrentLocalBattle(battle,player)&&!FightUI.IsReset&&ReferenceEquals(FightManager.Instance,fight)&&
                fight.fightType is not (FightType.None or FightType.Win or FightType.Loss or FightType.Escape)&&
                ReferenceEquals(role,RoleTable.Instance)&&ReferenceEquals(epoch,fight.TempVarsMap)&&
                ReferenceEquals(FightPlayer.Instance?.Status,body)&&fight.statuses.TryGetValue(player.Id,out var current)&&ReferenceEquals(current,body);
            if(zones!=null&&!Current())return Result<SimulationCapture>.Failure(CoreErrorCode.SourceUnavailable,"正在等待本人战斗就绪。");
            var cardRules = new Dictionary<string, CardRule>(StringComparer.Ordinal);
            var unitRules = new Dictionary<string, UnitRule>(StringComparer.Ordinal);
            var units = new List<VisibleUnit>();
            var hand = new List<VisibleHandCard>();
            var trueType = NativeCombatHost.ReadDamageType("True");
            foreach (var unit in fight.statuses.Values.Where(s => s != null))
            {
                var side = unit.InstanceId == actor.Status.InstanceId ? VisibleSide.LocalPlayer :
                    unit.fatherObject is Enemy ? VisibleSide.Enemy : VisibleSide.Ally;
                var buffs = Combat.Careers.NativeCareerStatusImage.LiveBuffs(unit).Select(b => b.buffConfig).Where(b => b.Level > 0).ToArray();
                units.Add(new VisibleUnit(unit.InstanceId, unit.Name, side, unit.CurHp, unit.MaxHp, unit.Defend,
                    unit.state != IStatusManager.State.Dead && unit.CurHp > 0, buffs.Select(b => new VisibleBuff(b!.BuffId, b.Level)),
                    Combat.Cards.NativeCombatCards.SelectableUnit(unit)));
                string? gap = null;
                var reactions = new List<AttackCompletion>();
                foreach (var buff in buffs)
                {
                    if(StatusMath.Supported(buff.BuffId,buff.UpperBound,buff.ReducePerUse,buff.ReducePerAttacked))continue;
                    if (buff!.ReducePerUse == 0 && buff.ReducePerAttacked == 0 && buff.dataConfig?.data != null &&
                        buff.dataConfig.data.TryGetValue("ApplyScript", out string script) && script != null)
                    {
                        if(StatusMath.DeferredQueue(buff.BuffId,buff.UpperBound,script)&&
                            string.IsNullOrWhiteSpace(buff.dataConfig.data.GetValueOrDefault("InitScript",""))&&
                            string.IsNullOrWhiteSpace(buff.dataConfig.data.GetValueOrDefault("ClearScript","")))continue;
                        var match = AttackDone.Match(script);
                        if (trueType != null && match.Success && int.TryParse(match.Groups["amount"].Value, out int amount))
                        { reactions.Add(new AttackCompletion(buff.BuffId, amount, trueType.IgnoresShield)); continue; }
                    }
                    gap ??= "角色身上有需要原生战斗继续结算的状态。";
                }
                unitRules.Add(unit.InstanceId, new UnitRule(unit.fatherObject is FightPlayer, unit.dynamicVariables, unit.DamageFilter, gap, reactions,
                    unit.fatherObject is OtherObj or FightPlayer));
            }
            if (!unitRules.ContainsKey(actor.Status.InstanceId))
                return Result<SimulationCapture>.Failure(CoreErrorCode.SourceUnavailable, "The local combatant is still entering the field.");
            bool customGate = CommonCardItem.UseChecker.Any(check => !KnownAssembly(check.Method.DeclaringType));
            bool callbacks = CommonCardItem.UseCallback.Any(callback => !KnownAssembly(callback.Method.DeclaringType));
            bool transforms = hasEffectTransforms(battle);
            var legal = cards.ReadSimulation(battle,player,zones!=null);
            if (!legal.IsSuccess) return Result<SimulationCapture>.Failure(legal.Error);
            if(legal.Value.Zones is {} image)zones?.Invoke(image);
            var quotes = legal.Value.Actions.ToDictionary(action => action.Card.InstanceId, StringComparer.Ordinal);
            foreach (var item in FightUI.cardItemList.Where(c => c != null && c.dataConfig != null))
            {
                var config = item.dataConfig;
                string? id = battleCardId(item);
                if (id == null || !quotes.TryGetValue(id, out var action))
                    return Result<SimulationCapture>.Failure(CoreErrorCode.SourceUnavailable, "The native hand is still registering a card.");
                string def = config.data["Id"];
                string name = config.data.Localize(config.FaceKey("Name"));
                string script = config.data.TryGetValue("UseScript", out var text) ? text ?? "" : "";
                var target = item is AttackCardItem ? SimulationTarget.Selected :
                    script.IndexOf("AllRandomTarget", StringComparison.Ordinal) >= 0 ? SimulationTarget.RandomEnemy : SimulationTarget.Self;
                string? unavailable = customGate ? "A third-party native play eligibility check cannot be evaluated without side effects." :
                    !(item is CommonCardItem) ? "This card uses a different native play entry." : null;
                bool eligible = action.EligibleIgnoringEnergy && unavailable == null && item.enabled && !item.hasUse && item.status != null &&
                    item.status.state != IStatusManager.State.Dead && item.status.state != IStatusManager.State.NoAction && !item.Tags.Contains("Unusable") &&
                    (!config.Vars.TryGetValue("Usable", out var flag) || flag != "0");
                hand.Add(new VisibleHandCard(id, def, name, action.Cost.Threshold, action.Cost.Debit, eligible&&action.CanPlay, target,
                    unavailable, action.NeedsTarget ? action.VisibleTargets : null){RecheckEnergy=eligible});
                string? gap = transforms ? "A registered combat transform must run at the native damage boundary." :
                    callbacks ? "A third-party native play callback is present." :
                    action.Cost.Contributions.Any(c => c.Spec.Lifetime == CostLifetime.Play) ? "A one-play cost rule must be consumed across the remaining hand." :
                    item.enchScriptExecutor != null ? "The card has an unmodeled enchantment continuation." :
                    config.data.TryGetValue("DropScript", out var drop) && !string.IsNullOrWhiteSpace(drop) ? "The native discard script has additional effects." :
                    item.Tags.Contains("Recycle") && config.Vars.TryGetValue("OnceExCost", out var once) && once != "0" && !string.IsNullOrWhiteSpace(once)
                    ? "The retained card must reprice its one-play modifier." :
                    item.Tags.Contains("Burnout") || NativeCombatCards.UnsafeDisposition(item.Tags)
                    || config.Vars.TryGetValue("NeedRemove", out var remove) && remove == "True" ? "The card requires its native disposition or delayed continuation." : null;
                int extra = config.Vars.TryGetValue("ExUseCount", out var extraText) && int.TryParse(extraText, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                long count=(actor.Status.dynamicVariables.TryGetValue("UseCount",out var times)?(int)times:1)+(long)extra+CommonCardItem.ExUseCount;
                int repeats=count is >=0 and <=64?(int)count:-1;
                if (repeats < 0 || repeats > 64) gap = "The play count exceeds the isolated step budget.";
                if(item.Tags.Contains("Instant"))gap=CardRule.Deferred;
                string? attached=null;
                item.enchScriptExecutor?.dataConfig?.data?.TryGetValue("UseScript",out attached);
                cardRules.Add(id, CardRule.Read(script, target, item.Tags.Contains("Recycle"), repeats, gap,attached,
                    config.Vars.TryGetValue("IsAllFriend",out var friendly)&&friendly=="True",StatusLimit).Subsequent(1L+extra));
            }
            bool canPlay = legal.Value.Playable && !actor.isEnd && actor.Status.CurHp>0;
            long uses = (actor.Status.dynamicVariables.TryGetValue("UseCount", out var useCount) ? (int)useCount : 1) + (long)CommonCardItem.ExUseCount;
            int? standardUses = !customGate && !callbacks && !transforms && uses >= 0 && uses <= 64 ? (int)uses : null;
            var enemies = EnemyManager.Instance?.enemyList.Where(e => e != null && e.enabled && e.Status != null &&
                e.Status.state != IStatusManager.State.Dead).Select(e => e.Status.InstanceId) ?? Enumerable.Empty<string>();
            var friends = fight.roleQueue.Where(r => r != null && !string.IsNullOrEmpty(r.InstanceId) && fight.statuses.ContainsKey(r.InstanceId))
                .Select(r => r.InstanceId).ToList();
            foreach (var partner in fight.patternManager?.PatternList ?? Enumerable.Empty<Partner>())
                if (partner?.Status != null && partner.Status.state != IStatusManager.State.Dead && !friends.Contains(partner.Status.InstanceId))
                    friends.Add(partner.Status.InstanceId);
            var work = new BlueprintBattleFacts(actor.MaxPowerCount, trueType == null ? null : trueType.IgnoresShield,
                Commands.DebugPlayerMaxHpGainMultiplier, Commands.DebugPlayerHealMultiplier, enemies, friends,
                !customGate&&!callbacks&&!transforms&&basePrices?.Invoke(battle)==true&&legal.Value.Unmodified,
                GameSaveManager.GetValue<bool>(GameVar.LateThrow),transforms,NativeCombatHost.ReadDamageType("Dot")?.IgnoresShield);
            var rules = new BattleRules(issuer, fight.TempVarsMap["Strength"], fight.TempVarsMap["Perceive"], Commands.DebugPlayerDefendGainMultiplier,
                cardRules, unitRules, standardUses, work);
            if(zones!=null&&!Current())return Result<SimulationCapture>.Failure(CoreErrorCode.SourceUnavailable,"战斗主体已改变。");
            return Result<SimulationCapture>.Success(new SimulationCapture(actor.Status.InstanceId, canPlay, actor.CurPowerCount,
                piles.cardList.Count, piles.usedCardList.Count, hand, units, rules));
        }

        private static bool KnownAssembly(Type? type) => type != null &&
            (type.Assembly == typeof(CommonCardItem).Assembly || type.Assembly == typeof(NativeSimulationSource).Assembly);
    }
}
