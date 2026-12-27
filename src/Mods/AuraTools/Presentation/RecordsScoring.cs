using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private sealed partial class RecordsBook
    {
        private sealed class ScoreSlice
        {
            internal readonly ContributionSummary Summary;
            internal readonly RecordFact[] Hits;
            internal readonly RecordFact? Peak;
            internal ScoreSlice(ContributionSummary summary,RecordFact[] hits)
            {
                Summary=summary;Hits=hits;
                Peak=hits.OrderByDescending(Loss).FirstOrDefault();
            }
        }
        private readonly Dictionary<int,ScoreSlice?> cachedScores=new();
        private readonly Dictionary<long,RecordFact> eventsBySequence=new();
        private readonly Dictionary<string,string> aliases=new(StringComparer.Ordinal);
        private readonly List<string> people=new();
        private readonly Dictionary<long,RecordFact> origins=new();
        private readonly Dictionary<string,int> indexes=new(StringComparer.Ordinal);
        private readonly Dictionary<(string,string),int> turns=new();
        private RecordFact[]? facts;
        private bool readFailed;
        private bool byRole;
        private int metric,rankPage,sourcePage,chartPage;
        private string subject="",career="";
        private static readonly string[] Metrics={"平均 DPT","总伤害","最强一击","最高回合伤害","生命伤害","破盾伤害"};
        private static string Average(double? value)=>value?.ToString("F1",CultureInfo.CurrentCulture)??"—";
        private static long Loss(RecordFact hit)=>(long)hit.HealthLost+hit.ShieldAbsorbed;
        private void Remember(string player,string name="")
        {
            if(player.Length==0||player=="Unattributed")return;
            if(!people.Contains(player))people.Add(player);
            if(!string.IsNullOrWhiteSpace(name)&&name!=player)aliases[player]=name;
        }
        private bool SelfBadge(string player,int index=-1)=>player==Self&&Who(player,index)!="本人";
        private string Who(string player,int index=-1)
        {
            if(player=="Unattributed"||player=="")return "归属未知";
            if(index>=0)
            {
                // Missing names in a battle use the local seat alias, never a later nickname.
                var name=Battles[index].Members.FirstOrDefault(m=>m.Player==player)?.Name;
                if(!string.IsNullOrWhiteSpace(name)&&name!=player)return name!;
            }
            else if(aliases.TryGetValue(player,out var nickname))return nickname;
            if(player==Self)return "本人";
            int seat=people.Where(p=>p!=Self).ToList().IndexOf(player);
            return seat<0?"队友":"队友 "+(seat+1);
        }
        private Dictionary<string,string>? knownCareers;
        private string OwnCareer(RecordInfo record)
        {
            if(owner.content==null||string.IsNullOrWhiteSpace(record.Role))return "";
            if(knownCareers==null)
            {
                var list=owner.content.ListContributions(new ContentQuery(scope,ContentKind.Career));
                knownCareers=list.IsSuccess?list.Value.Rows.Where(r=>r.IsAvailable&&r.NativeId!=null&&r.Name!="")
                    .GroupBy(r=>r.Name,StringComparer.Ordinal).Where(g=>g.Count()==1)
                    .ToDictionary(g=>g.Key,g=>g.Single().NativeId!,StringComparer.Ordinal):new Dictionary<string,string>();
            }
            return knownCareers.TryGetValue(record.Role,out string? role)?role:"";
        }
        private string RoleId(string player,int index)
        {
            var person=(index>=0?Battles[index].Members:Battles.SelectMany(b=>b.Members))
                .FirstOrDefault(m=>m.Player==player&&m.Career!="");
            return person?.Career??(player==Self&&item!=null?OwnCareer(item):"");
        }
        private string CareerName(string player,string role)
        {
            if(Resolve(ContentKind.Career,role) is {} row&&row.Name!=role&&!string.IsNullOrWhiteSpace(row.Name))return row.Name;
            return player==Self?SafeText(item?.Role,"角色未记录"):"角色未记录";
        }
        private void Art(string path,string identity,ResourceUse use,int width,int height)
        {
            if(string.IsNullOrEmpty(identity)){ui.Image(path,"TitleCrest");return;}
            var key=use+"/"+identity;
            portraits[key]=new CharacterAppearance(identity,use,original:true);
            ui.Portrait(path,key,width,height);
        }
        private void Avatar(string path,string role)
        {
            ui.Image(path+"/Avatar","Circle");ui.Image(path+"/Avatar/Mask","Circle");
            Art(path+"/Avatar/Mask/Face",role,ResourceUse.Avatar,72,72);
        }
        private void Icon(string path,ContentSnapshot? source)
        {
            if(source!=null&&source.Effective.TryGetValue("Icon",out var icon)&&!string.IsNullOrWhiteSpace(icon))
                ui.Resource(path,icon);
            else ui.Image(path,"TitleCrest");
        }
        private ContentSnapshot? Source(RecordFact hit)
        {
            string key=Origin(hit).Source;
            return Resolve(ContentKind.Card,key)??Resolve(ContentKind.Relic,key)??Resolve(ContentKind.Buff,key);
        }
        private string SourceLabel(RecordFact hit)
        {
            var data=Source(hit);
            return data!=null&&data.Name!=data.NativeId?SafeText(data.Name,"其他伤害"):
                Origin(hit).CompanionId!=null?"伙伴出手":"其他伤害";
        }
        private string Enemy(int index)
        {
            var battle=Battles[index];
            var foe=Resolve(ContentKind.Enemy,battle.Enemy);
            if(foe!=null&&foe.Name!=battle.Enemy&&!string.IsNullOrWhiteSpace(foe.Name))return foe.Name;
            var target=facts?.FirstOrDefault(f=>f.BattleId==battle.Id&&f.Before?.Team==CombatTeam.Enemies)?.Before;
            return target!=null&&target.Name!=target.Id&&!string.IsNullOrWhiteSpace(target.Name)?target.Name:"战斗 "+(index+1);
        }
        private void LoadFacts()
        {
            if(facts!=null)return;
            var rows=new List<RecordFact>();readFailed=false;
            long cursor=0;
            while(cursor<item!.LastSequence)
            {
                var slice=owner.records.QueryRecords(id,cursor,512);
                if(!slice.IsSuccess||slice.Value.Count==0||slice.Value.Last().Sequence<=cursor){readFailed=true;break;}
                rows.AddRange(slice.Value.Where(f=>f.Sequence<=item.LastSequence));
                cursor=slice.Value.Last().Sequence;
            }
            facts=rows.ToArray();origins.Clear();turns.Clear();indexes.Clear();
            foreach(var fact in facts)eventsBySequence[fact.Sequence]=fact;
            for(int i=0;i<Battles.Count;i++)indexes[Battles[i].Id]=i;
            foreach(var group in facts.Where(f=>f.Kind==RecordEventKind.AttributionResolved&&f.AttributionSourceSequence.HasValue)
                .GroupBy(f=>f.AttributionSourceSequence!.Value).Where(g=>g.Count()==1))origins.Add(group.Key,group.Single());
            foreach(var group in facts.Where(f=>f.Kind==RecordEventKind.RoundOpened&&f.RoundId!=null).GroupBy(f=>f.BattleId))
            {
                int number=0;
                foreach(var start in group)
                {
                    if(turns.TryAdd((start.BattleId,start.RoundId!),number+1))number++;
                    foreach(string player in start.Party)Remember(player);
                }
            }
        }
        private RecordFact Origin(RecordFact f)=>origins.TryGetValue(f.Sequence,out var row)?row:f;
        private int BattleOf(RecordFact f)=>indexes.TryGetValue(f.BattleId,out var index)?index:-1;
        private int Turn(RecordFact f)=>turns.TryGetValue((f.BattleId,Origin(f).RoundId??""),out var n)?n:0;
        private string Position(RecordFact f)=>(BattleOf(f)<0?"":$"第 {BattleOf(f)+1} 战　")+
            (Turn(f)>0?$"第 {Turn(f)} 回合":Origin(f).Opening?"开场":"回合未记录");
        private ScoreSlice? ScoresAt(int index)
        {
            if(cachedScores.TryGetValue(index,out var cached))return cached;
            if(readFailed||item!.LastSequence<1)return null;
            var read=owner.Scores(id,new ContributionRange(index<0?null:Battles[index].Id,throughSequence:item.LastSequence));
            if(read.IsSuccess)
            {
                var keys=read.Value.Team.Sequences.Union(read.Value.Opening.Sequences);
                var hits=new List<RecordFact>();
                foreach(long key in keys)
                {
                    if(!eventsBySequence.TryGetValue(key,out var row))return cachedScores[index]=null;
                    if(Loss(row)>0)hits.Add(row);
                }
                return cachedScores[index]=new ScoreSlice(read.Value,hits.OrderBy(f=>f.Sequence).ToArray());
            }
            return cachedScores[index]=null;
        }
        private sealed class Standing
        {
            internal string Player="",Role="";
            internal bool Unknown;
            internal long Life,Shield,BestRound;
            internal long Total=>Life+Shield;
            internal RecordFact[] Hits=Array.Empty<RecordFact>();
            internal RecordFact? Peak;
            internal long Value(int sort)=>sort switch{2=>Peak==null?0:Loss(Peak),3=>BestRound,4=>Life,5=>Shield,_=>Total};
        }
        private Standing[] Rank(ContributionSummary score,RecordFact[] hits)
        {
            // Core supplies adjudicated player sequences. Opening hits only compete for the peak.
            var rows=new List<Standing>();
            var ids=score.Rows.Select(r=>r.Id).Concat(hits.Select(f=>Origin(f).OwnerId??"Unattributed")).Distinct();
            foreach(string player in ids.Where(p=>p!=""&&p!="Unattributed"))
            {
                Remember(player);
                var playerRow=score.Rows.FirstOrDefault(r=>r.Id==player);
                var credited=new HashSet<long>(playerRow?.Sequences??Array.Empty<long>());
                var mine=hits.Where(f=>credited.Contains(f.Sequence)||Origin(f).Opening&&(Origin(f).OwnerId??"Unattributed")==player).ToArray();
                var keys=byRole&&fight<0?Battles.SelectMany(b=>b.Members).Where(m=>m.Player==player).Select(m=>m.Career)
                    .Concat(mine.Select(f=>RoleId(player,BattleOf(f)))).Distinct().DefaultIfEmpty("").ToArray():new[]{RoleId(player,fight)};
                foreach(string role in keys)
                {
                    var inRole=keys.Length==1?mine:mine.Where(f=>RoleId(player,BattleOf(f))==role).ToArray();
                    var actual=inRole.Where(f=>credited.Contains(f.Sequence)).ToArray();
                    rows.Add(new Standing{Player=player,Role=role,Hits=actual,
                        Life=keys.Length==1&&playerRow!=null?playerRow.HealthLost:actual.Sum(f=>(long)f.HealthLost),
                        Shield=keys.Length==1&&playerRow!=null?playerRow.ShieldAbsorbed:actual.Sum(f=>(long)f.ShieldAbsorbed),
                        BestRound=actual.GroupBy(f=>(f.BattleId,Origin(f).RoundId)).Select(g=>g.Sum(Loss)).DefaultIfEmpty().Max(),
                        Unknown=actual.Length==0&&Damage(score.Unattributed)>0,
                        Peak=inRole.OrderByDescending(Loss).FirstOrDefault()});
                }
            }
            return rows.OrderByDescending(r=>r.Value(metric)).ThenBy(r=>people.IndexOf(r.Player)).ToArray();
        }
    }
}
