#nullable disable
using System;
using System.Linq;

namespace AuraTools.Opening
{
    public sealed partial class OpeningEditor
    {
        string single="";
        // Reading files is an explicit navigation operation. Rendering a sheet never opens a file.
        public void SelectPreset(string name)
        {
            planQuery="";
            int index=s.Presets.FindIndex(p=>p.Name==name);
            planPage=Math.Max(0,index/3);
            ReadVisible();
            Choose(index<0?s.Presets.FirstOrDefault()??s.Saved:s.Presets[index]);
        }
        void ReadVisible()
        {
            if(s.ReadPreview==null)return;
            int left=planPage*3,remaining=3;
            for(int n=0;n<s.Presets.Count&&remaining>0;n++)
            {
                if(!Contains(s.Presets[n].Name,planQuery.Trim()))continue;
                if(left>0){left--;continue;}
                s.Presets[n]=s.ReadPreview(s.Presets[n]);remaining--;
            }
        }
        public void Choose(Plan plan){preview=plan;detailPage=0;}
        string Range(Plan plan)=>plan.SingleRole!=""?Name(plan,"Career",plan.SingleRole)+" · "+L("单角色"):
            plan.PerRole?L("按角色配置")+" · "+plan.Roles.Count+L(" 名角色"):L("全局配置");
        void Plans()
        {
            page.Title=L("开局方案管理");page.Status=s.Notice;
            if(preview==null)Choose(s.Saved);
            Plan plan=preview;
            bool named=s.Presets.Contains(plan);
            bool readable=plan.Error=="";
            Put("Sidebar",0,0,466,826,"","Panel");
            Section("Sources",24,20,418,L("开局方案"));
            Button("Restore",24,72,418,58,L("当前生效方案"),()=>Choose(s.Applied),"Entry",plan==s.Applied,s.Applied!=null).Note=
                s.Applied==null?L("未应用"):s.Applied.PerRole?L("按角色配置"):L("全局配置");
            Button("Saved",24,144,418,58,L("当前草稿"),()=>Choose(s.Saved),"Entry",plan==s.Saved).Note=L(s.Unapplied?"尚未应用":"已保存");
            Section("Library",24,214,418,L("我的预设"));
            Field("SearchPlan",24,276,418,52,planQuery,L("搜索预设名称"),text=>{planQuery=text;planPage=0;ReadVisible();});
            var list=s.Presets.Where(v=>Contains(v.Name,planQuery.Trim())).ToList();
            planPage=Math.Max(0,Math.Min(planPage,(list.Count-1)/3));
            int i=0;
            foreach(var item in list.Skip(planPage*3).Take(3))
            {
                var row=Button("Plan."+i,24,350+i*110,418,96,item.Name,()=>Choose(item),"Preset",item==plan);
                var load=item.Get(item.SingleRole);
                Art(row,"Card",Find("Card",Resolve(item,load,true).Items.FirstOrDefault()));
                row.Note=item.Error==""?Range(item):L("暂不可用");
                i++;
            }
            if(list.Count==0)Put("EmptyList",24,356,418,76,L("暂无预设"),"Center");
            if(list.Count>3)Pager("Plans",86,685,planPage,(list.Count+2)/3,n=>{planPage=n;ReadVisible();});
            Button("Import",24,748,132,52,L("导入"),()=>Command("import"));
            Button("Store",170,748,272,52,L("另存当前草稿"),()=>{
                entryName="";single="";
                Ask(L("另存当前草稿"),L("保存完整方案，或单独保存一名角色。"),Store,"store");
            });
            Put("Preview",490,0,1190,826,"","Panel");
            string name=plan==s.Applied?L("当前生效方案"):plan==s.Saved?L("当前草稿"):plan.Name;
            Put("Name",526,20,572,60,name,"Gold","Text",29);
            if(named)
            {
                Button("Rename",1140,24,172,52,L("重命名"),()=>{
                    entryName=name;
                    Ask(L("重命名"),name,()=>Command("rename",plan,entryName),"rename");
                },"",false,readable);
                Button("Delete",1496,24,152,52,L("删除"),()=>Ask(L("删除预设"),L("删除后无法恢复")+" · "+name,()=>Command("delete",plan)),"Danger");
            }
            if(!readable){Put("Unreadable",526,300,1070,120,plan.Error,"Wrap");return;}
            Button("Export",1327,24,154,52,L("导出"),()=>{
                single=plan.SingleRole;
                Ask(L("导出"),name,()=>Command("export",plan,name,single),"export");
            });
            var loadout=plan.Get(plan.SingleRole);
            Section("GlobalHeading",522,95,1100,plan.SingleRole==""?L("全局配置"):Range(plan));
            Summary(plan,loadout,true,502,158,true);Summary(plan,loadout,false,502,358,true);
            if(plan.SingleRole==""&&plan.PerRole)
            {
                Section("RoleHeading",522,478,1100,L("角色配置"));
                RoleRows(plan,plan.Roles.Select(v=>v.Role).ToArray(),522,526,1100,3,ref detailPage,false);
            }
            if(plan.Missing.Count>0&&page.Status=="")page.Status=L("启程忽略")+" "+plan.Missing.Count+L(" 项");
            page.Apply=L("载入编辑区");
            actions["Apply"]=_=>Guard(()=>Command("load",plan),true);
        }
        void Store()
        {
            string label=entryName;
            var existing=s.Presets.FirstOrDefault(p=>p.Name==label);
            if(string.IsNullOrWhiteSpace(label)||label.Length>32){s.Notice=L("请输入 1 到 32 字的名称");return;}
            if(existing==null){Command("store",null,label,single);return;}
            Ask(L("覆盖预设"),L("此名称已存在，确认覆盖")+" · "+label,()=>Command("store",existing,label,single));
        }
        void ScopeOptions()
        {
            if(dialog=="export"&&preview.SingleRole!="")
            {Put("SingleScope",380,468,912,54,Range(preview),"Gold");return;}
            var ids=new[]{""}.Concat(s.Roles.Select(v=>v.Id)).ToList();
            string name=single==""?L("完整方案"):Name(Draft,"Career",single)+" · "+L("单角色");
            int at=Math.Max(0,ids.IndexOf(single));
            Button("ScopePrev",380,468,110,54,"‹",()=>single=ids[(at+ids.Count-1)%ids.Count]);
            Put("ScopeName",496,468,678,54,name,"Center");
            Button("ScopeNext",1180,468,110,54,"›",()=>single=ids[(at+1)%ids.Count]);
        }
    }
}
