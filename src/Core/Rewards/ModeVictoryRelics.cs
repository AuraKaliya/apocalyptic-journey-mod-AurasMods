using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Rewards;
using Witch.UI.Window;

namespace Aura.Core.Rewards
{
    internal sealed partial class NativeRewardSurface
    {
        private sealed class ModeDraw
        {
            internal readonly string Provider,Row;internal readonly List<Dictionary<string,string>> Pool;
            internal HashSet<int>? OriginalChildren;internal bool RelicObserved;
            internal ModeDraw(string provider,string row,List<Dictionary<string,string>> pool){Provider=provider;Row=row;Pool=pool;}
        }
        internal NativeModes.BattlePolicy? VictoryMode;
        private bool modeRewardAttempted;
        private ModeDraw? modeDraw;
        private List<Dictionary<string,string>> EligibleRelics(RoleTable owner,ModeRelicReward rule)
        {
            var game=Singleton<GameConfigManager>.Instance;var profile=Singleton<GameRuntimeData>.Instance;
            if(game==null||profile==null)return new List<Dictionary<string,string>>();
            var all=game.GetTable(DataType.Relic).Getlines();
            var excluded=new HashSet<string>(rule.ExcludedDefinitions,StringComparer.Ordinal);
            var invalidExamples=new List<string>();int invalid=0;
            bool Shown(Dictionary<string,string> row)
            {
                if(row==null||!row.TryGetValue("Id",out var id)||string.IsNullOrEmpty(id)||id.StartsWith("*",StringComparison.Ordinal)||
                    id.Contains("_*")||excluded.Contains(id))return false;
                row.TryGetValue("Rarity",out var raw);
                if(raw=="7")return false;
                // RandomPool.DrawByRarity indexes its integer weights by the original string key.
                if(raw==null||raw.Length!=1||raw[0]<'1'||raw[0]>'4')
                {
                    invalid++;
                    if(invalidExamples.Count<6)invalidExamples.Add(id);
                    return false;
                }
                return !rule.ExcludedRarities.Contains(raw[0]-'0');
            }
            var present=all.Where(Shown).ToList();
            if(invalid>0)Diag.For(world.Log, "mode.victory-relic-skipped")?.Write(
                ("reason", "unknown-native-rarity"), ("rows", invalid), ("examples", string.Join(",",invalidExamples)));
            var fresh=game.CardPackCheck(present.Where(r=>!owner.relicGets.ContainsKey(r["Id"])&&!profile.IsLocked(r["Id"])).ToList());
            return fresh.Count>0||owner.relicGets.Count<all.Count?fresh:present;
        }
        internal void ApplyModeVictory()
        {
            var mode=VictoryMode;var rule=mode?.Plan.BattleRules?.VictoryRelics;
            if(mode==null||rule==null||modeRewardAttempted||Ledger.Ready||Ledger.Closing||Ledger.Origin!=RewardOrigin.Victory||
                !mode.IsCurrent(Ledger.Adventure)||mode.Receiver!=receiver.Id||!ReferenceEquals(receiver,RoleTable.Instance)||!Ledger.Scope.Owner.Id.Equals(receiver.Id,StringComparison.Ordinal)||
                window==null||window.itemList==null||!ReferenceEquals(Witch.UI.UIManager.Instance?.GetUI<BattleRewardsUI>("BattleRewardsUI"),window))return;
            modeRewardAttempted=true;
            var candidates=EligibleRelics(receiver,rule);
            if(candidates.Count==0)
            {
                Diag.For(world.Log, "mode.victory-relic-unavailable")?.Write(
                    ("mode", mode.Plan.ModeId), ("scope", Ledger.Scope.InstanceId), ("reason", "empty-native-pool"));return;
            }
            for(int i=0;i<rule.Count&&!Ledger.Closing;i++)
            {
                string row=mode.Plan.Provider+"/ModeVictory/"+mode.Plan.Spec.LocalId+"/"+i;
                var draw=new ModeDraw(mode.Plan.Provider,row,candidates);
                modeDraw=draw;
                try
                {
                    // The native method draws from the current map die and creates the physical button and pending relic entry, including its standard empty-draw fallback.
                    window.RandomSetRelic(candidates);
                    Diag.For(world.Log, "mode.victory-relic")?.Write(
                        ("mode", mode.Plan.ModeId), ("scope", Ledger.Scope.InstanceId), ("receiver", receiver.Id),
                        ("entry", row), ("pool", candidates.Count), ("original", draw.RelicObserved));
                }
                catch(Exception e){Diag.For(world.Log, "mode.victory-relic-unavailable")?.Write(
                    ("mode", mode.Plan.ModeId), ("scope", Ledger.Scope.InstanceId), ("reason", e.GetBaseException()));break;}
                finally{modeDraw=null;}
            }
        }
        private void MarkModeDraw(RewardEntryKind kind,object? source,HashSet<int> original)
        {
            if(kind==RewardEntryKind.Relic&&modeDraw!=null&&modeDraw.OriginalChildren==null&&ReferenceEquals(source,modeDraw.Pool))
                modeDraw.OriginalChildren=original;
        }
        private RewardRow SourceRow(RewardEntryKind kind,int amount,DataConfig? relic,HashSet<int> before)
        {
            if(kind==RewardEntryKind.CardChoice&&requestedChoice!=null&&ReferenceEquals(requestedChoice.Before,before))return requestedChoice.Row;
            if(expeditionRow is var generated&&generated.HasValue&&generated.Value.Original.SetEquals(before)&&
                (generated.Value.Kind==kind||generated.Value.Kind==RewardEntryKind.Relic&&kind==RewardEntryKind.CardChoice))
                return new RewardRow(generated.Value.Id,generated.Value.Owner,new RewardEntrySpec(kind,amount,relic?.data["Id"]));
            if(kind==RewardEntryKind.Relic&&relic!=null&&modeDraw!=null&&ReferenceEquals(before,modeDraw.OriginalChildren))
            {
                modeDraw.RelicObserved=true;
                return new RewardRow(modeDraw.Row,modeDraw.Provider,new RewardEntrySpec(kind,amount,relic.data["Id"]));
            }
            return new RewardRow("Game/"+(++sequence),"Game",new RewardEntrySpec(kind,amount,relic?.data["Id"]));
        }
    }
}
