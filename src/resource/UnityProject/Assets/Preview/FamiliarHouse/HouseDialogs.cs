#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class FamiliarHousePreview
    {
        RectTransform ShowDialog(string key)
        {
            if(dialog==null)priorFocus=EventSystem.current?.currentSelectedGameObject;
            foreach(var g in underlay)g.interactable=false;
            dialog=key;
            overlay.gameObject.SetActive(true);
            foreach(Transform child in overlay)child.gameObject.SetActive(child.name==key||child.name=="Shade");
            var pane=At(overlay,key);
            if(Application.isPlaying&&EventSystem.current)EventSystem.current.SetSelectedGameObject(At(pane,"Close").gameObject);
            return pane;
        }
        void Dismiss()
        {
            submitFrame=-1;
            dialog=null;
            overlay.gameObject.SetActive(false);
            foreach(var g in underlay)g.interactable=true;
            if(Application.isPlaying&&EventSystem.current)EventSystem.current.SetSelectedGameObject(
                priorFocus&&priorFocus.activeInHierarchy?priorFocus:null);
            priorFocus=null;
        }
        void Options(bool sorting)
        {
            var r=ShowDialog("Options");
            Write(r,"Title",sorting?"使魔排序":"筛选使魔");
            for(int i=0;i<4;i++)
            {
                int index=i;string id="Option"+i;
                Write(r,id+"/Label",(sorting?Order:Filters)[i]);Command(r,id,i==(sorting?sort:filter));
                Click(r,id,()=>{if(sorting)sort=index;else filter=index;Dismiss();Paint();});
            }
        }
        void Portrait()
        {
            var p=ShowDialog("Portrait");var m=selected;
            Glow(At(p,"Stage/Interior"),m);
            Show(p,"Stage/Art",PortraitOf(m));Write(p,"Name",m.nickname);
            Write(p,"Info",(m.nickname==m.species?"":m.species+"　·　")+Stats(m));
            Write(p,"Story",m.story);
            Show(p,"Trait/Icon",Icon(m.icon));Write(p,"Trait/Name",m.trait);Effect(p,"Trait/Description",m.description);
        }
        RectTransform Prompt(string title,string headline,string sub,Sprite icon,string confirm,Action apply,
            string body=null,bool danger=false)
        {
            var p=ShowDialog("Prompt");
            bool edit=body==null;
            Write(p,"Title",title);Write(p,"Heading",headline);Write(p,"Sub",sub);
            Show(p,"Icon",icon);
            Active(p,"Input",edit);Active(p,"Help",edit);Active(p,"Warning",danger);
            Active(p,"Body",!edit);
            if(body!=null)Effect(p,"Body",body);
            Write(p,"Cancel/Label",danger?"再想想":edit?"取消":"返回");
            Write(p,"Apply/Label",confirm);
            Click(p,"Cancel",Dismiss);Click(p,"Apply",apply);
            return p;
        }
        void Rename()
        {
            var m=selected;
            Prompt("修改名字",m.species,"使魔种族",PortraitOf(m),"保存名字",SaveNickname);
            rename.SetTextWithoutNotify(m.nickname);CheckNickname(rename.text);
            if(Application.isPlaying)rename.ActivateInputField();
        }
        void CheckNickname(string value)
        {
            string name=value.Trim();
            bool valid=name.Length>0&&name.Length<=24&&!name.Any(char.IsControl);
            Write(overlay,"Prompt/Help",(valid?"最多 24 个字符":"请输入有效名字")+"　　　 "+value.Length+" / 24",valid?Muted:Red);
            At(overlay,"Prompt/Apply").GetComponent<Button>().interactable=valid&&selected.nickname!=name;
        }
        void SaveNickname()
        {
            if(dialog!="Prompt"||!rename.gameObject.activeInHierarchy||!At(overlay,"Prompt/Apply").GetComponent<Button>().interactable)return;
            selected.nickname=rename.text.Trim();Finish();
        }
        void Explain(Trait t)=>Prompt("祝福详情",t.name,t.Kind+"祝福 · "+t.tier+" 阶",Icon(t.iconPath),
            "祝福图鉴",()=>GuideAt(t),t.description);
        void Ask()
        {
            var m=selected;
            if(!m.Pending||option<0||option>=m.choices.Length)return;
            var b=byId[m.choices[option]];
            Prompt("确认选择",b.name,m.nickname+"  ·  "+Level(2*m.owned.Length+2)+" "+TypeOf(m.owned.Length),
                Icon(b.iconPath),"确认获得",()=>{
                    if(m!=selected||!m.choices.Contains(b.id))return;
                    m.owned=m.owned.Append(b.id).ToArray();m.choices=Array.Empty<string>();
                    option=-1;stage=Math.Min(3,m.owned.Length);Finish();
                },b.description,true);
        }
        void Finish()
        {
            Dismiss();Paint(true);
        }
        void Restart()
        {
            if(!selected.Ready)return;
            var p=ShowDialog("Restart");
            Show(p,"Portrait",PortraitOf(selected));Write(p,"Name",selected.nickname);Write(p,"Info",Stats(selected));
            Owned(p,false);Click(p,"Cancel",Dismiss);Click(p,"Apply",NewRound);
        }
        void NewRound()
        {
            var m=selected;
            if(!m.Ready)return;
            m.past=m.past.Append(new Round{aptitude=m.aptitude,blessings=m.owned}).ToArray();
            m.level=1;m.experience=0;m.owned=Array.Empty<string>();m.aptitude=m.afterRebirth;
            chapter=1;stage=0;option=-1;Finish();
        }
        void History()
        {
            var p=ShowDialog("History");
            var m=selected;
            Show(p,"Portrait",PortraitOf(m));FitName(p,"Name",m.nickname,Gold);
            Active(p,"Empty",m.past.Length==0);Active(p,"Record",m.past.Length>0);
            var rounds=At(p,"Rounds/Scroll").GetComponent<ScrollRect>();
            var list=rounds.content;
            var first=At(list,"Round0");
            float step=first.anchoredPosition.y-At(list,"Round1").anchoredPosition.y;
            while(list.childCount<m.past.Length)
            {
                int slot=list.childCount;
                var row=Instantiate(first,list,false);
                row.name="Round"+slot;
                row.anchoredPosition=first.anchoredPosition-Vector2.up*step*slot;
                var caption=At(row,"Label");
                captions[caption]=caption.GetComponentInChildren<Text>(true);
            }
            Height(list,m.past.Length*step);rounds.verticalNormalizedPosition=1;
            FitScroll(rounds);
            for(int j=0;j<list.childCount;j++)
            {
                int k=m.past.Length-1-j;string key="Round"+j;
                Active(rounds.content,key,k>=0);
                if(k<0)continue;
                Write(rounds.content,key+"/Label",Turn(k+1));
                Click(rounds.content,key,()=>Record(k));
            }
            if(m.past.Length>0)Record(m.past.Length-1);
        }
        void Record(int index)
        {
            var list=At(overlay,"History/Rounds/Scroll/Viewport/Content");
            for(int j=0;j<selected.past.Length;j++)Command(list,"Round"+j,selected.past.Length-1-j==index);
            var record=selected.past[index];var p=At(overlay,"History/Record");
            Write(p,"Heading/Title",Turn(index+1));
            Write(p,"Heading/Note","Lv. 10　　 资质 "+record.aptitude);
            for(int j=0;j<4;j++)
            {
                var b=byId[record.blessings[j]];var r=At(p,"Entry"+j);
                Show(r,"Icon",Icon(b.iconPath));Write(r,"Name",b.name);
                Write(r,"Kind",Level(j*2+2)+" · "+TypeOf(j));Effect(r,"Effect",b.description);
            }
        }
        bool only;
        int kind;
        Trait reading;
        void Guide()=>GuideAt(null);
        void GuideAt(Trait trait)
        {
            var p=ShowDialog("Guide");
            kind=0;only=false;lookup.SetTextWithoutNotify("");
            reading=trait??(selected.owned.Length>0?byId[selected.owned[0]]:table.blessings[0]);
            for(int i=0;i<3;i++)
            {
                int index=i;
                Click(p,"Kind"+i,()=>{kind=index;DrawGuide(true);});
            }
            Click(p,"Species",()=>{only=!only;DrawGuide(true);});
            DrawGuide(true);
        }
        void DrawGuide(bool jump)
        {
            if(dialog!="Guide")return;
            var p=At(overlay,"Guide");
            for(int j=0;j<3;j++)Command(p,"Kind"+j,kind==j);
            Command(p,"Species",only);IconLabel(p,"Species","仅看本种族",only?12:6);
            var view=At(p,"List/Scroll").GetComponent<ScrollRect>();
            string term=lookup.text.Trim();
            Active(p,"Search/Clear",term.Length>0);
            var entries=table.blessings.Where(t=>(kind==0||(kind==1)==t.Growth)&&(!only||Matches(t,selected))&&
                (t.name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||t.description.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            if(!entries.Contains(reading))reading=entries.FirstOrDefault();
            Active(p,"List/Empty",reading==null);
            Write(p,"Info/Heading/Note","共 "+entries.Length+" 项");
            Active(p,"Info/Details",reading!=null);
            int n=entries.Length;
            Height(view.content,Math.Max(1,((n+4)/5)*158));
            FitScroll(view);
            for(int i=0;i<47;i++)
            {
                string id="Item"+i;var body=view.content;
                Active(body,id,i<n);
                if(i>=n)continue;
                var b=entries[i];
                Show(body,id+"/Icon",Icon(b.iconPath));
                Show(body,id+"/Tick",selected.owned.Contains(b.id)?Mark(12):null);
                Write(body,id+"/Name",b.name);
                Select(body,id,b==reading);
                Click(body,id,()=>{reading=b;DrawGuide(false);});
            }
            if(jump)
            {
                view.StopMovement();
                float y=Mathf.Max(0,Array.IndexOf(entries,reading)/5-2)*158;
                view.verticalNormalizedPosition=1-Mathf.Clamp01(y/Mathf.Max(1,view.content.rect.height-view.viewport.rect.height));
            }
            if(reading==null)return;
            var details=At(p,"Info/Details");
            Show(details,"Icon",Icon(reading.iconPath));Write(details,"Kind",reading.Kind+"祝福 · "+reading.tier+" 阶");
            Write(details,"Name",reading.name);Effect(details,"Text",reading.description);
            Show(details,"Portrait",PortraitOf(selected));FitName(details,"Owner",selected.nickname,Ivory);
            bool ok=Matches(reading,selected);
            Write(details,"State",selected.owned.Contains(reading.id)?"本轮已获得":ok?"符合种族条件":"不符合当前种族条件",ok?Green:Red);
        }
    }
}
#endif
