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
        private static (string Label,string Icon,string Tone) TypeOf(CompanionAbilityDescription? skill)=>skill?.IntentType switch
        {
            "Attack"=>("攻击","攻击","FFB28C"),"Interference"=>("干扰","给与异常","DEB1FF"),
            "Defense"=>("防御","防御","9DD7FF"),"Recovery"=>("回复","强化",Green),
            "Support"=>("支援","强化",Green),_=>("能力","",Gold)
        };
        private void Seal(string parent,CompanionAbilityDescription? skill)
        {
            panel.Image(parent+"Seal","Medallion","FFFFFF");
            string icon=TypeOf(skill).Icon;
            if(icon.Length==0)panel.Image(parent+"Seal/Icon",skill==null?"":"Glyph8");
            else panel.Resource(parent+"Seal/Icon","Icon/ActionIcon/"+icon);
        }
        private static string Cost(CompanionAbilityDescription? ability)=>ability==null||ability.IntentType.Length==0?
            "":"魔能 "+ability.Cost+"　  冷却 "+ability.Cooldown;
        private static string Effect(CompanionAbilityDescription? ability)=>SpiritPanelText.Description(ability?.Description);
        private static int Lines(string text,int columns)=>text.Split('\n').Sum(s=>Math.Max(1,(s.Length+columns-1)/columns));

        private void Abilities(CompanionTrainingView model,ref string hint)
        {
            var effects=model.Abilities.ToDictionary(a=>a.Id,StringComparer.Ordinal);
            var passive=effects.GetValueOrDefault(model.Passive);
            var other=model.LearnedPassives.Where(k=>k!=model.Passive&&effects.GetValueOrDefault(k)?.Available==true).ToArray();
            void Preview(int index,string source)
            {
                Cancel();edit=index;returnPath=source;
            }
            if(!edit.HasValue)
            {
                panel.Text(head+"Element/Name",SpiritArchive.Element(model.Element)+"元素",ElementColor(model.Element));
                Element(head+"Element/Icon",model.Element);
                panel.Text(head+"Passive/Name",passive?.Name??"被动暂不可用");
                panel.Text(head+"Passive/Arrow",other.Length>0?"›":"↓");
                Seal(head+"Passive/",passive);
                Button(head+"Passive","Passive","当前被动",()=>{
                    if(other.Length==0)jumpToSection=true;else Preview(-1,head+"Passive");
                });
                panel.Text(actions+"Count","已装配意图  "+model.EquippedIntents.Count+" / 3");
                for(int i=0;i<3;i++)
                {
                    int position=i;
                    var skill=i<model.EquippedIntents.Count?effects.GetValueOrDefault(model.EquippedIntents[i]):null;
                    bool next=i==model.EquippedIntents.Count;
                    string key="Intent"+i,path=body+key+"/";
                    var kind=TypeOf(skill);
                    panel.Text(path+"Index",new[]{"Ⅰ","Ⅱ","Ⅲ"}[i]);
                    panel.Text(path+"Kind",skill==null?"空位":kind.Label,kind.Tone);
                    panel.Text(path+"Name",skill?.Name??(next?"选择意图":"空位"));
                    panel.Text(path+"Effect",skill!=null?Effect(skill):next?"从已学意图中装配":"请先装配前一格");
                    panel.Text(path+"Cost",Cost(skill));
                    Seal(path,skill);
                    Button(body+key,key,skill?.Name??"装配意图",()=>Preview(position,body+key),skill!=null||next);
                }
                string note=Effect(passive);
                int height=Math.Max(135,Lines(note,21)*28+65);
                panel.Rect(body+"Passive",height:height);
                panel.Rect(body+"Passive/Effect",height:height-56);
                panel.Text(body+"Passive/Name",passive?.Name??"被动暂不可用");
                panel.Text(body+"Passive/Effect",note);
                Seal(body+"Passive/",passive);
                Button(body+"Passive","PassiveDetail","更换被动",()=>Preview(-1,body+"Passive"),other.Length>0);
                Scroll("查看被动效果",385,442+height);
                return;
            }

            int index=edit.Value;
            bool intent=index>=0;
            string? old=intent?model.EquippedIntents.ElementAtOrDefault(index):model.Passive;
            var ids=intent?model.LearnedIntents.Where(k=>(!model.EquippedIntents.Contains(k)||warehouse&&old!=null&&k!=old)&&effects.GetValueOrDefault(k)?.Available==true).ToArray():other;
            bool none=ids.Length==0;
            if(none)
            {
                hint=intent?"暂无其他可装配的已学意图":"暂无其他可装配的已学被动";
                panel.Visible(actions+"Apply",false);panel.Text(actions+"Back/Label","返回");
            }
            int cols=intent?2:3,rowHeight=intent?104:175;
            int top=54+rowHeight*((ids.Length+cols-1)/cols);
            panel.Text(body+"Heading/Title",intent?"可选意图":"可选被动");
            panel.Text(body+"Heading/Note",ids.Length+" 项");
            for(int i=0;i<Math.Max(6,ids.Length);i++)
            {
                if(i<6)
                {
                    panel.Visible(body+"Candidate"+i,intent&&i<ids.Length);
                    panel.Visible(body+"Badge"+i,!intent&&i<ids.Length);
                }
                if(i>=ids.Length)continue;
                string id=ids[i],prefix=body+(intent?"Candidate":"Badge"),path=prefix+i;
                var skill=effects[id];
                if(i>=6)panel.Repeat(path,prefix+"0",i%cols*(intent?300:200),50+i/cols*rowHeight);
                Choose(path,candidate==id);
                panel.Visible(path+"/Check",candidate==id);
                Seal(path+"/",skill);
                panel.Text(path+"/Name",skill.Name,TypeOf(skill).Tone);
                int occupied=intent?model.EquippedIntents.ToList().IndexOf(id):-1;
                panel.Text(path+"/Cost",occupied<0?Cost(skill):"与意图 "+(occupied+1)+" 互换");
                Button(path,"Pick"+i,skill.Name,()=>candidate=id);
            }
            int box=145;
            panel.Rect(body+"Compare",y:top);
            panel.Visible(body+"Compare/Side1",!none);
            panel.Text(body+"Compare/Heading/Title",none?"当前效果":"效果对比");
            for(int i=0;i<2;i++)
            {
                string? key=i==0?old:candidate;
                var skill=key==null?null:effects.GetValueOrDefault(key);
                string label=i==0?"当前":"候选",h=head+"Skill"+i+"/",side=body+"Compare/Side"+i+"/";
                string tone=skill!=null?TypeOf(skill).Tone:Muted;
                Choose(head+"Skill"+i,i==1&&skill!=null);
                panel.Text(h+"Caption",i==1&&none?"装配状态":label+" · "+(intent?"意图 "+(index+1):"被动"));
                panel.Text(h+"Name",skill?.Name??(i==0?"空位":none?"暂无其他已学能力":"点选下方候选"),tone);
                panel.Text(h+"Cost",Cost(skill));Seal(h,skill);
                panel.Text(side+"Label",label+"  "+(skill?.Name??(i==0?"空位":"待选择")),tone);
                string note=skill!=null?Effect(skill):i==0?"这个位置尚未装配。":"点选上方候选查看效果。";
                if(note.Length>22)note=note.Replace("；","；\n");
                panel.Text(side+"Effect",note);
                panel.Tint(side+"Accent",tone);
                box=Math.Max(box,Lines(note,12)*27+62);
            }
            for(int i=0;i<2;i++)
            {
                string side=body+"Compare/Side"+i;
                panel.Rect(side,height:box);panel.Rect(side+"/Accent",height:box);panel.Rect(side+"/Effect",height:box-50);
            }
            panel.Text(actions+"Note",none?"":candidate==null?"尚未选择":old==null?"装配到空位":"下次出战生效");
            if(!none)
            {
                string? choice=candidate;string op=Intent();
                panel.Text(actions+"Apply/Label",old==null?"确认装配":"确认更换");
                Button(actions+"Apply","Apply","确认装配",()=>Commit(()=>intent?
                    training.EquipIntent(Collection,model.Individual,model.Revision,index,choice!,op):
                    training.EquipPassive(Collection,model.Individual,model.Revision,choice!,op),"装配已保存，下次出战生效。"),
                    choice!=null&&ids.Contains(choice));
            }
            Scroll("查看效果对比",top,top+55+box,"edit"+index);
        }
    }
}
