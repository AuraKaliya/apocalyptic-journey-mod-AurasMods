#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    [ExecuteAlways]
    public sealed class SpiritBagPreview:SpiritDetailPreview
    {
        public enum View { Attributes, Sources, Attack, AttackSources, Abilities, PassiveDetail, Intent, EmptySlot,
            Passive, CatAbilities, Equipment, GearTotals, Compare, Changes, Empty, CatEquipment }
        public View sample;
        protected override void Rebuild()=>Draw(sample);
        public void Draw(View view)
        {
            Prepare();
            empty=view==View.Empty;
            member=slot=tab=sheet=0;next=1;ResetPreview();
            switch(view)
            {
                case View.Attack:case View.AttackSources:stat=1;break;
                case View.Abilities:case View.PassiveDetail:tab=1;break;
                case View.Intent:tab=1;mode="Intent";edit=0;pick=6;break;
                case View.EmptySlot:member=1;tab=1;mode="Intent";edit=2;pick=8;break;
                case View.Passive:member=2;tab=1;mode="Passive";pick=2;break;
                case View.CatAbilities:member=1;tab=1;break;
                case View.Equipment:case View.GearTotals:tab=2;break;
                case View.CatEquipment:member=1;tab=2;break;
                case View.Compare:case View.Changes:tab=2;mode="Gear";pick=10;break;
            }
            window.gameObject.SetActive(true);
            Paint();
            if(view is View.AttackSources or View.Sources or View.PassiveDetail or View.Changes or View.GearTotals or View.EmptySlot)Jump(true);
        }
        protected override void Paint(float position=1)
        {
            BeginPaint();
            var team=At(window,"Team");
            Write(team,"Heading/Note",empty?"0 / 6":data.spirits.Length+" / 6");
            for(int i=0;i<6;i++)
            {
                int id=i;string key="Slot"+i;
                var tile=At(team,key);
                bool filled=!empty&&id<data.spirits.Length;
                Select(team,key,filled&&member==i);
                Active(tile,"Selected",filled&&i==member);Active(tile,"Badge",filled&&i==next);
                Click(team,key,()=>Switch(id,tab),filled);
                Write(tile,"Name",filled?data.spirits[i].name:"空位",!filled?Muted:i==member?Gold:Ivory);
                Write(tile,"Level",filled?"Lv. "+data.spirits[i].level:"");
                if(filled)
                {
                    Show(tile,"Portrait",Idle(data.spirits[i],1));
                    ShowElement(tile,"Element",Element(ElementOf(data.spirits[i])));
                }
                else {Show(tile,"Portrait",null);Show(tile,"Element",null);}
            }
            Active(window,"Stage",!empty);Active(window,"Pages",!empty);Active(window,"Empty",empty);
            Active(window,"Separator",!empty);Active(window,"Title/Next",!empty);
            Click(window,"Title/Close",Close);
            Write(window,"Footer/Keys",empty?"Esc　关闭":"←  →　切换精灵　　 Q  E　切换分页　　 Esc　"+(mode==null&&stat<0&&expanded<0?"关闭":"返回"));
            Write(window,"Footer/Hint",empty?"本局携带 0 / 6":mode!=null?"确认后保存到当前精灵，下次出战生效":
                tab==0?"点选上方出战属性，查看数值来源":tab==1?"点选意图或被动查看详情，只能装配已学能力":"选择部位后，点选装备格查看穿戴效果");
            if(empty){scroll=null;return;}
            Write(window,"Title/Next/Name",next<0?"未指定":data.spirits[next].name);
            Click(window,"Title/Next",()=>Switch(next,tab),next>=0);
            var s=Current;var stage=At(window,"Stage");
            Portrait(stage,s);
            var title=Write(stage,"Name",s.name);
            int element=ElementOf(s);
            var emblem=ShowElement(stage,"Element",Element(element));
            emblem.rectTransform.anchoredPosition=new Vector2(266-title.preferredWidth/2-51,-451);
            Write(stage,"Info","Lv. "+s.level+"　 │ 　资质 "+s.aptitude+"　 │　 "+Elements[element]+"元素");
            int n=s.level-1;Write(stage,"Points",s.xp+" / "+(20+2*n+n*n/24));
            At(stage,"Progress").sizeDelta=new Vector2(468f*s.xp/(20+2*n+n*n/24),8);
            Write(stage,"Deploy/Label",next==member?"取消出战":"设为出战");Command(stage,"Deploy",next!=member);
            Click(stage,"Deploy",()=>{next=next==member?-1:member;Paint(Position);});
            Active(stage,"Equipment",tab==2);
            PaintDetail(position);
        }
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            if(!window.gameObject.activeSelf)
            {
                if(Input.GetKeyDown(KeyCode.Escape)){window.gameObject.SetActive(true);Paint();}
                return;
            }
            if(Input.GetKeyDown(KeyCode.Escape)){Back();return;}
            if(empty)return;
            if(Input.GetKeyDown(KeyCode.Q))Switch(member,(tab+2)%3);
            if(Input.GetKeyDown(KeyCode.E))Switch(member,(tab+1)%3);
            int count=data.spirits.Length;
            if(Input.GetKeyDown(KeyCode.LeftArrow))Switch((member+count-1)%count,tab);
            if(Input.GetKeyDown(KeyCode.RightArrow))Switch((member+1)%count,tab);
            if(Input.GetKeyDown(KeyCode.Home))Jump(false);
            if(Input.GetKeyDown(KeyCode.End))Jump(true,true);
            if(Input.GetKeyDown(KeyCode.PageDown)||Input.GetKeyDown(KeyCode.PageUp))
            {
                float page=scroll.viewport.rect.height/Mathf.Max(1,scroll.content.rect.height-scroll.viewport.rect.height);
                scroll.verticalNormalizedPosition=Mathf.Clamp01(Position+(Input.GetKeyDown(KeyCode.PageUp)?page:-page));
            }
            Animate();
        }
    }
}
#endif
