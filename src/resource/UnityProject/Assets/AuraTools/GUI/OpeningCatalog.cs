#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using static AuraTools.Opening.OpeningSession;

namespace AuraTools.Opening
{
    public sealed partial class OpeningEditor
    {
        sealed class Filters
        {
            public string Query="",Pack="",Provider="",Cost="",Type="",Tier="",Show="",Focus="";
            public bool Chosen;
            public int At,Side,Options;
            public int Direction=1;
            public int Capacity;
            public Entry[] Results;
            public (string,string,string,string,string,string,bool,string) Search;
            public HashSet<string> Selection;
            public void Move(int page){Direction=page<At?-1:1;At=page;}
        }
        bool details;
        static bool Contains(string text,string value)=>text?.IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0;
        string Cost(Entry item)=>item.Cost==""?"?":item.Cost;
        static int Price(Entry item)=>int.TryParse(item.Cost,out int n)&&n>=0?n:99;
        void Equipment()
        {
            var f=Filter;
            var data=Current;
            string mode=data.Mode(Deck);
            page.Title=role==""?L("全局开局配置"):Name(Draft,"Career",role)+L("的开局配置");
            void Tab(string key,int x,string label,bool deck)
            {
                int n=Resolve(Draft,data,deck).Items.Count;
                Button(key,x,6,205,52,L(label)+(n>0?" "+n:""),()=>
                    {view=key;pending="";details=false;Filter.Show="";},"Segment",Deck==deck);
            }
            Tab("Cards",0,"开局卡牌",true);Tab("Relics",214,"开局遗物",false);
            if(role!=""&&mode=="replace"&&Draft.Global.Mode(Deck)=="replace"&&!data.List(Deck).SequenceEqual(Draft.Global.List(Deck)))
                Button("CopyGlobal",524,6,231,52,L("复制全局")+"  ›",()=>
                    Ask(L("复制全局"),L("将替换这一栏的自定义清单。"),()=>Edit(list=>{
                        list.Clear();list.AddRange(Draft.Global.List(Deck));
                    })),"Link");
            if(mode!="replace"&&data.List(Deck).Count>0)
                Put("StoredList",475,6,407,52,L(mode=="empty"?"本栏留空，已保留自定义清单":"已保留自定义清单")+"   ·   "+data.List(Deck).Count,"Muted");
            Put("Source",920,6,162,52,L(Deck?"卡牌来源":"遗物来源"),"Center");
            int i=0;
            foreach(var tag in new[]{"inherit","native","replace","empty"})
            {
                int left=1096+148*i++;
                if(role==""&&tag=="inherit")continue;
                Button("Mode."+tag,left,6,140,52,L(ModeName(tag)),()=>SwitchMode(tag),"Segment",mode==tag);
            }
            Put("TopRule",0,76,1680,2,"","Rule");
            var raw=Raw(Draft,data,Deck);
            var effective=Resolve(Draft,data,Deck);
            var items=Deck?s.Cards:s.Relics;
            var selected=new HashSet<string>(effective.Items,StringComparer.Ordinal);
            if(s.Notice=="")
            {
                if(effective.Fallback)page.Status=L("全部失效，本次沿用游戏默认");
                else if(effective.OmittedIndices.Count>0)page.Status=L("启程忽略")+" "+effective.OmittedIndices.Count+L(" 项");
                else if(mode=="inherit")page.Status=L("首次修改将复制全局配置");
                else if(mode=="replace"&&raw.Count==0)page.Status=L("请添加条目或选择留空");
            }
            if(f.Show!="")
            {
                page.Hint=page.Back=L("返回编辑");
                Choices(items);
                return;
            }
            var pack=items.Find(v=>v.Pack==f.Pack);
            Field("Search",0,98,Deck?570:458,52,f.Query,L(Deck?"搜索卡牌名称、效果或关键词":"搜索遗物名称或效果"),value=>{f.Query=value;f.At=0;});
            void More(string key){f.Show=key;f.Options=0;}
            Button("Pack",Deck?586:474,98,Deck?274:204,52,(f.Pack==""?L("全部卡包"):pack?.PackName??f.Pack)+"  ﹀",()=>More("pack"));
            if(!Deck)Button("Provider",694,98,204,52,(f.Provider==""?L("全部来源"):f.Provider)+"  ﹀",()=>More("provider"));
            bool constrained=f.Tier!=""||f.Cost!=""||f.Type!=""||f.Chosen||Deck&&f.Provider!="";
            Button("Filter",Deck?876:914,98,Deck?184:146,52,L("筛选")+(constrained?" ◆":""),()=>More("all"));
            string query=f.Query.Trim();
            bool Match(Entry v)=>
                (query==""||Contains(v.Name,query)||Contains(v.Tags,query)||Contains(v.Description,query)||
                    Contains(v.Summary,query)||Contains(v.OtherFace,query)||Contains(v.Type,query))&&
                (f.Pack==""||v.Pack==f.Pack)&&(f.Provider==""||Provider(v)==f.Provider)&&
                (f.Type==""||v.Type==f.Type)&&(f.Cost==""||Cost(v)==f.Cost)&&(f.Tier==""||v.Tier.ToString()==f.Tier)&&
                (!f.Chosen||selected.Contains(v.Id));
            var search=(query,f.Pack,f.Provider,f.Type,f.Cost,f.Tier,f.Chosen,s.Language);
            if(f.Results==null||f.Search!=search||f.Chosen&&!selected.SetEquals(f.Selection))
            {
                var matches=items.Where(Match);
                f.Results=query.Length==0?matches.ToArray():matches.OrderBy(v=>
                    string.Equals(v.Name,query,StringComparison.OrdinalIgnoreCase)?0:
                    v.Name?.StartsWith(query,StringComparison.OrdinalIgnoreCase)==true?1:Contains(v.Name,query)?2:3).ToArray();
                f.Search=search;
                f.Selection=f.Chosen?selected:null;
                f.Direction=1;
            }
            var found=f.Results;
            int per=Deck?(s.CompactCards?8:10):18;
            if(f.Capacity!=0&&f.Capacity!=per)
            {
                int focus=Array.FindIndex(found,v=>v.Id==f.Focus);
                f.At=(focus>=0?focus:f.At*f.Capacity)/per;
            }
            f.Capacity=per;
            var span=CollectionRange.Page(found.Length,f.At,per);
            f.At=span.First/per;
            if(Deck)
            {
                var adjacent=CollectionRange.Page(found.Length,f.At+f.Direction,per);
                if(adjacent.First!=span.First)
                    for(int j=adjacent.First;j<adjacent.End;j++)page.AdjacentCards.Add(found[j].Id);
            }
            if(found.Length==0)Put("NoMatches",0,311,1060,120,L("没有匹配的条目"),"Center");
            int pos=0;
            var visible=new ArraySegment<Entry>(found,span.First,span.Count);
            if(!visible.Any(v=>v.Id==f.Focus)&&(Deck||!effective.Items.Contains(f.Focus)))f.Focus="";
            foreach(var item in visible)
            {
                string id=item.Id;
                bool picked=selected.Contains(id);
                bool focused=f.Focus==id;
                int col=Deck?per/2:6;
                int x=pos%col*(Deck?216:178)+(Deck&&s.CompactCards?108:0),y=174+pos/col*(Deck?312:156);
                var tile=Button("Pick."+pos,x,y,Deck?196:170,Deck?296:146,item.Name,()=>{
                    f.Focus=id;
                    if(!Deck&&picked)return;
                    if(Draft.Missing.ContainsKey(Identity(Kind,id)))
                    {
                        Accept(Kind,id,()=>{if(!raw.Contains(id)&&raw.Count<Limit)Edit(list=>list.Add(id));});
                        return;
                    }
                    if(raw.Count>=Limit){s.Notice=L("已达上限，请先移除条目");return;}
                    Edit(list=>list.Add(id));f.Side=0;
                },Deck?"Card":"Relic",focused);
                Art(tile,Kind,item);tile.Note=item.Summary!=""?item.Summary:item.Description;tile.Tag=item.Tags;
                {
                    tile.AllowInspect=true;
                    var choose=actions[tile.Key];
                    actions[tile.Key]=input=>{
                        if(input==InventoryCell.InspectAction){f.Focus=id;details=Deck;return;}
                        if(input=="")choose("");
                    };
                }
                tile.Badge=picked?Deck?"×"+effective.Items.Count(v=>v==id):"✓":"";
                pos++;
            }
            if(Deck)
            {
                Put("Total",0,785,265,41,L("共 ")+found.Length+L(" 张"),"Muted");
                Pager("Catalog",360,778,f.At,(found.Length+per-1)/per,f.Move);
                Put("Click",640,778,212,48,L("左键添加一张"),"Center");
                if(visible.Count>0)Button("Inspect",854,778,206,48,L("右键查看详情")+"  ›",()=>{
                    if(f.Focus=="")f.Focus=found[span.First].Id;
                    details=true;
                },"Link");
            }
            else
            {
                var current=Find(Kind,f.Focus)??visible.FirstOrDefault();
                if(current!=null)RelicPreview(current,effective.Items);
                if(found.Length>per)Pager("Catalog",778,661,f.At,(found.Length+per-1)/per,a=>f.At=a);
            }
            Put("Selection",1084,98,596,728,"","Panel");
            if(Deck)DeckList(raw,effective);
            else RelicList(raw,effective);
        }
        string Provider(Entry v)=>v.Provider==""?L("游戏主体"):v.Provider;
        void Choices(List<Entry> items)
        {
            var f=Filter;
            Put("Options",110,110,1460,674,"","Panel");
            Section("FilterTitle",160,145,1320,L("筛选"));
            if(f.Show=="all")
            {
                var kinds=Deck?new[]{"pack","provider","type","cost","tier"}:new[]{"pack","provider","tier"};
                int i=0;
                foreach(string field in kinds)
                {
                    string value=field switch{"pack"=>items.Find(v=>v.Pack==f.Pack)?.PackName??"","provider"=>f.Provider,"type"=>f.Type,"cost"=>f.Cost,_=>f.Tier};
                    string title=field switch{"pack"=>"卡包","provider"=>"来源","type"=>"类型","cost"=>"费用",_=>"阶级"};
                    int y=218+i++*72;
                    Put("Name."+field,254,y,200,52,L(title),"Gold");
                    Button("Option."+field,535,y,814,52,(value==""?L("全部"):value)+"  ›",()=>{f.Show=field;f.Options=0;});
                }
                Button("Chosen",535,577,814,54,L("仅已选"),()=>{f.Chosen=!f.Chosen;f.At=0;},"Segment",f.Chosen);
                Button("Reset",410,682,400,54,L("重置筛选"),()=>filters[Deck?0:1]=new Filters());
                Button("FilterDone",870,682,400,54,L("确定"),()=>f.Show="","Primary");return;
            }
            var options=FilterValues(f.Show).ToList();
            int at=0;
            foreach(var option in options.Skip(f.Options*20).Take(20))
            {
                Button("Value."+at,160+at%4*344,224+at/4*84,314,58,option.Name,()=>{
                    option.Apply();f.Show="";
                },"Segment",option.Selected);
                at++;
            }
            Pager("Filters",684,695,f.Options,(options.Count+19)/20,p=>f.Options=p);
        }
        public IEnumerable<(string Name,bool Selected,Action Apply)> FilterValues(string field)
        {
            var f=Filter;
            var items=Deck?s.Cards:s.Relics;
            string Key(Entry v)=>field switch{"pack"=>v.Pack,"provider"=>Provider(v),"type"=>v.Type,"cost"=>Cost(v),_=>v.Tier.ToString()};
            string current=field switch{"pack"=>f.Pack,"provider"=>f.Provider,"type"=>f.Type,"cost"=>f.Cost,_=>f.Tier};
            var labels=items.Where(i=>!string.IsNullOrEmpty(i.Pack)).GroupBy(i=>i.Pack).ToDictionary(g=>g.Key,g=>g.First().PackName);
            string Label(string option)=>option==""?L("全部"):field=="pack"&&labels.TryGetValue(option,out var name)?name:option;
            foreach(var option in items.Select(Key).Where(v=>v!="").Distinct().OrderBy(Label,StringComparer.Ordinal).Prepend(""))
            {
                yield return (Label(option),option==current,()=>{
                    switch(field){case "pack":f.Pack=option;break;case "provider":f.Provider=option;break;
                        case "type":f.Type=option;break;case "cost":f.Cost=option;break;case "tier":f.Tier=option;break;}
                    f.At=0;
                });
            }
        }
        void RelicPreview(Entry item,IReadOnlyList<string> ids)
        {
            var tile=Put("Preview",0,650,1060,176,item.Name,"Preview");
            Art(tile,"Relic",item);
            Put("InspectHint",6,780,158,36,L("右键查看"),"Center","Text",17);
            string state=ids.Take(6).Contains(item.Id)?L("已装备"):ids.Contains(item.Id)?L("备用中"):"";
            Put("Info",420,663,224,44,item.Tier+L(" 阶")+"   "+item.PackName,"Muted","Text",19);
            Put("State",648,663,130,44,state==""?"":"✓ "+state,"Mint","Text",18);
            var description=Put("Description",168,714,858,98,item.Description,"ScrollText");
            description.Identity=item.Id;
        }
        void Detail(Entry item)
        {
            if(item==null){Put("Missing",420,338,840,60,L("暂不可用"),"Center");return;}
            Put("Inspector",100,50,1480,714,"","Panel");
            var icon=Put("Art",170,132,320,484,item.Name,"Large");icon.Inspecting=true;Art(icon,Kind,item);
            icon.Note=item.Summary!=""?item.Summary:item.Description;icon.Tag=item.Tags;
            Put("Origin",118,640,424,54,item.PackName+"  ·  "+Provider(item),"Center","Text",20);
            Section("Name",566,110,930,item.Name);
            Put("Info",566,170,920,44,Cost(item)+L(" 费")+"     "+item.Tier+L(" 阶")+"     "+item.Type,"Muted");
            Put("EffectRule",566,233,920,1,"","Rule");
            var other=item.OtherFace==""?"":L("另一面")+"\n"+item.OtherFace;
            var body=string.Join("\n\n",new[]{item.Description,other}.Where(x=>!string.IsNullOrWhiteSpace(x)));
            var notes=item.Explanation==""?item.Tags:item.Explanation;
            Put("Description",566,260,920,notes==""?430:196,body,"ScrollText","Text",24).Identity=item.Id;
            if(notes!="")
            {
                Section("Glossary",566,480,930,L("词条说明"));
                Put("Keywords",566,542,920,166,notes,"ScrollText","Text",22).Identity=item.Id;
            }
        }
    }
}
