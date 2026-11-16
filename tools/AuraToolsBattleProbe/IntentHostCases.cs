using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator IntentHostCase(RuleArchiveCandidate catalogue, IReadOnlyDictionary<string, NativeDamageType> types)
    {
        var actor = EnemyManager.Instance.enemyList.First();
        foreach (var operation in new[] { "execute", "end-round", "update-cooldowns", "plan" })
        {
            stage = "independent enemy " + operation;
            var before = Capture("intent-before-" + operation);
            var owner = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Unit && e.Fields["unit/InstanceId"].AsText() == actor.InstanceId).Id;
            using var frameTrace = new NativeFrameTrace();
            switch (operation) {
                case "execute": actor.FightAction.ActionExecute(); break;
                case "end-round": actor.EndRound(); break;
                case "update-cooldowns": actor.FightAction.CardUpdate(); break;
                default: actor.FightAction.ActionShow(Math.Max(0, actor.ActionCount)); break;
            }
            var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
            yield return Until(() => !ui.NowAnimation && ui.animationQueue.Count == 0 && ui.createCardQueue.Count == 0, "enemy action presentation fence");
            yield return Stable();
            var after = Capture("intent-after-" + operation);
            frameTrace.Dispose(); Check(!frameTrace.Overflowed, "complete enemy frame input trace");
            File.WriteAllText(Path.Combine(Output, "intent-frames-" + operation + ".json"), JsonConvert.SerializeObject(frameTrace.Samples, Formatting.Indented));
            RecordWorldTransition("intent-" + operation, "intent/" + operation, "intent-before-" + operation, "intent-after-" + operation, frameTrace,
                new Newtonsoft.Json.Linq.JObject { ["owner"] = owner });

        }
    }
}
