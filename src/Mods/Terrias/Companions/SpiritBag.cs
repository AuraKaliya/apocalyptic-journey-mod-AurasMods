using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Content;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private const string Gold="FFE2A0",Ivory="FFF5E2",Muted="C0BFD6",Green="8DEBD5",Red="FFAA9C";
        private const string Pages="Pages/",Stage="Stage/",Ring=Stage+"Equipment/";
        private static readonly string[] Sections={"Attributes","Abilities","Equipment","Comparison"};
        private static readonly string[] Tabs={"属性","能力","装备"};
        private static readonly string[] Tones={"FF959C","FFCA83","ABC9FF","D5A0FC","8CE9D8"};
        private static string ElementColor(string key)=>key switch
        {
            "hydro"=>"7CEBFF","electro"=>"DBA4FF","geo"=>"FECE71","dendro"=>"B7F594",
            "pyro"=>"FF9981","cryo"=>"C0F3FF","anemo"=>"78EFCB",_=>Ivory
        };
        private bool jumpToSection;
        private PanelSheet panel=null!;
        private string pane="",head="",body="",actions="";
        private void Button(string path,string key,string title,Action run,bool enabled=true)
        {
            panel.Button(path,key,title,enabled);
            if(enabled)commands.Add(key,run);
        }
        private void Short(string key,string label,Action run)
        {
            panel.Shortcut(key,label);commands.Add(key,run);
        }
        private void Choose(string path,bool active,string tint="FFFFFF")=>
            panel.Image(path,active?"CandidateSelected":"Candidate",tint);
        private void Command(string path,bool primary)
        {
            panel.Image(path,primary?"SegmentSelected":"ButtonFace");
            panel.Image(path+"/Rim",primary?"PrimaryRim":"ButtonRim");
        }
        private void Element(string path,string value)=>panel.Image(path,SpiritArchive.Element(value)=="—"?"":value,pixelBorder:true);
        private void Scroll(string label,int y,int height,string variant="")
        {
            panel.Rect(body.TrimEnd('/'),height:height);
            string focus=Details?"":returnPath;
            panel.Scroll(pane,selected+"/"+pane+"/"+slot+"/"+page+"/"+variant,label,y,Comparing,focus,jumpToSection);
            jumpToSection=false;
            if(!Details)returnPath="";
        }
        private ViewComponent Draw(ScopeRef scope,CompanionLoadout? current)
        {
            panel=new PanelSheet("spiritbag.bundle","Assets/Terrias/GUI/SpiritBag/SpiritBag.prefab","Assets/SpiritBagPalette.asset");
            var portraits=new Dictionary<string,CharacterAppearance>();
            var cells=roster?.Slots??Array.Empty<string?>();
            var available=cells.OfType<string>().Where(profiles.ContainsKey).ToArray();
            int count=cells.Count(s=>s!=null);
            bool empty=current==null;
            if(current!=null&&tab!=1&&dev is not IEquipmentChangeApi)
            {
                Switch(current.Individual,1);
                message="当前版本不支持属性和装备预览。";
            }
            if(current!=null&&tab!=1)
            {
                if(tab==2&&inventory==null)
                {
                    var result=gear.GetInventory(Collection);
                    if(result.IsSuccess&&result.Value.Revision.Equals(roster!.Revision))inventory=result.Value;
                    else
                    {
                        Switch(current.Individual,0);
                        message="装备暂不可用，请重新点选装备。"+(result.IsSuccess?"收藏已更新。":result.Error.Message);
                    }
                }
                if(!bases.ContainsKey(current.Individual))
                {
                    var result=Changes.PreviewUnequipped(Collection,Deployment,current.Individual);
                    if(result.IsSuccess)bases.Add(current.Individual,result.Value);
                    else{Switch(current.Individual,1);message="属性暂不可用。"+result.Error.Message;}
                }
                if(rules==null)
                {
                    var registered=dev.GetRules(Collection);
                    if(registered.IsSuccess)rules=registered.Value.ToDictionary(r=>r.Id,r=>r.Rule,StringComparer.Ordinal);
                    else{Switch(current.Individual,1);message="装备规则暂不可用。"+registered.Error.Message;}
                }
            }
            string Caption(string? id)=>id==null?"空位":names.GetValueOrDefault(id,"资料不可用");
            void Portrait(string path,string key,string id,bool animate)
            {
                var member=people[id];
                var form=member.OriginalForm;
                var look=new CharacterAppearance(member.Definition,ResourceUse.SpiritPortrait,
                    animate?AppearanceMotion.Frames:AppearanceMotion.Still,form?.Variant,form?.Animation);
                portraits.Add(key,look);
                panel.Portrait(path,key,animate?tab==2?218:262:186,animate?tab==2?211:300:88);
            }
            panel.Image("Title/Icon","Bag");
            Button("Title/Close","Close","关闭",Close);
            Short("Back",Details?"返回":"关闭",Back);
            panel.Text("Team/Heading/Note",count+" / 6");
            for(int i=0;i<6;i++)
            {
                string? id=i<cells.Count?cells[i]:null;
                string key="Slot"+i,path="Team/"+key;
                bool active=id!=null&&id==selected;
                var profile=id==null?null:profiles.GetValueOrDefault(id);
                Choose(path,active);panel.Visible(path+"/Selected",active);
                panel.Visible(path+"/Badge",id!=null&&id==scheduled);
                panel.Text(path+"/Name",Caption(id),profile==null?Muted:active?Gold:Ivory);
                panel.Text(path+"/Level",profile==null?"":"Lv. "+profile.Growth!.Level);
                Element(path+"/Element",profile?.Abilities?.Element??"");
                if(profile!=null)Portrait(path+"/Portrait","Avatar"+i,id!,false);
                else panel.Image(path+"/Portrait","");
                Button(path,key,Caption(id),()=>Switch(id!,tab),profile!=null);
            }
            foreach(string key in new[]{"Stage","Pages","Separator"})panel.Visible(key,!empty);
            panel.Visible("Empty",empty);
            bool retry=roster==null||available.Length!=count;
            bool missing=lostSelection||scheduled!=null&&!profiles.ContainsKey(scheduled);
            panel.Visible("Title/Next",!empty||retry||missing);
            panel.Text("Footer/Keys",empty?"Esc　关闭":"←  →　切换精灵　　 Q  E　切换分页　　 Esc　"+(Details?"返回":"关闭"));
            if(missing)
            {
                panel.Text("Title/Next/Caption","出战失效");
                panel.Text("Title/Next/Name","取消出战");
                string cancel=Intent();
                Button("Title/Next","ClearUnavailable","取消失效的出战选择",()=>Deselect(scope,cancel),!Comparing);
            }
            else if(retry)
            {
                panel.Text("Title/Next/Caption","资料暂缺");
                panel.Text("Title/Next/Name","重新读取");
                Button("Title/Next","Retry","重新读取",ClearData);
            }
            else if(!empty)
            {
                panel.Text("Title/Next/Caption","下次出战");
                panel.Text("Title/Next/Name",scheduled==null?"未指定":Caption(scheduled));
                Button("Title/Next","Scheduled","查看下次出战精灵",()=>Switch(scheduled!,tab),scheduled!=null&&profiles.ContainsKey(scheduled));
            }
            if(current==null)
            {
                panel.Text("Empty/Title",retry?"精灵资料暂不可用":"本局尚未携带精灵");
                panel.Text("Empty/Hint",retry?"请重新读取，或关闭后返回地图。":"冒险中捕获的精灵会自动加入空位。");
                panel.Text("Footer/Hint",message.Length!=0?message:"本局携带 0 / 6");
                return ViewComponent.PanelWindow(panel,portraits,Close);
            }

            string who=current.Individual;
            int at=Array.IndexOf(available,who);
            if(available.Length>1)
            {
                Short("PrevMember","上一只",()=>Switch(available[(at+available.Length-1)%available.Length],tab));
                Short("NextMember","下一只",()=>Switch(available[(at+1)%available.Length],tab));
            }
            Short("PrevPage","上一页",()=>Switch(who,(tab+2)%3));
            Short("NextPage","下一页",()=>Switch(who,(tab+1)%3));
            var g=current.Growth!;string element=current.Abilities!.Element;
            panel.Visible(Stage+"Equipment",tab==2);
            panel.Rect(Stage+"Portrait",tab==2?153:22,tab==2?162:12,tab==2?226:488,tab==2?220:370);
            Portrait(Stage+"Portrait","Portrait",who,true);
            Element(Stage+"Element",element);
            panel.Text(Stage+"Name",names[who]);
            panel.Rect(Stage+"Name",x:64,width:404);
            panel.Rect(Stage+"Element",x:Math.Max(12,215-names[who].Length*18));
            panel.Text(Stage+"Info","Lv. "+g.Level+"　 │ 　资质 "+g.Aptitude+"　 │　 "+SpiritArchive.Element(element)+"元素");
            panel.Text(Stage+"Points",g.NextLevelExperience==0?"已满":g.Experience+" / "+g.NextLevelExperience);
            panel.Rect(Stage+"Progress",width:g.NextLevelExperience==0?468:Math.Clamp((int)(468L*g.Experience/g.NextLevelExperience),0,468));
            bool remove=scheduled==who;
            string title=remove?"取消出战":"设为出战",intent=Intent();
            Command(Stage+"Deploy",!remove);panel.Text(Stage+"Deploy/Label",title);
            Button(Stage+"Deploy",remove?"Deselect":"Select",title,()=>{
                if(remove)Deselect(scope,intent);
                else Commit(()=>dev.SelectDeployment(scope,Collection,who,intent),"已设为下次出战");
            },!Comparing);
            Detail(current);
            return ViewComponent.PanelWindow(panel,portraits,Close);
        }
        private void Detail(CompanionLoadout current)
        {
            string who=current.Individual;
            for(int j=0;j<3;j++)
            {
                int index=j;
                string path=Pages+"Tab"+j;
                Command(path,tab==j);panel.Image(path+"/Icon","Glyph"+(5+j));
                Button(path,Sections[j],Tabs[j],()=>Switch(who,index));
            }
            pane=Pages+Sections[edit.HasValue?3:tab];
            head=pane+"/Header/";actions=pane+"/Actions/";body=pane+"/Scroll/Viewport/Content/";
            foreach(string name in Sections)panel.Visible(Pages+name,Pages+name==pane);
            panel.Visible(actions+"Back",Comparing||stat>=0);
            panel.Visible(actions+"Apply",Comparing);
            panel.Visible(actions+"Count",!Comparing&&stat<0);
            if(Comparing||stat>=0)
            {
                panel.Text(actions+"Back/Label",stat>=0?"返回本源图":"取消");
                Button(actions+"Back","Cancel","返回",Back);
            }
            string hint=Comparing?"确认后保存到当前精灵，下次出战生效":
                tab==0?"点选上方出战属性，查看数值来源":tab==1?"点选意图或被动查看详情，只能装配已学能力":"选择部位后，点选装备格查看穿戴效果";
            if(tab==1)Abilities(current.Abilities!,ref hint);
            else
            {
                var basis=bases[who];
                panel.Text(actions+"Count","已穿戴  "+current.Equipment.Count+" / 5");
                if(tab==0)Attributes(current,basis);
                else Equipment(current,basis);
            }
            panel.Text("Footer/Hint",message.Length==0?hint:message,message.Length==0?Muted:Gold);
        }
    }
}
