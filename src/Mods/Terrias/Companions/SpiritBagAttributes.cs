using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private static readonly string[] OriginNames={"魔力","精神","幸运","感知"};
        private static readonly string[] BattleNames={"生命","攻击","护甲","意图能量","速度"};
        private static int[] Origins(CompanionLoadout value)
        {
            var o=value.Growth!.Origins;
            return new[]{o.Magic,o.Spirit,o.Luck,o.Perception};
        }
        private static string Signed(int value)=>value.ToString("+0;-0;+0");
        private static string Amount(EquipmentStatRoll stat)=>Signed(stat.Amount)+(stat.Stat=="extraordinary"?" 层":"");
        private static string StatName(string key)=>key switch
        {
            "armor"=>"护甲","attack"=>"攻击","all"=>"全本源",_=>SpiritArtifactWishes.StatName(key)
        };
        private static IEnumerable<EquipmentStatRoll> Fixed(CompanionRule? rule,int level)
        {
            if(rule==null)yield break;
            var a=rule.Attributes;
            if(a.Health!=0)yield return new EquipmentStatRoll("life",a.Health*level);
            if(a.Attack!=0)yield return new EquipmentStatRoll("attack",a.Attack*level);
            if(a.Defense!=0)yield return new EquipmentStatRoll("armor",a.Defense*level);
        }

        private void Attributes(CompanionLoadout current,CompanionLoadout basis)
        {
            var values=EquipmentBook.Compare(basis,current).ToArray();
            var now=Origins(current);var plain=Origins(basis);
            string Sum(int i)=>plain[i]+"  "+Signed(now[i]-plain[i])+"  =  "+now[i];
            for(int i=0;i<5;i++)
            {
                int index=i,gain=values[i].After-values[i].Before;
                var key="Stat"+i;
                string path=head+key;
                Choose(path,i==stat);
                panel.Image(path+"/Icon","Glyph"+i);
                panel.Text(path+"/Name",BattleNames[i]);
                panel.Text(path+"/Value",values[i].After.ToString(),Tones[i]);
                panel.Text(path+"/Gain",gain==0?"装备 —":"装备 "+Signed(gain),gain==0?Muted:Green);
                Button(path,key,BattleNames[i]+"来源",()=>{
                    if(stat==index)Back();
                    else{stat=index;returnPath=path;}
                });
            }
            panel.Visible(body+"Origins",stat<0);
            panel.Visible(body+"Details",stat>=0);
            // The four conversion rows follow this deployment's published growth plan.
            int[] related=stat switch {0=>new[]{1,2},1=>new[]{0,2,3},2=>new[]{1,2,3},3=>new[]{0,3},_=>Array.Empty<int>()};
            int y=stat<0?444:related.Length==0?180:309;
            if(stat<0)
            {
                var graph=body+"Origins/";
                panel.Radar(graph+"Chart",now,plain);
                for(int i=0;i<4;i++)
                {
                    panel.Text(graph+"Axis"+i,OriginNames[i]+"  "+now[i]);
                    panel.Text(graph+"Value"+i+"/Key",OriginNames[i]);
                    panel.Text(graph+"Value"+i+"/Sum",Sum(i));
                }
            }
            else
            {
                var box=body+"Details/";
                panel.Text(box+"Heading/Title",BattleNames[stat]+"来源");
                panel.Text(box+"Equation/Value0",values[stat].Before.ToString());
                panel.Text(box+"Equation/Value1",(values[stat].After-values[stat].Before).ToString());
                panel.Text(box+"Equation/Value2",values[stat].After.ToString());
                panel.Visible(box+"Related",related.Length!=0);
                for(int i=0;i<3;i++)
                {
                    panel.Visible(box+"Origin"+i,i<related.Length);
                    if(i>=related.Length)continue;
                    panel.Text(box+"Origin"+i+"/Title",OriginNames[related[i]]);
                    panel.Text(box+"Origin"+i+"/Sum",Sum(related[i]));
                }
            }
            var sources=body+"Sources";
            panel.Rect(sources,y:y);
            panel.Text(sources+"/Heading/Note",stat<0?"含已生效的数值加成":stat==4?"个体速度与装备加成相加":"本源按种族规则折算");
            int rows=0;
            bool Related(string key)=>stat<0||key==new[]{"life","attack","armor","max-magic","speed"}[stat]||
                related.Length>0&&(key=="all"||related.Any(i=>OriginNames[i]==StatName(key)));
            void Row(string title,CompanionEquipment? item,IEnumerable<EquipmentStatRoll> stats)
            {
                string note=string.Join("　",stats.Where(s=>Related(s.Stat)).GroupBy(s=>s.Stat)
                    .Select(g=>StatName(g.Key)+" "+Amount(new EquipmentStatRoll(g.Key,g.Sum(r=>r.Amount)))));
                if(note.Length==0)return;
                string path=sources+"/Item"+rows;
                if(rows>=7)panel.Repeat(path,sources+"/Item0",0,50+83*rows);
                panel.Visible(path,true);
                if(item==null)panel.Image(path+"/Art","Glyph7");else Art(path+"/Art",item);
                panel.Text(path+"/Name",title);panel.Text(path+"/Values",note);
                rows++;
            }
            foreach(var item in current.WornInstances)
                Row(ItemName(item),item,item.Stats.Concat(Fixed(Rule(item),item.Level)));
            foreach(var id in current.ActiveSets)
                if(rules!.TryGetValue(id,out var set))Row(set.Name,null,Fixed(set,1));
            foreach(var set in wishes.Table.Definition.Battle!.Sets)
            {
                if(current.WornInstances.Count(i=>wishes.Piece(i.Rule)?.Set==set.Set)<set.Pieces)continue;
                string key=set.Attribute switch
                {
                    EquipmentAttribute.AllOrigins=>"all",EquipmentAttribute.OriginMagic=>"magic",EquipmentAttribute.Health=>"life",
                    EquipmentAttribute.Armor=>"armor",EquipmentAttribute.Initiative=>"speed",EquipmentAttribute.IntentEnergy=>"max-magic",_=>""
                };
                if(key.Length>0)Row(wishes.SetName(set.Set)+" · "+set.Pieces+" 件",null,new[]{new EquipmentStatRoll(key,set.Amount)});
            }
            panel.Visible(sources+"/Empty",rows==0);
            panel.Text(sources+"/Empty",current.Equipment.Count==0?"这只精灵尚未穿戴装备。":"当前装备没有提供相关加成。");
            for(int i=rows;i<7;i++)panel.Visible(sources+"/Item"+i,false);
            Scroll("查看装备来源",y,y+50+83*Math.Max(1,rows),"stat"+stat);
        }
    }
}
