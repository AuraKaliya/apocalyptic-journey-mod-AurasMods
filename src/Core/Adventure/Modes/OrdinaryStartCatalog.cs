using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Content.Catalog;

namespace Aura.Core.Adventure.Modes
{
    internal static class OrdinaryStartCatalog
    {
        private static readonly string[] Derived={"衍生牌","衍生卡","衍生卡牌","Derived","Derived Card","Generated Card","Token Card"};
        internal static IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> Read(bool personal)
        {
            var game=Singleton<GameConfigManager>.Instance;
            var profile=Singleton<GameRuntimeData>.Instance;
            if(game==null||personal&&profile==null)throw new InvalidOperationException("原生开局目录尚未就绪。");
            if(personal&&(profile!.UseCardPack==null||profile.UnLockDataConfigs==null))
                throw new InvalidOperationException("本人解锁和卡包信息尚未就绪。");
            var packs=personal?GameContentBoundary.EffectivePacks(profile!):null;
            var jobs=game.GetTable(DataType.Career).Getlines();
            if(jobs.Count==0)throw new InvalidOperationException("角色目录尚未载入。");
            var skills=new HashSet<string>(jobs.SelectMany(row=>row.Where(p=>p.Key.StartsWith("Skill",StringComparison.Ordinal)&&
                int.TryParse(p.Key.Substring(5),out _)).SelectMany(p=>(p.Value??"").Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries)))
                .Select(s=>s.Trim().Replace("*","")),StringComparer.Ordinal);
            var result=new Dictionary<StartSlot,IReadOnlyList<OpeningCandidate>>();
            foreach(var slot in new[]{StartSlot.Career,StartSlot.Familiar,StartSlot.Deck,StartSlot.Relics})
            {
                DataType type=slot==StartSlot.Career?DataType.Career:slot==StartSlot.Familiar?DataType.Partner:slot==StartSlot.Deck?DataType.Card:DataType.Relic;
                var table=game.GetTable(type).Getlines();
                IEnumerable<Dictionary<string,string>> rows=table.Where(r=>r.TryGetValue("Id",out var id)&&!string.IsNullOrWhiteSpace(id)&&
                    id.Length<=180&&!id.Any(char.IsControl)&&!id.Contains("*")&&(!personal||!profile!.IsLocked(id)));
                if(slot==StartSlot.Career&&personal&&profile!.playCount==0)rows=rows.Take(1);
                if(slot==StartSlot.Familiar)rows=rows.Where(r=>r.TryGetValue("Bless",out var bless)&&game.DataConfigCache.ContainsKey(bless));
                if(slot==StartSlot.Deck)rows=rows.Where(r=>!skills.Contains(r["Id"])&&!r.Any(p=>(p.Key=="Type"||p.Key.StartsWith("Type_",StringComparison.Ordinal))&&
                    Derived.Contains(p.Value?.Trim(),StringComparer.OrdinalIgnoreCase)));
                if(personal&&(slot==StartSlot.Deck||slot==StartSlot.Relics))rows=rows.Where(r=>packs!.Contains(game.GetPackBelong(r)));
                result[slot]=rows.GroupBy(r=>r["Id"],StringComparer.Ordinal).Select(g=>{
                    var row=g.First();string name=row.Localize("Name");
                    return new OpeningCandidate(g.Key,string.IsNullOrWhiteSpace(name)?g.Key:name,0);
                }).OrderBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            }
            return result;
        }
    }
}
