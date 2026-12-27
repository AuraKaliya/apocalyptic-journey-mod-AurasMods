#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class FamiliarHousePreview
    {
        // Highlight authored effects only. Nicknames remain plain text.
        void Effect(Transform owner,string path,string value)
        {
            var t=Write(owner,path,value);
            t.supportRichText=true;
            var settings=t.GetGenerationSettings(t.rectTransform.rect.size);
            settings.richText=false;
            // Avoid splitting a named effect at the edge of a line in the editor's local font.
            var gen=t.cachedTextGenerator;
            while(gen.Populate(value,settings))
            {
                int at=-1;
                for(int j=1;j<gen.lineCount;j++)
                {
                    int pos=gen.lines[j].startCharIdx;
                    if(pos<=0||pos>value.Length)continue;
                    int open=value.LastIndexOf('「',pos-1);
                    if(open>0&&value[open-1]!='\n'&&value.LastIndexOf('」',pos-1)<open)
                    {at=open;break;}
                }
                if(at<0)break;
                value=value.Insert(at,"\n");
            }
            t.text=Regex.Replace(value,@"「[^」]*」|\d+(?:/\d+)?%?",m=>
                "<color="+(m.Value[0]=='「'?"#FFE29C":"#97EDE9")+">"+m.Value+"</color>");
        }
        void Detail()
        {
            var body=scroll.content;
            FitScroll(scroll);
            scroll.StopMovement();scroll.verticalNormalizedPosition=1;
            var m=selected;
            bool compact=chapter>1;
            Active(body,"Profile",!compact);Active(body,"Summary",compact);
            var header=At(body,compact?"Summary":"Profile");
            Show(header,"Portrait/Art",PortraitOf(m));
            Glow(At(header,"Background"),m);
            Show(header,"Background/Fade",Fade()).preserveAspect=false;
            Click(header,"Portrait",Portrait);
            FitName(header,"Name",m.nickname,Gold);
            var edit=At(header,"Edit");
            var name=At(header,"Name");
            edit.anchoredPosition=new Vector2(name.anchoredPosition.x+Mathf.Min(name.rect.width,
                captions[name].text.Length*captions[name].resizeTextMaxSize)+15,edit.anchoredPosition.y);
            Show(edit,"Icon",Mark(10));Click(header,"Edit",Rename);
            Write(header,"Species",m.nickname!=m.species?"种族　"+m.species:"");
            Write(header,"Level",Level(m.level));Write(header,"Aptitude","资质 "+m.aptitude);
            Write(header,"Round",RoundName(m));
            if(!compact)
            {
                Write(header,"Points",m.level==10?"已满级":m.experience+" / "+m.Required);
                At(header,"Progress").SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    m.level==10?363:363f*Mathf.Clamp01((float)m.experience/m.Required));
            }
            foreach(string page in Tabs)Active(body,page,page==Tabs[chapter]);
            var pane=At(body,Tabs[chapter]);
            if(chapter==0)
            {
                Show(pane,"TraitIcon",Icon(m.icon));Write(pane,"TraitName",m.trait);Effect(pane,"Description",m.description);
                Click(pane,"Trait/More",Portrait);
                Write(pane,"Current/Note","已获   "+m.owned.Length+" / 4");
                Nodes(pane,false);
            }
            if(chapter==1)Nodes(pane,true);
            if(chapter==2)Blessings(pane);
            if(chapter==3)Rebirth(pane);
            if(chapter==3)Primary("确认重生",3,Restart,m.Ready);
            else if(chapter==2&&m.Pending)Primary("确认选择",12,Ask,option>=0);
            else if(chapter==1&&stage<m.owned.Length)Primary("查看祝福",2,()=>Explain(byId[m.owned[stage]]));
            else if(m.Pending)Primary("选择"+TypeOf(m.owned.Length),2,()=>Open(2));
            else if(m.Ready)Primary("查看重生",3,()=>Open(3));
            else if(chapter==1)Primary("查看本轮祝福",2,()=>Open(2));
            else Primary("查看成长",1,()=>Open(1));
        }
        static void FitScroll(ScrollRect view)
        {
            // AutoHide runs in Play mode only. Keep the same result in the Inspector and captures.
            bool overflow=view.content.rect.height>view.viewport.rect.height+1;
            view.verticalScrollbar.gameObject.SetActive(overflow);
        }
        void Primary(string text,int glyph,Action action,bool enabled=true)
        {
            var row=At(detail,"Actions");IconLabel(row,"Primary",text,glyph);
            Click(row,"Primary",action,enabled);
            At(row,"Primary/Label").GetComponentInChildren<Text>(true).color=enabled?Gold:Muted;
            Command(row,"Primary",enabled);
        }
        void Nodes(Transform p,bool growth)
        {
            var m=selected;
            var route=At(p,"Route");
            for(int i=0;i<4;i++)
            {
                int index=i;
                var t=i<m.owned.Length?byId[m.owned[i]]:null;
                bool wait=i==m.owned.Length&&m.Pending,lit=growth?stage==i:wait;
                var node=At(route,"Node"+i);
                Show(node,"Base",Seal());
                Show(node,"Glow",lit?Light():null).color=Hue("F6BE7380");
                Show(node,"Highlight",lit?Seal(true):null);
                Show(node,"Icon",t!=null?Icon(t.iconPath):Mark(wait?13:11)).color=t!=null?Color.white:wait?Gold:Muted;
                At(node,"Icon").localScale=Vector3.one*(t!=null?1:wait?.72f:.55f);
                Active(node,"Final",i==3);
                Write(node,"Label",t?.name??(wait?"待选择":TypeOf(i)),lit?Gold:t!=null?Ivory:Muted);
                Write(node,"Note",Level(2*i+2)+(i==3?" · 最终":""));
                Click(route,"Node"+i,()=>{
                    if(growth){stage=index;Detail();}
                    else if(t!=null)Explain(t);
                    else if(wait)Open(2);
                    else {Open(1);stage=index;Detail();}
                });
            }
            if(!growth)return;
            Write(p,"Milestone/Note","普通战斗胜利    经验 +3",Gold);
            bool has=stage<m.owned.Length,pending=stage==m.owned.Length&&m.Pending;
            int lv=2+2*stage;
            Write(p,"Info/Title",Level(lv)+"　"+TypeOf(stage));
            Write(p,"Info/State",has?"已获得":pending?"待选择":"尚未获得",has?Green:pending?Gold:Muted);
            var trait=has?byId[m.owned[stage]]:null;
            Effect(p,"Info/Text",has?trait.name+"　"+trait.description:
                "达到 "+Level(lv)+" 后，从 "+(m.aptitude>=70?3:2)+" 项"+TypeOf(stage)+"中选择 1 项。"+
                (pending?"本次候选已确定。":stage==0?"":"需依次完成前面的选择。"));
            Write(p,"Next",m.level==10?"已达到最高等级":"距 "+Level(m.level+1)+" 还需 "+(m.Required-m.experience)+" 经验");
        }
        void Owned(Transform p,bool interactive)
        {
            var m=selected;
            for(int i=0;i<4;i++)
            {
                string key="Owned"+i;Active(p,key,i<m.owned.Length);
                if(i>=m.owned.Length)continue;
                var b=byId[m.owned[i]];
                Show(p,key+"/Icon",Icon(b.iconPath));Write(p,key+"/Name",b.name);
                if(interactive)Click(p,key,()=>Explain(b));
            }
        }
        void Blessings(Transform p)
        {
            var m=selected;int n=m.owned.Length;
            Write(p,"Current/Note",n+" / 4");
            Active(p,"None",n==0);Owned(p,true);
            Write(p,"Pending/Title",m.Pending?"待选 · "+Level(2*n+2)+" "+TypeOf(n):n==4?"本轮选择已完成":"下一次选择");
            Write(p,"Pending/Note",m.Pending?m.choices.Length+" 选 1":"",Gold);
            Active(p,"Empty",!m.Pending);
            if(!m.Pending)
            {
                Show(p,"Empty/Icon",Mark(n==4?2:11));
                Write(p,"Empty/Title",n==4?"本轮四项祝福已集齐":Level(2*n+2)+" 解锁"+TypeOf(n));
                Write(p,"Empty/Note",m.Ready?"可以开始新的轮次":"随使魔参加普通战斗，胜利后可积累经验");
            }
            for(int i=0;i<3;i++)
            {
                string key="Choice"+i;int index=i;
                Active(p,key,i<m.choices.Length);
                if(i>=m.choices.Length)continue;
                var trait=byId[m.choices[i]];
                var item=At(p,key);bool on=option==i;
                Y(item,(m.choices.Length==2?224+i*139:191+i*113));
                Select(p,key,on);
                Show(item,"Icon",Icon(trait.iconPath));
                Write(item,"Name",trait.name);Effect(item,"Text",trait.description);
                Write(item,"Category",trait.Growth?trait.tier+" 阶":trait.Kind);
                Show(item,"Ring",Ball(on));
                Show(item,"Tick",on?Check():null);
                Click(p,key,()=>{option=index;Detail();});
            }
        }
        void Rebirth(Transform p)
        {
            var m=selected;
            Write(p,"Requirement/Note",m.Ready?"已满足全部条件":"尚未满足",m.Ready?Green:Muted);
            Write(p,"Changes/Note","保留名字与往轮历程");
            int[] have={m.level,Math.Min(3,m.owned.Length),m.owned.Length==4?1:0},need={10,3,1};
            for(int i=0;i<3;i++)
            {
                var box=At(p,"Condition"+i);bool done=have[i]==need[i];
                Show(box,"Icon",Mark(done?12:11));
                Write(box,"Count",have[i]+" / "+need[i],done?Green:Muted);
                box.GetComponent<Image>().color=done?Hue("9BF4E6"):Color.white;
            }
            string[] before={RoundName(m),Level(m.level)+"   "+m.experience+" 经验",m.aptitude.ToString(),m.owned.Length+" 项"};
            string[] after={Turn(m.past.Length+2),"Lv. 1   0 经验","重新确定","全部清除"};
            for(int i=0;i<4;i++)
            {
                Write(p,"Field"+i+"/Before",before[i]);Write(p,"Field"+i+"/After",after[i]);
            }
        }
    }
}
#endif
