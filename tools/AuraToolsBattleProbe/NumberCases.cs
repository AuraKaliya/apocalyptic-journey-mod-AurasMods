using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator NumberCase()
    {
        ActorValueCase();
        var original = Capture("numbers-before");
        var player = (StatusManager)FightPlayer.Instance.Status;
        var enemy = (StatusManager)EnemyManager.Instance.enemyList.First().Status;
        var savedPlayer = player.dynamicVariables.ToArray(); var savedEnemy = enemy.dynamicVariables.ToArray();
        var playerFilters = player.DamageFilter.ToArray(); var enemyFilters = enemy.DamageFilter.ToArray();
        var cultureBefore = CultureInfo.CurrentCulture;
        var strength = FightManager.Instance.TempVarsMap["Strength"]; var perceive = FightManager.Instance.TempVarsMap["Perceive"];
        var golden = new JArray(); var descriptionCount = 0;
        static int Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        try
        {
            foreach (var difficulty in new[] { 0, 1, 2, 20, 21, 120, 121 })
            for (var layer = 0; layer <= 48; layer++)
                golden.Add(new JObject { ["kind"] = "map-positive", ["layer"] = layer, ["difficulty"] = difficulty, ["actual"] = Bits(Globals.MapEnemyPositiveFunc(layer, difficulty)) });
            var dice = (Dice)typeof(Dice).GetMethod("WithCursor", All)!.Invoke(Dice.Default, new object[] { 0 });
            var originalPool = TempDataManager.seeds;
            try
            {
            foreach (var width in new[] { 3, 7, 10, 31, 33, 100, 127, 133, 256, 1023, 4096, 65535, 1048573 })
            foreach (var boundary in new[] { 1, width / 2, width - 1 })
            foreach (var offset in new[] { -1, 0, 1 })
            {
                var sample = BitConverter.ToSingle(BitConverter.GetBytes(Bits((float)((double)boundary / width)) + offset), 0);
                // Controlled input to the real Dice arithmetic, entirely within
                // this synchronous block; no frame or other callback is advanced.
                TempDataManager.seeds = new[] { sample };
                var actual = dice.WithRange(-2, width - 3).Roll().Value;
                golden.Add(new JObject { ["kind"] = "dice", ["sampleBits"] = Bits(sample), ["minimum"] = -2, ["maximum"] = width - 3, ["actual"] = actual });
            }
            }
            finally { TempDataManager.seeds = originalPool; }
            foreach (var cultureName in new[] { "en-US", "fr-FR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
                foreach (var text in new[] { "0", "-5", "2.5", "2,5", "3.5", "-2.5", "2147483648", "-2147483649", "1e3", "NaN", "no-number" })
                {
                    var actual = CustomConverter.ToInt(text); var expected = NativeCombatNumbers.TextToInt(text, CultureInfo.CurrentCulture);
                    golden.Add(new JObject { ["kind"] = "text", ["culture"] = cultureName, ["text"] = text, ["actual"] = actual });
                    if (actual != expected) throw new InvalidOperationException("Native text conversion differs: " + cultureName + "/" + text + "/" + actual + "/" + expected);
                }
                foreach (var value in new[] { 0f, 2.5f, 3.5f, -2.5f, 163000128f, float.MaxValue, float.NaN, float.PositiveInfinity })
                {
                    var actual = CustomConverter.ToInt((object)value); var expected = NativeCombatNumbers.FloatObjectToInt(value, CultureInfo.CurrentCulture);
                    golden.Add(new JObject { ["kind"] = "float-object", ["culture"] = cultureName, ["valueBits"] = Bits(value), ["actual"] = actual });
                    if (actual != expected) throw new InvalidOperationException("Native object conversion differs: " + value + "/" + actual + "/" + expected);
                }
                foreach (var source in new[] { player, enemy })
                foreach (var attribute in new[] { -12, 0, 7, 70 })
                foreach (var percent in new[] { -.25f, 0f, .999f, 1.3f, 2000000f })
                {
                    FightManager.Instance.TempVarsMap["Strength"] = attribute; FightManager.Instance.TempVarsMap["Perceive"] = attribute;
                    source.dynamicVariables["PercentDamage"] = percent; source.dynamicVariables["DefaultDamage"] = 2.99f;
                    source.dynamicVariables["TruePercentDamage"] = percent; source.dynamicVariables["DefendPercent"] = percent;
                    source.dynamicVariables["AttackedPercentDamage"] = percent; source.dynamicVariables["AttackedDefaultDamage"] = -2.1f;
                    foreach (var basis in new[] { -5, 0, 1, 9, 100, 2147483647 })
                    {
                        foreach (var isTrue in new[] { false, true })
                        {
                            var actual = source.DamageCalculate(basis, isTrue);
                            var expected = NativeCombatNumbers.Damage(basis, isTrue, ReferenceEquals(source, player), attribute, percent, 2.99f, percent);
                            golden.Add(new JObject { ["kind"] = "damage", ["basis"] = basis, ["true"] = isTrue, ["player"] = ReferenceEquals(source, player),
                                ["attribute"] = attribute, ["percentBits"] = Bits(percent), ["additionBits"] = Bits(2.99f), ["actual"] = actual });
                            if (actual != expected) throw new InvalidOperationException("Native damage calculation differs: " + basis + "/" + percent + "/" + actual + "/" + expected);
                        }
                        var defence = source.DefenceCalculate(basis);
                        var predictedDefence = NativeCombatNumbers.Defence(basis, ReferenceEquals(source, player), attribute, percent, Commands.DebugPlayerDefendGainMultiplier, CultureInfo.CurrentCulture);
                        golden.Add(new JObject { ["kind"] = "defence", ["basis"] = basis, ["player"] = ReferenceEquals(source, player), ["culture"] = cultureName,
                            ["attribute"] = attribute, ["percentBits"] = Bits(percent), ["debugBits"] = Bits(Commands.DebugPlayerDefendGainMultiplier), ["actual"] = defence });
                        if (defence != predictedDefence) throw new InvalidOperationException("Native defence calculation differs: " + basis + "/" + percent + "/" + defence + "/" + predictedDefence);
                        var received = source.UnDamageCalucate(basis); var predictedReceived = NativeCombatNumbers.Received(basis, -2.1f, percent);
                        golden.Add(new JObject { ["kind"] = "received", ["basis"] = basis, ["percentBits"] = Bits(percent), ["additionBits"] = Bits(-2.1f), ["actual"] = received });
                        if (received != predictedReceived) throw new InvalidOperationException("Native receiving calculation differs.");
                    }
                }
                FightManager.Instance.TempVarsMap["Strength"] = 11; FightManager.Instance.TempVarsMap["Perceive"] = 7;
                foreach (var source in new[] { player, enemy })
                {
                    source.dynamicVariables["PercentDamage"] = 1.2f; source.dynamicVariables["DefaultDamage"] = 2.5f;
                    source.dynamicVariables["TruePercentDamage"] = 1.5f; source.dynamicVariables["DefendPercent"] = 1.1f;
                    source.dynamicVariables["HealMultiplier"] = 1.6f;
                    source.dynamicVariables["AttackedPercentDamage"] = .9f; source.dynamicVariables["AttackedDefaultDamage"] = 1f;
                    source.DamageFilter["card_1"] = 25f; source.DamageFilter["Normal"] = 10f;
                }
                var context = BattleCaptureRuntime.Capture().Snapshot;
                foreach (var self in new[] { player, enemy })
                foreach (var target in new StatusManager?[] { null, player, enemy })
                foreach (var cardType in new[] { DataType.Card, DataType.EnemyCard })
                {
                    var config = new DataConfig(cardType == DataType.Card ? "card_1" : "enemycard_OrdinaryHit", cardType);
                    var executor = (ScriptExecutor)config.scriptExecutor; executor.Self = self; executor.Target = target;
                    long Unit(StatusManager? unit) => unit == null ? 0 : context.Entities.Single(x => x.Kind == EntityKind.Unit && x.Fields["unit/InstanceId"].AsText() == unit.InstanceId).Id;
                    var model = context.Fork(); var configId = model.Entities.Keys.Max() + 1; var executorId = configId + 1;
                    var fields = new Dictionary<string, StateValue> { ["executor"] = StateValue.Reference(executorId), ["dataType"] = StateValue.Text(cardType.ToString()), ["definitionId"] = StateValue.Text(config.data["Id"]) };
                    model.Entities[configId] = new StateEntity(configId, EntityKind.StateBlock, "native:description-fixture", 0, StateLifetime.Instance, fields);
                    model.Entities[executorId] = new StateEntity(executorId, EntityKind.StateBlock, "native:ScriptExecutor", configId, StateLifetime.Instance,
                        new Dictionary<string, StateValue> { ["Self"] = StateValue.Reference(Unit(self)), ["Target"] = StateValue.Reference(Unit(target)) });
                    foreach (var type in new[] { "Damage", "MultiDamage", "TrueDamage", "MulTrueDamage", "Defence", "Hp", "Heal", "Power", "Draw", "Money", "Buff", "Value", "unknown-passthrough" })
                    foreach (var basis in new[] { "0", "9", "-2", "2.5", "2,5" })
                    {
                        var input = type.StartsWith("Mul", StringComparison.Ordinal) ? basis + "*3" : basis;
                        executor.AddDescription("1", type, input);
                        NativeDescriptionRules.Apply(model, new[] { StateValue.Reference(configId), StateValue.Text("1"), StateValue.Text(type), StateValue.Text(input) });
                        var expected = model.Entities[configId].Fields["vars/DesVal1"].AsText(); var actual = config.Vars["DesVal1"];
                        if (actual != expected) throw new InvalidOperationException("Native description differs: " + type + "/" + input + "/" + actual + "/" + expected);
                        descriptionCount++;
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = cultureBefore;
            FightManager.Instance.TempVarsMap["Strength"] = strength; FightManager.Instance.TempVarsMap["Perceive"] = perceive;
            player.dynamicVariables.Clear(); foreach (var pair in savedPlayer) player.dynamicVariables[pair.Key] = pair.Value;
            enemy.dynamicVariables.Clear(); foreach (var pair in savedEnemy) enemy.dynamicVariables[pair.Key] = pair.Value;
            player.DamageFilter.Clear(); foreach (var pair in playerFilters) player.DamageFilter[pair.Key] = pair.Value;
            enemy.DamageFilter.Clear(); foreach (var pair in enemyFilters) enemy.DamageFilter[pair.Key] = pair.Value;
            File.WriteAllText(Path.Combine(Output, "native-number-golden.json"), new JObject { ["nativeAssemblies"] = JObject.FromObject(original.Document.NativeAssemblies), ["cases"] = golden }.ToString(Formatting.Indented));
        }
        Check(golden.Count >= 1900, "native numeric conversions damage defence and receiving values match");
        Check(descriptionCount == 1560, "native description strings match targets filters enemy-card redirection and cultures");
        details["numericCases"] = golden.Count; details["descriptionCases"] = descriptionCount;
        yield return Stable();
    }
    private void ActorValueCase()
    {
        var config=RoleTable.Instance.cardList.First();var executor=(ScriptExecutor)config.scriptExecutor;var savedSelf=executor.Self;
        var player=(StatusManager)FightPlayer.Instance.Status;var actor=EnemyManager.Instance.enemyList.First();var savedAttack=actor.Attack;var savedDefend=actor.Defend;
        var comparisons=0;
        try
        {
            foreach(var self in new IStatusManager[]{player,actor.Status})foreach(var value in new[]{-2,0,83,int.MaxValue})
            {
                actor.Attack=value;actor.Defend=-value;executor.Self=self;
                var state=BattleCaptureRuntime.Capture().Snapshot.Fork();var card=state.Entities.Values.Single(x=>x.Fields.TryGetValue("vars/InstanceID",out var id)&&id.AsText()==config.InstanceID);
                var args=new[]{StateValue.Reference(card.Id)};
                if(NativeScalarPrimitives.All["native.scalar.actor-attack"](state,args)!.AsText()!=executor.atk()||NativeScalarPrimitives.All["native.scalar.actor-defend"](state,args)!.AsText()!=executor.def())throw new InvalidOperationException("Native actor values differ.");
                comparisons+=2;
            }
            executor.Self=null;var empty=BattleCaptureRuntime.Capture().Snapshot.Fork();var emptyCard=empty.Entities.Values.Single(x=>x.Fields.TryGetValue("vars/InstanceID",out var id)&&id.AsText()==config.InstanceID);
            if(NativeScalarPrimitives.All["native.scalar.actor-attack"](empty,new[]{StateValue.Reference(emptyCard.Id)})!.AsText()!=executor.atk())throw new InvalidOperationException("Null attack differs.");comparisons++;
            var nativeFailed=false;try{executor.def();}catch(NullReferenceException){nativeFailed=true;}
            var coreFailed=false;try{NativeScalarPrimitives.All["native.scalar.actor-defend"](empty,new[]{StateValue.Reference(emptyCard.Id)});}catch(NativeRuleFaultException){coreFailed=true;}
            if(!nativeFailed||!coreFailed)throw new InvalidOperationException("Null defence semantics differ.");comparisons++;
        }
        finally{executor.Self=savedSelf;actor.Attack=savedAttack;actor.Defend=savedDefend;}
        Check(comparisons==18,"native actor attack defence and null-Self behavior match");details["actorValueCases"]=comparisons;
    }
}
