using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using static Terrias.Presentation.BookActions;

namespace Terrias.Presentation;

internal sealed partial class WitchArchive
{
    private sealed class Pages:ArchivePages
    {
        private readonly WitchArchive book;
        private readonly IArchiveNavigation nav;
        internal Pages(WitchArchive book,IArchiveNavigation nav){this.book=book;this.nav=nav;}
        public override void Bind(ArchiveSpread page)
        {
            if(page.Details==null||page.Selected==null)return;
            var id=page.Details.Fields["Career"];
            page.Tool("关联内容",()=>Related(id,page.Selected.Name));
        }
        private void Related(string id,string title)
        {
            var rules=id switch {
                "Terrias_loneer_loneer"=>("morning_star_overture",new[]{"star_stone_pouch","miracle_clock","starlight","star_blessing","star_score","resonance","star_stage"}),
                "Terrias_wuna_wuna"=>("solar_ember_crown_canopy",new[]{"solar_radiance","solar_coefficient","gathered_flame","body_burn","ember","ember_cloak","solar_crown","solar_crown_tier","scorching_canopy"}),
                "Terrias_columbina_columbina"=>("moon_homecoming",new[]{"gravity_ripple","gravity_value","moon_domain","frostmoon_marrow","constellation","moonlight"}),
                "Terrias_olimya_olimya"=>("false_gold_dream",new[]{"false_gold","debt_due_1","debt_due_2","debt_due_3","golden_potential_zero","golden_potential_k","golden_potential_m","golden_potential_b","olimya_goldenized"}),
                _=>("",Array.Empty<string>())};
            string pack="Terrias_terrias_cardpack_"+rules.Item1;
            var text=new ArchiveText(book.catalog,book.runtime);
            var job=Read(book.catalog.ResolveNative(ContentKind.Career,id,book.runtime));
            var list=new List<(string Kind,ContentSnapshot Row)>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            void Add(string label,ContentKind kind,string key)
            {
                key=key.TrimStart('*');
                if(key.Length==0||!seen.Add(kind+"/"+key))return;
                var read=book.catalog.ResolveNative(kind,key,book.runtime);
                if(read.IsSuccess)list.Add((label,read.Value));
            }
            foreach(string key in new[]{"Skill1","Skill2"})Add("技能",ContentKind.Card,Field(job,key));
            if(rules.Item1.Length!=0)Add("卡包",ContentKind.CardPack,pack);
            foreach(var key in rules.Item2)Add("状态",ContentKind.Buff,"Terrias_terrias_"+key);
            foreach(string key in new[]{"Action1","Action2","Passive1","Passive2"})
                foreach(Match match in Regex.Matches(job.Localize(key)??"",@"\{([*\w.-]+)\}"))
                    Add("状态",ContentKind.Buff,match.Groups[1].Value);
            var cards=book.catalog.GetCardTable(new ContentQuery(book.runtime,ContentKind.Card,pack:pack));
            if(cards.IsSuccess&&rules.Item1.Length!=0)
                foreach(var card in cards.Value.Rows.Where(c=>Field(c,"PackBelong").TrimStart('*')==pack).OrderBy(c=>c.Name))
                    list.Add(("卡牌",card));
            int index=0,page=0;
            nav.Sheet(()=>{
                var s=new ArchiveSheet(title+" · 关联内容","资料详情");
                if(!cards.IsSuccess)s.Left.Text(cards.Error.Message);
                BookActions.Pages(s.Left,list,ref page,n=>{page=n;nav.Refresh();},entry=>s.Left.Button(entry.Kind+"　"+entry.Row.Name,
                    ()=>{index=list.IndexOf(entry);nav.Refresh();}));
                if(list.Count>0)
                {
                    var row=list[index].Row;
                    string icon=Field(row,"Icon");
                    if(book.LinkedIcon(icon) is string image)s.Right.Image(image,row.Name);
                    s.Right.Text(row.Name);
                    if(Field(row,"Expend").Length!=0)s.Right.Text("基础费用　"+Field(row,"Expend"));
                    var description=Regex.Replace(row.Description,@"\{\d+(?::[^}]*)?\}","（局内数值）");
                    s.Right.Text(text.Plain(description));
                    if(!row.IsAvailable)s.Right.Text(row.UnavailableReason??"来源不可用");
                }
                return s;
            });
        }
    }
}
