using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Content.Catalog;

namespace Aura.Core.Adventure.Modes
{
    internal static class OrdinaryStartCatalog
    {
        // A lobby peer freezes their own entitlement-filtered roster. The host may verify
        // IDs in that packet, never export its hidden rows as a selectable player catalog.
        internal static bool PeerChoiceExists(StartSlot slot,string id)
        {
            if(slot is not (StartSlot.Career or StartSlot.Familiar)||string.IsNullOrWhiteSpace(id)||
                id.Length>180||id.Contains("*")||id.Any(char.IsControl))return false;
            var game=GameConfigManager.Instance;
            var type=slot==StartSlot.Career?DataType.Career:DataType.Partner;
            var row=game?.GetTable(type)?.GetOneById(id);
            if(game==null||row==null||row.GetValueOrDefault("Id")!=id||
                !game.DataConfigCache.TryGetValue(id,out var entry)||entry.Type!=type||entry.isCompiling||
                row.GetValueOrDefault("PackBelong")?.Trim()==Workshop.WorkFormat.HistoryPack)return false;
            return slot==StartSlot.Career||row.TryGetValue("Bless",out var bless)&&
                game.DataConfigCache.TryGetValue(bless,out var blessing)&&blessing.Type==DataType.Bless;
        }
        private static readonly string[] Derived={"衍生牌","衍生卡","衍生卡牌","Derived","Derived Card","Generated Card","Token Card"};
        // NormalMapManager, game build 25641160. NormalGame adds attribute bonuses later.
        internal static readonly IReadOnlyList<string> BaseDeck=Array.AsReadOnly(new[]{
            "card_1","card_2","card_1","card_2","card_1","card_2","card_2","burningcard_1","card_4","card_3","burningcard_2"
        });

        internal static HashSet<string> CareerSkills(IEnumerable<Dictionary<string,string>> jobs)=>
            new(jobs.SelectMany(row=>row.Where(p=>p.Key.StartsWith("Skill",StringComparison.OrdinalIgnoreCase)&&
                p.Key.Length>5&&p.Key.Skip(5).All(char.IsDigit)).SelectMany(p=>(p.Value??"").Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries)))
                .Select(HostContentAccess.SkillId),StringComparer.OrdinalIgnoreCase);

        internal static bool EligibleCard(Dictionary<string,string> row,HashSet<string> skills)=>
            !skills.Contains(row["Id"])&&!row.Any(p=>(p.Key=="Type"||p.Key.StartsWith("Type_",StringComparison.Ordinal))&&
                Derived.Contains(p.Value?.Trim(),StringComparer.OrdinalIgnoreCase));

        internal static IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> Read(bool personal,
            Func<DataType,string,string>? provider=null)
        {
            var game=Singleton<GameConfigManager>.Instance;
            var profile=Singleton<GameRuntimeData>.Instance;
            if(game==null||personal&&profile==null)throw new InvalidOperationException("原生开局目录尚未就绪。");
            if(personal&&(profile!.UnLockDataConfigs==null))
                throw new InvalidOperationException("本人解锁信息尚未就绪。");
            var jobs=game.AllowedRows(DataType.Career);
            if(jobs.Count==0)throw new InvalidOperationException("角色目录尚未载入。");
            var skills=CareerSkills(jobs);
            var presentation=provider==null?null:new CandidateText(game,provider);
            var cache=game.DataConfigCache;
            var result=new Dictionary<StartSlot,IReadOnlyList<OpeningCandidate>>();
            foreach(var slot in new[]{StartSlot.Career,StartSlot.Familiar,StartSlot.Deck,StartSlot.Relics})
            {
                DataType type=slot==StartSlot.Career?DataType.Career:slot==StartSlot.Familiar?DataType.Partner:slot==StartSlot.Deck?DataType.Card:DataType.Relic;
                var table=game.AllowedRows(type);
                IEnumerable<Dictionary<string,string>> rows=table.Where(r=>r.TryGetValue("Id",out var id)&&!string.IsNullOrWhiteSpace(id)&&
                    cache.TryGetValue(id,out var entry)&&entry.Type==type&&
                    (!r.TryGetValue("PackBelong",out var pack)||pack?.Trim()!=Workshop.WorkFormat.HistoryPack)&&
                    id.Length<=180&&!id.Any(char.IsControl)&&!id.Contains("*")&&(!personal||slot is StartSlot.Deck or StartSlot.Relics||!profile!.IsLocked(id)));
                if(slot==StartSlot.Career&&personal&&profile!.playCount==0)rows=rows.Take(1);
                if(slot==StartSlot.Familiar)rows=rows.Where(r=>r.TryGetValue("Bless",out var bless)&&cache.ContainsKey(bless));
                if(slot==StartSlot.Deck)rows=rows.Where(r=>EligibleCard(r,skills));
                result[slot]=rows.GroupBy(r=>r["Id"],StringComparer.Ordinal).Select(g=>{
                    var row=g.First();
                    if(presentation!=null)return presentation.Describe(type,row);
                    string name=row.Localize("Name");
                    return new OpeningCandidate(g.Key,string.IsNullOrWhiteSpace(name)?g.Key:name,0);
                }).OrderBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            }
            return result;
        }

        private static readonly Regex Decoration=new(@"</?[A-Za-z][^<>]*>");
        private static readonly Regex Placeholder=new(@"\{([^{}]*)\}");
        private static string Plain(string text)=>Decoration.Replace(text.Replace("<br>","\n").Replace("<br/>","\n"),"").Trim();
        internal static string Description(string text,IDictionary<string,string>? values,Func<string,string?> reference,
            IDictionary<string,string>? preview=null)
        {
            if(text.Contains("{"))
            {
                text=GameContentBoundary.FormatKeywordDescription(text,values,preview);
                text=Placeholder.Replace(text,match=>reference(match.Groups[1].Value)??"?");
            }
            return Plain(text);
        }

        // Build metadata only for the editor. Never create a card, invoke its script or evaluate a live expression.
        internal sealed class CandidateText
        {
            private readonly GameConfigManager game;
            private readonly Func<DataType,string,string> provider;
            private readonly GameConfigData? keywords;
            private readonly Dictionary<string,string> tags=new(StringComparer.Ordinal);
            private readonly Dictionary<string,string> glossary=new(StringComparer.Ordinal);
            private string Explain(string id)
            {
                if(glossary.TryGetValue(id,out var value))return value;
                var row=keywords?.GetOneById(id)??keywords?.GetOneById("keyword_"+id);
                string term=Tag(id),text=Field(row,"Description");
                var byName=Singleton<TempDataManager>.Instance?.keyWordsDic;
                if(text.Length==0&&byName!=null)
                {
                    byName.TryGetValue(Globals.Language??"Default",out var language);
                    byName.TryGetValue("Default",out var fallback);
                    text=language?.GetValueOrDefault(term)??fallback?.GetValueOrDefault(id)??"";
                }
                string body=Description(text,null,Reference);
                return glossary[id]=string.IsNullOrWhiteSpace(body)||body==term?term:term+"　"+body;
            }
            internal CandidateText(GameConfigManager game,Func<DataType,string,string> provider)
            {
                this.game=game;this.provider=provider;
                keywords=game.GetTable(DataType.KeyWords);
            }
            private static string Field(Dictionary<string,string>? row,string key)
            {
                if(row==null)return "";
                string? text=Globals.Language==null?null:row.Localize(key);
                return (!string.IsNullOrWhiteSpace(text)?text:row.GetValueOrDefault(key)??"").Trim();
            }
            private string? Reference(string id)
            {
                if(!HostContentAccess.Allows(game.Dlc,id))return null;
                var row=game.GetOneById(id);
                var name=Field(row,"Name");
                if(name.Length==0)name=Field(row,"Keywords");
                return name.Length==0?null:name;
            }
            internal string Tag(string id)
            {
                if(!tags.TryGetValue(id,out var name))tags[id]=name=Plain(id.Localize("Glossary"));
                return name;
            }
            internal OpeningCandidate Describe(DataType type,Dictionary<string,string> row)
            {
                string id=row["Id"],name=Plain(Field(row,"Name"));
                if(name.Length==0)name="未命名";
                string source=provider(type,id);
                if(type==DataType.Bless)
                {
                    int.TryParse(row.GetValueOrDefault("Rarity"),out int rank);
                    return new OpeningCandidate(id,name,rank,Description(Field(row,"Description"),null,Reference),"","",source,"","","",rank);
                }
                if(type is not (DataType.Card or DataType.Relic))
                    return new OpeningCandidate(id,name,0,"","","",source,"","","",0);
                string pack=game.GetPackBelong(row);
                var packName=Plain(Field(game.AllowedRow(DataType.CardPack,pack),"Name"));
                var text=type==DataType.Card?Field(keywords?.GetOneById("CardKeyword_"+id),"Description"):"";
                if(text.Length==0)text=Field(row,"Description");
                IDictionary<string,string>? vars=null;
                if(game.DataConfigCache.TryGetValue(id,out var cached)&&!cached.isCompiling)vars=cached.Vars;
                var preview=type==DataType.Card?GameContentBoundary.PreviewValues(game,id,row.GetValueOrDefault("InitScript")):null;
                string description=Description(text,vars,Reference,preview);
                string category=Plain(Field(row,"Type"));
                var labels=(row.GetValueOrDefault("Tag")??"").Split(new[]{',',';','|','，','；'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(s=>s.Trim()).Where(s=>s.Length>0).Distinct(StringComparer.Ordinal).ToArray();
                var summary=Summary(row,Globals.Language);
                string other="";
                if(type==DataType.Card&&!string.IsNullOrWhiteSpace(row.GetValueOrDefault("BackIcon")))
                    other=string.Join("\n",new[]{Plain(Field(row,"BackName")),Description(Field(row,"BackDescription"),vars,Reference,preview)}
                        .Where(value=>value.Length>0));
                int.TryParse(row.GetValueOrDefault("Rarity"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int rarity);
                string cost=type==DataType.Card?(row.GetValueOrDefault("Expend")??"").Trim():"";
                var tokens=Placeholder.Matches(Field(row,"Description")).Cast<Match>().Select(m=>m.Groups[1].Value)
                    .Where(key=>!int.TryParse(key,out _)).Distinct().Select(Reference).Where(v=>!string.IsNullOrWhiteSpace(v));
                return new OpeningCandidate(id,name,0,description,pack,packName,source,category,string.Join(" ",labels.Select(Tag)),cost,rarity,
                    Description(summary,vars,Reference),string.Join("\n",labels.Select(Explain)),other,
                    labels.Contains("Curse")||row.GetValueOrDefault("Type")=="诅咒",string.Join("\n",tokens.Concat(labels.Select(Tag))));
            }
        }
        // A summary is optional and specific to its language. Never replace the full
        // description with another language or copy the summary into gameplay data.
        internal static string Summary(Dictionary<string,string> row,string? language)
        {
            var key=language is null or "" or "zh-CN" or "zh-Hans"?"Summary":"Summary_"+language;
            return row.GetValueOrDefault(key)??"";
        }
    }
}
