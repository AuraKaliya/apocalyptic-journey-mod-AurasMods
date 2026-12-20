#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class SpiritWarehousePreview
    {
        InputField BindInput(string path,string hint,Action<string> changed)
        {
            var root=At(window,path);
            // Use the scene's local font on a transient instance only, like the other preview labels.
            var original=root.GetComponent<TMP_InputField>();
            if(original)DestroyImmediate(original);
            var input=root.gameObject.AddComponent<InputField>();
            input.targetGraphic=root.GetComponent<Image>();input.targetGraphic.raycastTarget=true;
            var text=Write(root,"Viewport/Value","");
            var emptyText=Write(root,"Viewport/Hint",hint,Muted);
            foreach(var t in new[]{text,emptyText})
            {
                t.resizeTextForBestFit=false;t.fontSize=21;t.horizontalOverflow=HorizontalWrapMode.Overflow;
                t.alignment=TextAnchor.MiddleLeft;
            }
            input.textComponent=text;input.placeholder=emptyText;input.characterLimit=path.EndsWith("Input")?12:32;
            input.customCaretColor=true;input.caretColor=Gold;
            if(changed!=null)
            {
                Active(root,"Icon",true);
                Show(root,"Icon",Core("Icons/Sprites/SearchLens")).color=Color.white;
                Write(root,"Clear/Label","×",Gold);
                var clear=At(root,"Clear");
                var hit=clear.GetComponent<Image>();hit.raycastTarget=true;
                if(!clear.TryGetComponent<Button>(out _))clear.gameObject.AddComponent<Button>().targetGraphic=hit;
                Click(root,"Clear",()=>{input.text="";input.ActivateInputField();});
                input.onValueChanged.AddListener(value=>changed(value));
            }
            return input;
        }
        void SetupFields()
        {
            find=BindInput("Collection/Search","搜索精灵或元素",s=>{search=s;FindMembers();});
            gearFind=BindInput("Inventory/Shelf/Search","名称、套装或穿戴者",s=>{gearSearch=s;gearId=-1;Paint();});
            prompt=BindInput("Sheet/Pane/Input","输入预设名称",null);
            foreach(string path in new[]{"Collection/","Inventory/Shelf/"})
            {
                Show(window,path+"Filter/Icon",Mark(6));Show(window,path+"Sort/Icon",Mark(7));
            }
            Show(window,"Empty/Icon",At(window,"Title/Icon").GetComponent<Image>().sprite);
            foreach(Transform panel in window)
                if(panel.name!="Sheet")panel.gameObject.AddComponent<CanvasGroup>();
            ConfigureDrag();
        }
        void Index(Transform root,string title,string count,int index,int pages,Action<int> move)
        {
            var nav=At(root,"Index");
            Write(nav,"Title",title);Write(nav,"Count",count);Write(nav,"Page",(index+1)+" / "+Math.Max(pages,1));
            Click(nav,"Previous",()=>move(index-1),index>0);Click(nav,"Next",()=>move(index+1),index+1<pages);
        }
        void ScrollTo(ScrollRect field,float value)
        {
            Canvas.ForceUpdateCanvases();field.StopMovement();
            bool overflow=field.content.rect.height>field.viewport.rect.height+1;
            field.verticalNormalizedPosition=overflow?value:1;
            var bar=field.verticalScrollbar;
            bar.gameObject.SetActive(overflow);
            if(overflow)
            {
                bar.size=Mathf.Clamp01(field.viewport.rect.height/field.content.rect.height);
                bar.SetValueWithoutNotify(value);
            }
            Canvas.ForceUpdateCanvases();
        }
        sealed class Option
        {
            public string title;
            public bool on;
            public Action select;
            public Sprite icon;
            public Option(string title,Action select,bool on=false,Sprite icon=null)
            {this.title=title;this.select=select;this.on=on;this.icon=icon;}
        }
        GameObject priorFocus;
        void BlockBehindSheet(bool show)
        {
            foreach(Transform panel in window)
                if(panel.name!="Sheet"&&panel.TryGetComponent<CanvasGroup>(out var group))
                    group.interactable=!show;
            modal=show;
            Active(window,"Sheet",show);
        }
        void Dismiss()
        {
            BlockBehindSheet(false);
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(priorFocus&&priorFocus.activeInHierarchy?priorFocus:null);
            priorFocus=null;
        }
        void Sheet(string title,string message,IList<Option> choices=null,string result="",Option action=null,
            Option extra=null,Option second=null,string input=null,bool danger=false,bool preserve=false,Option[] targets=null,
            (Sprite icon,string title,string note)? summary=null,int page=0)
        {
            var panel=At(window,"Sheet/Pane");
            var area=At(panel,"Area");var view=At(area,"Scroll").GetComponent<ScrollRect>();
            float y=preserve&&modal?view.verticalNormalizedPosition:1;
            if(!modal)priorFocus=EventSystem.current?.currentSelectedGameObject;
            BlockBehindSheet(true);
            Write(panel,"Title/Name",title);
            Active(panel,"Input",input!=null);
            if(input!=null)prompt.SetTextWithoutNotify(input);
            Y(area,input==null?134:199);
            var body=view.content;
            int n=choices?.Count??0;
            if(n>30)
            {
                var all=choices;
                var slice=choices.Skip(page*27).Take(27).ToList();
                void Go(int to)=>Sheet(title,message,all,result,action,extra,second,input,danger,false,targets,summary,to);
                slice.Add(new Option("上一页",page>0?()=>Go(page-1):null));
                slice.Add(new Option((page+1)+" / "+((n+26)/27),null));
                slice.Add(new Option("下一页",(page+1)*27<n?()=>Go(page+1):null));
                choices=slice;n=choices.Count;
            }
            int Paragraph(string id,string value,int start,Color tint)
            {
                var t=Write(body,id,value,tint);
                int h=string.IsNullOrWhiteSpace(value)?0:Mathf.Max(43,Mathf.CeilToInt(t.preferredHeight)+20);
                Y(At(body,id),start);Height(At(body,id),h);
                return start+h;
            }
            Active(body,"Summary",summary.HasValue);
            if(summary is {} details)
            {
                Show(body,"Summary/Face",details.icon);
                Write(body,"Summary/Name",details.title);
                Write(body,"Summary/Note",details.note,Green);
            }
            int top=Paragraph("Message",message,summary.HasValue?147:0,Ivory);
            for(int i=0;i<30;i++)
            {
                string key="Option"+i;Active(body,key,i<n);
                if(i>=n)continue;
                var cell=At(body,key);Y(cell,top+i/3*84);
                var opt=choices[i];Select(body,key,opt.on);
                Show(cell,"Icon",opt.icon);
                var label=Write(cell,"Label",opt.title,opt.on?Gold:opt.select==null?Muted:Ivory);
                var box=At(cell,"Label");box.anchoredPosition=new Vector2(opt.icon?73:8,-4);
                box.sizeDelta=new Vector2(opt.icon?203:268,66);
                label.alignment=opt.icon?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;
                Click(body,key,opt.select,opt.select!=null);
            }
            int tail=top+84*((n+2)/3)+12;
            Active(body,"Targets",targets!=null);
            if(targets!=null)
            {
                Y(At(body,"Targets"),tail);
                for(int i=0;i<targets.Length;i++)
                {
                    var opt=targets[i];string key="Targets/Set"+i;
                    Show(body,key+"/Art",opt.icon);
                    Write(body,key+"/Name",opt.title);
                    Write(body,key+"/Status",opt.on?"已定轨":"选择定轨",opt.on?HoneyStar:Muted);
                    Select(body,key,opt.on);Click(body,key,opt.select,opt.select!=null);
                }
                tail+=248;
            }
            int bottom=Paragraph("Result",result,tail,danger?Red:Muted);
            Height(body,Mathf.Max(10,bottom+12));
            // Keep the full viewport for lists, and center shorter confirmations around their content.
            int available=input==null?493:428;
            int trim=n==0&&targets==null?Mathf.Clamp(available-bottom-18,0,available-128):0;
            Y(panel,94+trim*.5f);Height(panel,780-trim);Height(At(panel,"Frame"),780-trim);
            Height(area,available-trim);Height((RectTransform)view.transform,available-trim);
            Height(At(area,"ScrollBar"),available-trim);
            Y(At(panel,"Bottom"),642-trim);
            var buttons=new[]{new Option(action==null?"返回":"取消",Dismiss),extra,second,action};
            for(int i=0;i<4;i++)
            {
                string key="Button"+i;var opt=buttons[i];Active(panel,key,opt!=null);
                if(opt==null)continue;
                Y(At(panel,key),666-trim);
                Write(panel,key+"/Label",opt.title);
                At(panel,key).GetComponent<Image>().color=i==3&&danger?Hue("F38378"):Color.white;
                Click(panel,key,opt.select,opt.select!=null);
            }
            if(EventSystem.current&&!preserve)EventSystem.current.SetSelectedGameObject(At(panel,"Button0").gameObject);
            ScrollTo(view,y);
        }
        void Confirm(string title,string body,string label,Action apply,bool danger=false)
            =>Sheet(title,body,action:new Option(label,()=>{Dismiss();apply();}),danger:danger);
        void Choices(string title,IEnumerable<string> labels,int current,Action<int> onChange)
        {
            Sheet(title,"",labels.Select((s,i)=>new Option(s,()=>{Dismiss();onChange(i);},i==current)).ToArray());
        }
        string MemberLine(int id)=>NameOf(id)+"　Lv. "+data.spirits[id].level+"　"+data.spirits[id].rank+" 星　资质 "+data.spirits[id].aptitude;
        static readonly string[] Categories={"编队","元素","星级","锁定","装备","种族","等级","资质"};
        static readonly string[] Orders={"默认顺序","等级降序","等级升序","名称顺序","星级降序","资质降序"};
        string Field(int id,int key)
        {
            var s=data.spirits[id];
            return key switch{
                0=>PositionOf(id)>=0?"已编队":"未编队",1=>Elements[ElementOf(s)]+"元素",2=>s.rank+" 星",
                3=>demo.entries[id].locked?"已锁定":"未锁定",4=>s.equipment.Any(i=>i>=0)?"已穿戴":"未穿戴",
                5=>s.name,6=>s.level.ToString(),_=>s.aptitude.ToString()};
        }
        IEnumerable<int> Matches(IDictionary<int,string> filter)
            =>Owned().Where(i=>filter.All(f=>Field(i,f.Key)==f.Value)&&(NameOf(i)+" "+Field(i,1)).IndexOf(search.Trim(),StringComparison.OrdinalIgnoreCase)>=0);
        int[] Results()
        {
            var rows=Matches(facets);
            return (sort switch{
                1=>rows.OrderByDescending(i=>data.spirits[i].level),
                2=>rows.OrderBy(i=>data.spirits[i].level),3=>rows.OrderBy(i=>data.spirits[i].name),
                4=>rows.OrderByDescending(i=>data.spirits[i].rank),5=>rows.OrderByDescending(i=>data.spirits[i].aptitude),
                _=>rows.OrderBy(i=>i)}).ToArray();
        }
        void FindMembers()
        {
            var ids=Results();Switch(ids.Length>0?ids[0]:member,tab);
        }
        void Filters()
        {
            var draft=new Dictionary<int,string>(facets);
            void ShowAll()
            {
                var list=Categories.Select((name,i)=>new Option(name+"　"+(draft.TryGetValue(i,out var v)?v:"全部"),()=>Pick(i),draft.ContainsKey(i))).ToArray();
                Sheet("组合筛选","选择条件，可同时筛选多个项目。",list,"符合条件　"+Matches(draft).Count()+" 只",
                    new Option("应用筛选",()=>{facets.Clear();foreach(var pair in draft)facets.Add(pair.Key,pair.Value);Dismiss();FindMembers();}),
                    new Option("清空条件",()=>{draft.Clear();ShowAll();}));
            }
            void Pick(int key)
            {
                var values=Owned().Select(i=>Field(i,key)).Distinct().OrderBy(v=>int.TryParse(v,out int n)?n:0).ThenBy(v=>v);
                var list=values.Prepend("全部").Select(v=>new Option(v,()=>{
                    if(v=="全部")draft.Remove(key);else draft[key]=v;
                    ShowAll();
                },(draft.TryGetValue(key,out string old)?old:"全部")==v)).ToList();
                Sheet(Categories[key],"",list,action:new Option("返回筛选",ShowAll));
            }
            ShowAll();
        }
        void Collection()
        {
            var root=At(window,"Collection");
            visible=Results();
            if(visible.Length>0&&!visible.Contains(member)){member=visible[0];ResetEdit();}
            int page=Math.Max(0,Array.IndexOf(visible,member)/12);
            Index(root,search.Length+facets.Count==0?"全部精灵":"筛选结果",visible.Length+" 只",page,(visible.Length+11)/12,n=>Switch(visible[n*12],tab));
            Active(root,"Search/Clear",search.Length>0);
            Click(root,"Filter",Filters);Command(root,"Filter",facets.Count>0);
            Write(root,"Filter/Label",facets.Count>0?"筛选 "+facets.Count:"筛选");
            Click(root,"Sort",()=>Choices("精灵排序",Orders,sort,n=>{sort=n;FindMembers();}));Command(root,"Sort",sort!=0);
            Active(root,"None",visible.Length==0);Active(root,"None/Reset",!empty);
            Write(root,"None/Text",empty?"尚未收藏精灵":"没有匹配的精灵");
            Click(root,"None/Reset",()=>{facets.Clear();search="";find.SetTextWithoutNotify("");FindMembers();});
            for(int i=0;i<12;i++)
            {
                string key="Item"+i;int index=page*12+i;
                Active(root,key,index<visible.Length);if(index>=visible.Length)continue;
                int id=visible[index];var s=data.spirits[id];var d=demo.entries[id];
                var row=At(root,key);Select(root,key,id==member);
                var icon=Show(row,"Portrait",Face(id));
                // Wide silhouettes sit below the two corner markers. Narrow ones use the full height.
                bool wide=icon.sprite.rect.width*84>icon.sprite.rect.height*57;
                icon.rectTransform.sizeDelta=new Vector2(105,wide?59:84);
                icon.rectTransform.anchoredPosition=new Vector2(64.5f,wide?-64.5f:-52f);
                ShowElement(row,"Element",Element(ElementOf(s)));
                Show(row,"Lock",d.locked?Mark(4):null);
                Write(row,"Name",s.name,id==member?Gold:Ivory);
                Write(row,"Level","Lv. "+s.level+(s.rank>0?"  ★ "+s.rank:"")+(d.serial>0?"  #"+d.serial:""));
                Click(root,key,()=>Switch(id,tab));
            }
            var team=At(root,"Squad");
            Write(team,"Count",Team.Count(i=>i>=0)+" / 6");Write(team,"Edit/Label",chapter==3?"新冒险生效":"调整编队  ›");
            Click(team,"Edit",()=>Open(3),chapter!=3&&!empty);
            for(int i=0;i<6;i++)
            {
                int target=i,id=Team[i];string key="Slot"+i;
                Show(team,key+"/Portrait",id<0?null:Face(id));Active(team,key+"/Empty",id<0);
                Select(team,key,id==member&&visible.Length>0);
                Click(team,key,()=>{
                    if(id>=0)Locate(id);
                    else{if(visible.Length==0)Locate(member);Open(3);seat=target;Paint();}
                },!empty);
            }
        }
    }
}
#endif
