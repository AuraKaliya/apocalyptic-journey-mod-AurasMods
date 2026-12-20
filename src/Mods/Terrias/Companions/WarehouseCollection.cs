using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private void ActionButton(string path,string key,string label,Action run,bool enabled=true)
        {
            panel.Text(path+"/Label",label,enabled?Ivory:"ACA9BEA0");
            Button(path,key,label,run,enabled);
        }
        private string NameOf(string? id)=>id==null?"空位":names.GetValueOrDefault(id,"资料暂缺");
        private int TeamIndex(string id)=>roster!.Slots.ToList().IndexOf(id);
        private void Portrait(string path,string? id,int w,int h,bool motion=false,int cornerWidth=0,int cornerHeight=0)
        {
            if(id==null||!records.TryGetValue(id,out var row)){panel.Image(path,"");return;}
            string key="Pose"+portraits.Count;
            portraits.Add(key,new CharacterAppearance(row.Species,ResourceUse.SpiritPortrait,
                motion?AppearanceMotion.Frames:AppearanceMotion.Still,row.Variant,row.Animation));
            panel.Portrait(path,key,w,h,cornerWidth,cornerHeight);
        }
        private void Lookup(string path,string key,string text,string hint,Action<string> changed)
        {
            panel.Field(path,key,text,hint,32);fields.Add(key,changed);
            panel.Visible(path+"/Icon",true);panel.Image(path+"/Icon","SearchLens","FFFFFF");
            panel.Visible(path+"/Clear",text.Length!=0);
            if(text.Length>0)ActionButton(path+"/Clear","Clear"+key,"×",()=>changed(""));
        }
        private void Pager(string path,string heading,int count,int size,int current,Action<int> move,string suffix)
        {
            int pages=Math.Max(1,(count+size-1)/size);
            panel.Text(path+"Title",heading);panel.Text(path+"Count",count+" "+suffix);
            panel.Text(path+"Page",(current+1)+" / "+pages);
            panel.Text(path+"Previous/Label","‹",current>0?Gold:"ACA9BE80");
            panel.Text(path+"Next/Label","›",current+1<pages?Gold:"ACA9BE80");
            Button(path+"Previous","GridPrevious","上一页",()=>move(current-1),current>0);
            Button(path+"Next","GridNext","下一页",()=>move(current+1),current+1<pages);
        }
        private void SelectMember(string id)
        {
            if(!shown.Contains(id)){filters.Clear();search="";}
            ClearDraft();Switch(id,tab);
        }
        private static readonly string[] Categories={"编队","元素","星级","锁定","装备","种族","等级","资质"};
        private string Facet(CompanionIndexEntry row,int field)=>field switch{
            0=>TeamIndex(row.Id)<0?"未编队":"已编队",1=>SpiritArchive.Element(row.Element),2=>row.Rank?.ToString()??"—",
            3=>row.Locked?"已锁定":"未锁定",4=>row.Equipped?"已穿戴":"未穿戴",5=>DisplayName(row),
            6=>row.Level?.ToString()??"—",_=>row.Aptitude?.ToString()??"—"};
        private void FilterMembers()
        {
            var draft=new Dictionary<int,string>(filters);
            void Options(int i)
            {
                var values=records.Values.Select(r=>Facet(r,i)).Distinct().OrderBy(v=>int.TryParse(v,out int n)?n:0).ThenBy(v=>v);
                Pick(Categories[i],values.Prepend("全部").Select(v=>new Option(v,()=>{
                    if(v=="全部")draft.Remove(i);else draft[i]=v;
                    Edit();
                },v==draft.GetValueOrDefault(i,"全部"))).ToArray(),back:Edit);
            }
            void Edit()=>Pick("筛选精灵",Categories.Select((label,i)=>new Option(label+"　"+draft.GetValueOrDefault(i,"全部"),()=>Options(i),draft.ContainsKey(i))).ToArray(),
                confirm:new Option("应用筛选",()=>{filters.Clear();foreach(var p in draft)filters[p.Key]=p.Value;dialog=null;selected=null;ClearDraft();Cancel();}),
                extra:new Option("清空条件",()=>{draft.Clear();Edit();}));
            Edit();
        }
        private void CollectionGrid()
        {
            const string root="Collection/";
            var candidates=records.Values.Where(r=>SpiritArchive.Match(NameOf(r.Id)+" "+SpiritArchive.Element(r.Element),search.Trim())&&
                filters.All(v=>Facet(r,v.Key)==v.Value));
            shown=(ordering switch{
                1=>candidates.OrderByDescending(r=>r.Level),2=>candidates.OrderBy(r=>r.Level??int.MaxValue),
                3=>candidates.OrderBy(r=>r.Name),4=>candidates.OrderByDescending(r=>r.Rank),
                5=>candidates.OrderByDescending(r=>r.Aptitude),_=>candidates.OrderBy(r=>r.DefaultSlot??int.MaxValue)
                    .ThenBy(r=>DisplayName(r)=="未命名精灵").ThenBy(r=>r.Species,StringComparer.Ordinal)
            }).ThenBy(r=>r.Id,StringComparer.Ordinal).Select(r=>r.Id).ToArray();
            if(shown.Length>0&&(selected==null||!shown.Contains(selected)))SelectMember(shown[0]);
            int at=selected==null?0:Math.Max(0,Array.IndexOf(shown,selected)),current=at/12;
            Pager(root+"Index/",search.Length+filters.Count==0?"全部精灵":"筛选结果",shown.Length,12,current,n=>SelectMember(shown[n*12]),"只");
            Lookup(root+"Search","Search",search,"搜索精灵或元素",v=>{search=v;selected=null;ClearDraft();Cancel();});
            Command(root+"Filter",filters.Count>0);panel.Image(root+"Filter/Icon","Mark6");
            ActionButton(root+"Filter","Filter",filters.Count>0?"筛选 "+filters.Count:"筛选",FilterMembers);
            Command(root+"Sort",ordering!=0);panel.Image(root+"Sort/Icon","Mark7");
            Button(root+"Sort","Sort","排序",()=>Choices("精灵排序",new[]{"默认顺序","等级降序","等级升序","名称顺序","星级降序","资质降序"},ordering,
                k=>{ordering=k;selected=null;ClearDraft();Cancel();}));
            panel.Visible(root+"None",shown.Length==0);panel.Visible(root+"None/Reset",records.Count!=0);
            panel.Text(root+"None/Text",records.Count==0?"尚未收藏精灵":"没有匹配的精灵");
            Button(root+"None/Reset","ResetFilter","清空条件",()=>{filters.Clear();search="";},shown.Length==0&&records.Count>0);
            for(int i=0;i<12;i++)
            {
                int n=current*12+i;string path=root+"Item"+i;
                panel.Visible(path,n<shown.Length);if(n>=shown.Length)continue;
                string who=shown[n];var row=records[who];
                Choose(path,who==selected);Portrait(path+"/Portrait",who,105,84,cornerWidth:22,cornerHeight:24);
                Element(path+"/Element",row.Element);panel.Image(path+"/Lock",row.Locked?"Mark4":"");
                string name=NameOf(who);int number=name.LastIndexOf(" #",StringComparison.Ordinal);
                panel.Text(path+"/Name",number<0?name:name.Substring(0,number),who==selected?Gold:Ivory);
                panel.Text(path+"/Level",row.Level is int level?"Lv. "+level+(row.Rank>0?"  ★ "+row.Rank:"")+(number<0?"":name.Substring(number)):"资料暂缺");
                Button(path,"Member"+i,name,()=>SelectMember(who));
            }
            const string team=root+"Squad/";
            panel.Text(team+"Count",roster!.Slots.Count(s=>s!=null)+" / 6");
            ActionButton(team+"Edit","Formation",chapter==3?"新冒险生效":"调整编队  ›",()=>Navigate(3),chapter!=3&&records.Count>0);
            for(int i=0;i<6;i++)
            {
                int target=i;string? id=roster.Slots.ElementAtOrDefault(i);string path=team+"Slot"+i;
                Portrait(path+"/Portrait",id,56,60,cornerWidth:12,cornerHeight:11);Choose(path,id!=null&&id==selected&&shown.Length>0);panel.Visible(path+"/Empty",id==null);
                Button(path,"Mate"+i,NameOf(id),()=>{
                    if(id!=null)SelectMember(id);
                    else{if(shown.Length==0)SelectMember(records.Keys.First());Navigate(3);seat=target;}
                },records.Count>0&&(id==null||records.ContainsKey(id)));
            }
            if(shown.Length>1&&dialog==null)
            {
                Short("PrevMember","上一只",()=>SelectMember(shown[(at+shown.Length-1)%shown.Length]));
                Short("NextMember","下一只",()=>SelectMember(shown[(at+1)%shown.Length]));
            }
        }
        private void DisplayMember(CompanionLoadout current)
        {
            string id=current.Individual;
            if(chapter<2&&dialog==null)
            {
                int sub=chapter==1?lesson:tab;
                Short("PrevPage","上一页",()=>Navigate(chapter,(sub+2)%3));
                Short("NextPage","下一页",()=>Navigate(chapter,(sub+1)%3));
            }
            var row=records[id];var growth=current.Growth!;string element=current.Abilities!.Element;
            bool equip=chapter==0&&tab==2;
            int position=TeamIndex(id);
            panel.Visible(Stage+"Equipment",equip);panel.Visible(Stage+"Badge",position>=0&&!equip);panel.Visible(Stage+"Lock",!equip);
            panel.Text(Stage+"Badge/Label","编队 "+(position+1));panel.Image(Stage+"Lock/Icon",row.Locked?"Mark4":"Mark5");
            Button(Stage+"Lock","MemberLock","锁定状态",()=>{
                var state=Read(ranks.GetAscension(Collection,Deployment,id));
                string title=state.Locked?"解除锁定":"锁定个体",op=Intent();
                Confirm(title,NameOf(id)+"\n锁定后不能作为归元材料，仍可培养和编队。",title,
                    ()=>Save(()=>ranks.SetIndividualLocked(Collection,id,state.IndividualRevision,!state.Locked,op),"锁定状态已保存。"));
            },!equip);
            panel.Rect(Stage+"Portrait",equip?147:53,equip?173:85,equip?206:394,equip?208:318);
            Portrait(Stage+"Portrait",id,equip?206:394,equip?208:318,true);
            for(int i=0;i<5;i++)panel.Text(Stage+"Star"+i,"★",i<row.Rank?"FFD77C":"6D6580");
            Element(Stage+"Element",element);panel.Text(Stage+"Name",NameOf(id));
            panel.Rect(Stage+"Name",x:60,width:380);
            panel.Rect(Stage+"Element",x:Math.Max(8,198-NameOf(id).Length*18));
            panel.Text(Stage+"Info","Lv. "+growth.Level+"　 │ 　资质 "+growth.Aptitude+"　 │　 "+SpiritArchive.Element(element)+"元素");
            panel.Text(Stage+"Points",growth.NextLevelExperience==0?"已满":growth.Experience+" / "+growth.NextLevelExperience);
            panel.Rect(Stage+"Progress",width:growth.NextLevelExperience==0?444:Math.Clamp((int)(444L*growth.Experience/growth.NextLevelExperience),0,444));
            ActionButton(Stage+"First","First",chapter==0?"培养":"查看属性",()=>Navigate(chapter==0?1:0));
            ActionButton(Stage+"Second","Second",chapter==0?(position<0?"加入编队":"调整编队"):chapter==1?"装配能力":"更换装备",
                ()=>{if(chapter==0)Navigate(3);else Navigate(0,chapter==1?1:2);});
        }
        private void Formation()
        {
            var team=roster!.Slots.ToArray();int origin=Array.IndexOf(team,selected),free=Array.IndexOf(team,null);
            panel.Text("Formation/Heading/Note",team.Count(id=>id!=null)+" / 6");
            for(int i=0;i<6;i++)
            {
                int n=i;string path="Formation/Seat"+i,key="Seat"+i;string? who=team.ElementAtOrDefault(i);
                Choose(path,seat==i);panel.Text(path+"/Badge/Number",(i+1).ToString());Portrait(path+"/Portrait",who,150,107,cornerWidth:13,cornerHeight:10);
                panel.Text(path+"/Name",NameOf(who));panel.Visible(path+"/Empty",who==null);
                panel.Text(path+"/Level",who!=null&&records.TryGetValue(who,out var member)?"Lv. "+member.Level+"　"+member.Rank+" 星":"");
                panel.Reorder(path,key,NameOf(who),"DefaultTeam",i<team.Length);
                commands[key]=()=>{
                    if(commandValue!=null)
                    {
                        int from=Array.FindIndex(team.Select((_,j)=>"Seat"+j).ToArray(),x=>x==commandValue);
                        if(from<0||team[from] is not string source||!records.ContainsKey(source))return;
                        SelectMember(source);
                    }
                    seat=TeamIndex(selected!)==n?-1:n;
                };
            }
            bool pending=seat>=0&&seat<team.Length&&seat!=origin;
            string? occupant=pending?team[seat]:null;
            string op=occupant==null?origin<0?"加入":"移动":origin<0?"替换":"交换";
            panel.Text("Formation/Hint/Info",pending?NameOf(selected)+"　"+op+(occupant==null?"至第 "+(seat+1)+" 位":"　"+NameOf(occupant)):
                origin<0?"选择一个位置加入编队，也可替换现有成员。":"当前在第 "+(origin+1)+" 位。选择空位移动，选择队友交换。");
            panel.Text("Formation/Hint/Note",pending&&occupant!=null&&origin<0?"原成员会留在仓库。":"支持拖动队内成员预览换位。");
            var revision=roster.Revision;string intent=Intent();
            void Apply()=>Save(()=>carry.SetRoster(Collection,null,revision,team,intent),"默认编队已保存，已有冒险不受影响。");
            ActionButton("Formation/Actions/Left","Leave",pending?"取消":"移出编队",()=>{
                if(pending)seat=-1;else{team[origin]=null;Apply();}
            },pending||origin>=0);
            ActionButton("Formation/Actions/Right","Place",pending?"确认"+op:origin<0?"加入空位":"移至空位",()=>{
                if(!pending){seat=free;return;}
                if(origin>=0)team[origin]=team[seat];
                team[seat]=selected;Apply();
            },pending||free>=0);
        }
    }
}
