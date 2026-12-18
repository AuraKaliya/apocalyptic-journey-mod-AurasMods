#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using static AuraTools.Opening.OpeningSession;

namespace AuraTools.Opening
{
    // UI state is local to the window. The same presenter drives the gallery and the mounted tool.
    public sealed partial class OpeningEditor
    {
        public bool CompactCards {get=>s.CompactCards;set=>s.CompactCards=value;}
        readonly OpeningSession s;
        readonly Dictionary<string,Action<string>> actions=new();
        readonly Dictionary<string,Entry> index=new();
        string view="Overview",role="",roleQuery="",planQuery="",pending="",prompt="",dialog="",entryName="";
        Action confirm;
        OpeningPage page;
        int rolePage,planPage,detailPage;
        Plan preview;
        const int Limit=150;
        bool Deck=>view=="Cards";
        Plan Draft=>s.Draft;
        string Kind=>Deck?"Card":"Relic";
        Loadout Current=>Draft.Get(role);
        readonly Filters[] filters={new(),new()};
        Filters Filter=>filters[Deck?0:1];

        public OpeningEditor(OpeningSession session)
        {
            s=session;
            Reindex();
        }
        public void Reindex()
        {
            index.Clear();
            foreach(var f in filters)f.Results=null;
            void Add(string kind,List<Entry> list){foreach(var item in list)index[Identity(kind,item.Id)]=item;}
            Add("Card",s.Cards);Add("Relic",s.Relics);Add("Career",s.Roles);
        }
        Entry Find(string kind,string id)=>id!=null&&index.TryGetValue(Identity(kind,id),out var item)?item:null;
        bool Valid(Plan model,string kind,string id)=>Find(kind,id)!=null&&!model.Missing.ContainsKey(Identity(kind,id));
        string Name(Plan plan,string kind,string id)=>Find(kind,id)?.Name??
            (plan.Names.TryGetValue(Identity(kind,id),out var label)&&label!=""?label:L("暂不可用"));
        static Loadout Source(Plan plan,Loadout data,bool deck)=>data.Mode(deck)=="inherit"?plan.Global:data;
        static List<string> Raw(Plan plan,Loadout data,bool deck)
        {
            var source=Source(plan,data,deck);
            return source.Mode(deck)=="replace"?source.List(deck):new List<string>();
        }
        OpeningEquipment Resolve(Plan model,Loadout load,bool deck)=>
            OpeningEquipment.Resolve(Raw(model,load,deck),!deck,id=>Valid(model,deck?"Card":"Relic",id));
        static string ModeName(string mode)=>mode switch{"inherit"=>"继承全局","native"=>"游戏默认","empty"=>"留空",_=>"自定义"};
        string Count(Plan model,Loadout load,bool deck)
        {
            if(!s.Ready)return L("暂不可用");
            string mode=Source(model,load,deck).Mode(deck);
            var result=Resolve(model,load,deck);
            return mode=="native"||result.Fallback?L("游戏默认"):result.Items.Count+L(deck?" 张":" 件");
        }
        public void Open(string page,string role="",string search="",string pack="",string focus="",string provider="")
        {
            view=page;this.role=role;
            filters[0]=new Filters();filters[1]=new Filters();
            Filter.Query=search;Filter.Pack=pack;Filter.Focus=focus;Filter.Provider=provider;
            pending=dialog=prompt="";confirm=null;details=false;
            if(view=="Presets"){planQuery="";planPage=0;ReadVisible();Choose(s.Presets.FirstOrDefault()??s.Applied??s.Saved);}
        }
        public void ShowImport(Plan value){Open("Presets");Choose(value);s.Notice=L("导入预览，载入后再应用");}
        public void Invoke(string key,string value="")
        {
            if(!actions.TryGetValue(key,out var act))return;
            s.Notice="";act(value);
        }
        void Change(){s.Dirty=true;}
        void Command(string command,Plan plan=null,string name="",string scope="")
        {
            if(s.Command!=null){s.Command(command,plan,name,scope);return;}
#if UNITY_EDITOR
            switch(command)
            {
                case "apply":
                    if(Draft.Roles.Where(_=>Draft.PerRole).Prepend(Draft.Global).Any(row=>
                        row.CardsMode=="replace"&&row.Cards.Count==0||row.RelicsMode=="replace"&&row.Relics.Count==0))
                    {s.Notice=L("请先修正开局方案");return;}
                    s.Applied=Draft.Copy();goto case "save";
                case "save":
                    s.Saved=Draft.Copy();s.Dirty=false;s.Unapplied=!s.Saved.SameLoadout(s.Applied);
                    Saved(command=="apply");break;
                case "store":
                    var p=Draft.Copy();p.Name=name;p.SingleRole=scope;
                    if(plan!=null)s.Presets.Remove(plan);
                    s.Presets.Insert(0,p);Choose(p);break;
                case "rename":plan.Name=name;break;
                case "delete":s.Presets.Remove(plan);Choose(s.Saved);break;
                case "load":
                    if(plan.SingleRole=="")s.Draft=plan.Copy();
                    else
                    {
                        s.Draft=s.Saved.Copy();
                        var copy=plan.Get(plan.SingleRole).Copy();
                        foreach(bool deck in new[]{true,false})
                            if(copy.Mode(deck)=="inherit"){copy.Set(deck,plan.Global.Mode(deck));copy.List(deck).Clear();copy.List(deck).AddRange(plan.Global.List(deck));}
                        Draft.Roles.RemoveAll(v=>v.Role==copy.Role);Draft.Roles.Add(copy);Draft.PerRole=true;
                    }
                    Change();Open("Overview");break;
                case "return":s.Return?.Invoke();break;
                case "export":case "import":s.Notice=L("文件操作请在游戏中使用");break;
            }
#endif
        }
        InventoryCell Put(string key,int x,int y,int w,int h,string text,string style,string kind="Text",int size=21)
        {
            var c=new InventoryCell{Key=key,X=x,Y=y,W=w,H=h,Text=text,Style=style,Kind=kind,Size=size};
            page.Cells.Add(c);return c;
        }
        InventoryCell Button(string key,int x,int y,int w,int h,string title,Action act,string style="",bool selected=false,bool enabled=true)
        {
            var c=Put(key,x,y,w,h,title,style,"Button");
            c.Selected=selected;c.Enabled=enabled;
            c.Role=style switch{"Segment"=>"Segment","Danger"=>"Danger","Primary"=>"Primary",_=>"Standard"};
            if(enabled)actions.Add(key,_=>act());
            return c;
        }
        InventoryCell Field(string key,int x,int y,int w,int h,string text,string hint,Action<string> act,string kind="Search")
        {
            var c=Put(key,x,y,w,h,text,"",kind);
            c.Prompt=hint;actions.Add(key,act);return c;
        }
        void Section(string key,int x,int y,int w,string title)=>Put(key,x,y,w,42,title,"Section","Text",25);
        void Back()
        {
            if(dialog!=""){dialog="";confirm=null;return;}
            if(details){details=false;return;}
            if(Filter.Show!=""){Filter.Show="";return;}
            if(pending!=""){pending="";return;}
            if(view!="Overview"){Open("Overview");return;}
            Exit();
        }
        public void Saved(bool apply)
        {
            s.Notice=L(apply?s.Enabled?"已应用":"已应用，开启功能后生效":
                s.Unapplied||s.Applied==null?"草稿已保存，未更改下次开局":"已保存草稿");
        }
        void Exit()=>Guard(()=>Command("return"));
        public void Protect(Action next)=>Guard(next);
        bool replacing;
        void Guard(Action next,bool replace=false)
        {
            if(!s.Dirty){next();return;}
            replacing=replace;
            Ask(L("未保存的修改"),replace?L("当前修改尚未保存。继续前如何处理？"):
                L(s.Enabled?"应用后，下次世界推演将使用这套配置。仅保存草稿会保留原来的开局。":
                    "功能已关闭。应用后仍需开启功能，下次世界推演才会使用这套配置。"),next,"guard");
        }
        void Ask(string title,string message,Action action,string kind="confirm")
        {dialog=kind;prompt=message;confirm=action;dialogTitle=title;}
        string dialogTitle="";
        public OpeningPage Render()
        {
            page=new OpeningPage{Close=L("关闭"),Overview=L("配置总览")};
            actions.Clear();moveTargets.Clear();
            actions["Back"]=_=>Back();actions["Close"]=_=>Exit();
            bool home=view=="Overview";
            page.Back=home?"":L("配置总览");
            page.Hint=L(home?s.InLobby?"返回备战":"返回妙妙工具":"返回配置总览");
            page.Status=s.Notice!=""?s.Notice:!s.Ready?L("目录暂不可用，请重新核对"):
                s.Dirty?L("当前修改尚未应用"):s.Unapplied?L("草稿尚未应用"):
                s.Applied==null?L("尚未应用方案"):L(s.Enabled?"已应用":"已应用，开启功能后生效");
            if(dialog!=""){Dialog();return page;}
            if(view=="Presets"){Plans();return Finish();}
            if(details&&Deck&&s.Ready)
            {
                page.Title=L("卡牌详情");page.Hint=page.Back=L("返回编辑");page.Status="";
                actions["Close"]=_=>Back();
                Detail(Find("Card",Filter.Focus));return page;
            }
            page.Save=L("仅保存草稿");page.Apply=L("应用到下次开局");
            actions["Save"]=_=>Command("save");
            actions["Apply"]=_=>Command("apply");
            if(!s.Ready)
            {
                page.Title=L("自定义开局");page.Apply="";
                actions.Remove("Apply");
                Put("NotReady",220,308,1240,80,L("目录暂不可用，请重新核对"),"Center");
                Button("Refresh",666,440,348,56,L("重新核对"),()=>Command("refresh"),"Primary");
            }
            else if(home)Overview();else Equipment();
            return Finish();
        }
        OpeningPage Finish()
        {
            if(pending=="")
            {
                var search=page.Cells.FirstOrDefault(c=>c.Kind=="Search"&&c.Text.Length>0);
                if(search!=null){page.Escape=search.Key;page.Hint=L("清空搜索");}
            }
            return page;
        }
        void Dialog()
        {
            page.Title=L("自定义开局");page.Hint=L("返回编辑");page.Back=L("返回编辑");
            actions["Close"]=_=>Back();
            bool edit=dialog=="store"||dialog=="rename"||dialog=="export";
            bool guard=dialog=="guard";
            Put("Frame",325,153,1030,516,"","Panel");
            Section("QuestionTitle",376,205,920,dialogTitle);
            Put("Question",378,252,920,122,prompt,"Wrap","Text",24);
            if(edit)
            {
                if(dialog!="export")Field("PresetName",380,388,920,54,entryName,L("方案名称"),v=>entryName=v.Trim(),"Input");
                if(dialog!="rename")ScopeOptions();
            }
            if(guard&&!replacing)
            {
                Button("ApplyExit",378,470,445,60,L("应用并返回"),()=>SaveExit("apply"),"Primary",false,s.Ready);
                Button("Keep",853,470,445,60,L("仅保存草稿"),()=>SaveExit("save"));
                Button("Cancel",378,554,445,56,L("继续编辑"),Back);
                Button("Discard",853,554,445,56,L("放弃修改"),Continue,"Danger");
                return;
            }
            int x=guard?380:565;
            if(guard)
                Button("Keep",x,554,297,56,L("保存草稿并继续"),()=>SaveExit("save"),"Primary");
            Button(guard?"Discard":"Confirm",guard?695:x,554,guard?297:260,56,guard?L("放弃修改并继续"):L("确认"),Continue,guard?"Danger":"Primary");
            Button("Cancel",guard?1010:845,554,guard?290:260,56,L("取消"),Back);
            void SaveExit(string command)
            {
                Command(command);
                if(!s.Dirty&&(command!="apply"||s.Applied!=null&&!s.Unapplied))Continue();
            }
            void Continue()
            {
                if(guard&&!replacing&&s.Dirty){s.Draft=s.Saved.Copy();s.Dirty=false;}
                var action=confirm;confirm=null;dialog="";action?.Invoke();
            }
        }
        void Overview()
        {
            page.Title=L("自定义开局");page.Context=L("世界推演");
            page.Feature=(s.Enabled?"✓ ":"")+L(s.Enabled?"功能已开启":"功能已关闭");
            Put("ScopeBar",72,0,1536,88,"","Panel");
            Put("Scope",104,17,150,54,L("配置方式"),"");
            void Switch(bool per){if(Draft.PerRole!=per){Draft.PerRole=per;Change();}}
            Button("Global",260,18,172,52,L("全局配置"),()=>Switch(false),"Segment",!Draft.PerRole);
            Button("ByRole",440,18,182,52,L("按角色配置"),()=>Switch(true),"Segment",Draft.PerRole);
            void Manage(){Command("list");Open("Presets");}
            Button("Plans",1370,18,208,52,L("方案管理"),Manage);
            if(!s.Enabled||s.Applied==null)
                Put("NextStart",651,17,691,54,L(s.Enabled?"尚无生效方案，下次使用游戏默认":"下次开局 · 游戏默认"),"Muted");
            else
            {
                var active=s.Applied;
                string scope=active.PerRole?L("按角色配置"):L("全局配置")+" · "+Count(active,active.Global,true)+" / "+Count(active,active.Global,false);
                Button("NextStart",651,17,691,54,L("下次开局")+" · "+scope+"  ›",()=>{Manage();Choose(active);},"Link");
            }
            Section("GlobalHeading",72,110,1536,L("全局配置"));
            Summary(Draft,Draft.Global,true,72,166,false);
            Summary(Draft,Draft.Global,false,852,166,false);
            if(!Draft.PerRole)
            {
                Put("GlobalHelp",76,438,1520,94,L("所有角色使用上方配置。切换为按角色配置后，可分别调整开局卡牌与遗物。"),"Wrap");
                return;
            }
            Section("RoleHeading",72,424,1050,L("角色配置"));
            Field("SearchRole",1166,416,442,52,roleQuery,L("搜索角色"),t=>{roleQuery=t;rolePage=0;});
            var roles=s.Roles.Select(v=>v.Id).Concat(Draft.Roles.Select(r=>r.Role)).Distinct()
                .Where(id=>Contains(Name(Draft,"Career",id),roleQuery)).ToArray();
            RoleRows(Draft,roles,72,473,1536,4,ref rolePage,true);
        }
        void Summary(Plan model,Loadout load,bool deck,int x,int y,bool compact)
        {
            string prefix=deck?"Cards":"Relics",kind=deck?"Card":"Relic";
            var resolved=Resolve(model,load,deck);
            int width=compact?1100:756;
            if(!compact)Put(prefix+"Sheet",x,y,width,234,"","Panel");
            string title=L(deck?"开局卡牌":"开局遗物");
            int line=compact?y+44:y+14;
            Put(prefix+"Title",x+24,line,compact?190:175,46,title,"Gold","Text",24);
            Put(prefix+"Count",x+(compact?24:208),line+(compact?40:0),compact?190:320,46,Count(model,load,deck),"Muted");
            if(!compact)Button(prefix,x+538,y+10,194,54,L("编辑")+"  ›",()=>Open(prefix),"Link");
            int left=x+(compact?230:30),top=y+(compact?0:78);
            var ids=resolved.Items.Distinct().ToList();
            int limit=deck?6:7;
            if(ids.Count==0)
            {
                var state=resolved.Fallback?L("全部失效，本次沿用游戏默认"):L(ModeName(Source(model,load,deck).Mode(deck)));
                Put(prefix+"Empty",left,top,600,100,state,"Muted");return;
            }
            for(int i=0;i<Math.Min(ids.Count,limit);i++)
            {
                string id=ids[i];var item=Find(kind,id);
                int dx=compact?(deck?148:122):(deck?118:96);
                var tile=Put(prefix+"Art"+i,left+i*dx+(i==6?28:0),top,deck?106:84,deck?130:86,deck?item.Name:"",deck?"Mini":"Icon","Text",16);
                Art(tile,kind,item);
                if(deck)tile.Badge="×"+resolved.Items.Count(v=>v==id);
            }
            if(!deck)
            {
                int edge=left+6*(compact?122:96);
                Put(prefix+"Active",left,top+90,edge-left,40,L("已装备")+" "+resolved.EquippedCount,"Center","Text",19);
                if(ids.Count>6)
                {
                    Put(prefix+"Divider",edge+5,top,2,126,"","Rule");
                    Put(prefix+"Bench",edge+10,top+90,124,40,L("备用")+" "+(ids.Count-resolved.EquippedCount),"Center","Text",19);
                }
            }
        }
        static void Art(InventoryCell cell,string kind,Entry item)
        {
            if(item==null)return;
            cell.ArtKind=kind;cell.Art=item.Id;cell.Rank=item.Rarity;cell.Cost=item.Cost;cell.Curse=item.Curse;cell.Emphasis=item.Emphasis;
        }
        void RoleRows(Plan model,string[] ids,int x,int y,int w,int per,ref int at,bool live)
        {
            int a=x+w*32/100,b=x+w*64/100;
            Put("RoleCaption",x+22,y,200,28,L("角色"),"Muted","Text",18);
            Put("CardCaption",a,y,220,28,L("开局卡牌"),"Muted","Text",18);
            Put("RelicCaption",b,y,220,28,L("开局遗物"),"Muted","Text",18);
            at=Math.Max(0,Math.Min(at,(ids.Length-1)/per));
            int line=ids.Length>per?66:78;
            int i=0;
            if(ids.Length==0)Put("NoRoles",x+20,y+40,w-40,60,L("没有匹配的角色"),"Muted");
            foreach(string id in ids.Skip(at*per).Take(per))
            {
                int top=y+32+i*line;
                var load=model.Get(id);string key="Role."+i;
                string title=Name(model,"Career",id);
                var career=Find("Career",id);
                if(!Valid(model,"Career",id))title+=" · "+L(career==null?"暂不可用":"来源已变化");
                var row=live?Button(key,x,top,w,line-6,title,()=>Accept("Career",id,()=>Open("Cards",id)),"Row",false,career!=null):Put(key,x,top,w,line-6,title,"ReadOnlyRow");
                Art(row,"Career",Find("Career",id));
                foreach(bool deck in new[]{true,false})
                {
                    int start=deck?a:b;
                    string k=key+(deck?"Deck":"Items");
                    Put(k,start,top,190,line-6,L(ModeName(load.Mode(deck))),"");
                    string n=Count(model,load,deck);
                    if(n!=L("游戏默认"))Put(k+"Count",start+w*16/100,top,132,line-6,n,"Gold");
                }
                if(live)Put(key+"Arrow",x+w-52,top,40,line-6,"›","Gold","Text",33);
                i++;
            }
            if(ids.Length>per)Pager("Heroes",x+w-298,y+32+per*line,at,(ids.Length+per-1)/per,n=>{if(live)rolePage=n;else detailPage=n;});
        }
        void Pager(string key,int x,int y,int at,int total,Action<int> select)
        {
            Button(key+"Prev",x,y,60,48,"‹",()=>select(at-1),"Link",false,at>0);
            Put(key+"Info",x+60,y,152,48,(at+1)+" / "+Math.Max(total,1),"Center");
            Button(key+"Next",x+212,y,60,48,"›",()=>select(at+1),"Link",false,at+1<total);
        }
    }
}
