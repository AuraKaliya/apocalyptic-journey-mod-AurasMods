#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    // Only transient instances receive sample data, local fonts and listeners.
    [ExecuteAlways]
    public sealed partial class EndlessAbyssPreview : CompanionPreview
    {
        public enum View
        {
            [InspectorName("房主选择震荡")] Shock,
            [InspectorName("收起后查看地图")] Map,
            [InspectorName("首层 · 三选一")] Arrival,
            [InspectorName("未选满")] Partial,
            [InspectorName("单个卡位已刷新")] Refreshed,
            [InspectorName("队员查看震荡")] Guest,
            [InspectorName("第七层首领战后")] CrossFloor,
            [InspectorName("震荡已完成")] Complete,
            [InspectorName("献祭和裂痕均无目标")] MissingTargets,
            [InspectorName("首图 · 选择主题")] Opening,
            [InspectorName("首图 · 已选主题")] OpeningChosen,
            [InspectorName("首图 · 仅学院必修")] AcademyOnly,
            [InspectorName("首图 · 预览其他主题")] ThemePreview,
            [InspectorName("首图 · 最后一页")] Ritual,
            [InspectorName("首图 · 等待队员")] WaitingStart,
            [InspectorName("里程碑 · 个人三选一")] Milestone,
            [InspectorName("里程碑 · 未启包与备用区")] Visitor,
            [InspectorName("里程碑 · 第七层")] FloorSeven,
            [InspectorName("指定实物 · 遗物馈赠")] Relic,
            [InspectorName("指定实物 · 焚毁净化")] Purify,
            [InspectorName("指定实物 · 绝灭铭刻")] Etching,
            [InspectorName("指定实物 · 同名牌详情")] CardInfo,
            [InspectorName("指定实物 · 遗物详情")] RelicInfo,
            [InspectorName("里程碑 · 无可用奖励")] Unavailable,
            [InspectorName("里程碑 · 等待次元名单")] Pending,
            [InspectorName("指定实物 · 原件失效")] Invalidated,
            [InspectorName("里程碑 · 等待队员")] WaitingReward,
            [InspectorName("里程碑 · 等待到账")] Receipt,
            [InspectorName("主动撤离 · 房主")] Evacuate,
            [InspectorName("主动撤离 · 队员")] ExitGuest,
            [InspectorName("主动撤离 · 接续结算")] Settling,
            [InspectorName("首图 · 阶段说明")] Guide,
            [InspectorName("里程碑 · 刷新为绝灭铭刻")] EtchingOffer,
            [InspectorName("里程碑 · 次元牌到账")] VisitorReceipt,
            [InspectorName("里程碑 · 地图等待进度")] WaitingMap
        }
        [Tooltip("切换示例会重置预览选择。进入播放模式可选择、刷新、收起和确认。")]
        public View sample=View.Opening;
        [Serializable] sealed class Strategy
        {
            public string name,cost,condition,reward,detail,sprite;
            public int width,height;
        }
        [Serializable] sealed class Examples
        {
            public Strategy[] strategies;
            public Topic[] guide;
            public Theme[] themes;
            public Boon[] boons;
            public Card[] cards;
            public Instance[] deck;
            public Relic[] relics;
        }
        const string Sprites="Assets/Terrias/GUI/EndlessAbyss/Sprites/";
        public const string SceneStage="build/gui/EndlessAbyss/Stage.png";
        Examples data;
        View current;
        RectTransform crown,body,footer;
        readonly RectTransform[] slots=new RectTransform[3];
        readonly int[] kinds=new int[3];
        readonly bool[] picked=new bool[3],spent=new bool[3];
        readonly List<string> increases=new();
        int gaze,evolution,last,needed;
        bool done,collapsed;
        string hint;
        public bool HasStage {get;private set;}
        bool Guest=>current==View.Guest;
        bool Cross=>current==View.CrossFloor;
        int Count=>picked.Count(v=>v);
        bool Has(int kind){int i=Array.IndexOf(kinds,kind);return i>=0&&picked[i];}
        int NextGaze=>gaze+increases.Count;
        int NextEvolution=>evolution+(Has(2)?1:0);

        protected override void Rebuild()=>Draw(sample);
        void CreateStage()
        {
            var go=Own(new GameObject("LocalMapReference",typeof(RectTransform),typeof(Image)));
            go.layer=5;
            var r=(RectTransform)go.transform;
            r.SetParent(transform,false);r.SetAsFirstSibling();
            r.sizeDelta=new Vector2(1600,900);r.anchoredPosition=Vector2.zero;
            var image=go.GetComponent<Image>();
            image.raycastTarget=false;
            image.sprite=ImageFile(Path.Combine(Repo,SceneStage));
            HasStage=image.sprite;
            if(HasStage)return;
            // Keep the preview usable without the developer's local screenshot.
            image.color=Hue("180D26");
            var dir=Path.Combine(Repo,"开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/Resources/icon/map");
            foreach(string name in new[]{"新素材/04","上方","新素材/02","新素材/03","新素材/01"})
            {
                var sprite=ImageFile(Path.Combine(dir,name+".png"));
                if(!sprite)continue;
                var layer=new GameObject(sprite.name,typeof(RectTransform),typeof(Image)){layer=5,hideFlags=HideFlags.HideAndDontSave};
                var rect=(RectTransform)layer.transform;
                rect.SetParent(r,false);rect.sizeDelta=r.sizeDelta;
                var art=layer.GetComponent<Image>();art.raycastTarget=false;art.sprite=sprite;
                art.color=new Color(.9f,.9f,.9f);
            }
        }
        void Prepare()
        {
            data=JsonUtility.FromJson<Examples>(examples.text);
            PrepareMaster();
            CreateStage();
            var titles=Own(Font.CreateDynamicFontFromOSFont(new[]{"Noto Serif SC","SimSun","Microsoft YaHei"},40));
            foreach(var pair in captions)
            {
                var t=pair.Value;
                t.alignByGeometry=true;
                // Keep the guide and the relic descriptions at one size, including CJK punctuation.
                if(pair.Key.parent.name.StartsWith("Section",StringComparison.Ordinal)||
                    pair.Key.name=="Effect"&&pair.Key.parent.name=="Relic")
                {
                    t.resizeTextForBestFit=false;
                    t.alignByGeometry=false;
                    t.lineSpacing=1.04f;
                }
                t.supportRichText=pair.Key.GetComponent<TMP_Text>().richText;
                if(pair.Key.name is "Title" or "Mode" or "Floor" or "Name")
                {
                    t.font=titles;
                    // Unity's editor font fallback does not honour the variable weight of the title face.
                    var weight=t.gameObject.AddComponent<Shadow>();
                    weight.effectColor=t.color;
                    weight.effectDistance=new Vector2(.85f,0);
                    if(pair.Key.name=="Title")t.text=string.Join(" ",t.text.ToCharArray());
                }
            }
            crown=At(window,"Map/Crown");body=At(window,"Shock/Body");footer=At(body,"Footer");
            PrepareJourney();
            Click(window,"Map/Resume",()=>Collapse(false));
            Click(body,"Header/Fold",()=>Collapse(true));
            Click(footer,"Confirm",Confirm);
            for(int i=0;i<3;i++)
            {
                int index=i;
                var slot=slots[i]=At(body,"Slot"+i);
                Click(slot,"Choose",()=>SelectCard(index));
                Click(slot,"Refresh",()=>RefreshSlot(index));
                var trigger=At(slot,"Choose").gameObject.AddComponent<EventTrigger>();
                Bind(trigger,EventTriggerType.PointerEnter,()=>Details(index));
                Bind(trigger,EventTriggerType.PointerExit,RestoreHint);
                Bind(trigger,EventTriggerType.Select,()=>{last=index;Details(index);});
                var refresh=At(slot,"Refresh").gameObject.AddComponent<EventTrigger>();
                Bind(refresh,EventTriggerType.Select,()=>last=index);
                Bind(trigger,EventTriggerType.Deselect,RestoreHint);
            }
            foreach(var button in window.GetComponentsInChildren<Button>(true))
            {
                button.navigation=new Navigation{mode=Navigation.Mode.Automatic};
                var focus=At(button.transform,"Focus").gameObject;
                var trigger=button.GetComponent<EventTrigger>()??button.gameObject.AddComponent<EventTrigger>();
                Bind(trigger,EventTriggerType.Select,()=>focus.SetActive(true));
                Bind(trigger,EventTriggerType.Deselect,()=>focus.SetActive(false));
                Bind(trigger,EventTriggerType.PointerDown,()=>focus.SetActive(false));
            }
        }
        static void Bind(EventTrigger target,EventTriggerType id,Action fn)
        {
            var e=new EventTrigger.Entry{eventID=id};
            e.callback.AddListener(_=>fn());target.triggers.Add(e);
        }
        Sprite ArtAt(string name)
        {
            if(!images.TryGetValue(name,out var sprite))
            {
                sprite=AssetDatabase.LoadAssetAtPath<Sprite>(Sprites+name+".png");
                if(!sprite)throw new FileNotFoundException(name);
                images.Add(name,sprite);
            }
            return sprite;
        }
        public void Draw(View view)
        {
            if(!window)Prepare();
            Focus(null);
            current=view;last=0;
            ResetJourney(view);
            gaze=Cross?8:view==View.Arrival?1:view==View.Complete?6:5;
            evolution=Cross?3:view==View.Arrival?0:view==View.Complete?2:1;
            needed=Math.Min(3,(gaze+2)/3);
            done=view==View.Complete;collapsed=done||view==View.Map;
            for(int i=0;i<3;i++)
            {
                kinds[i]=i;spent[i]=false;
                picked[i]=view switch {
                    View.Arrival=>false,View.Partial or View.Refreshed=>i==0,
                    View.MissingTargets=>i<2,View.CrossFloor=>true,_=>i!=1
                };
            }
            if(view==View.Refreshed){spent[2]=true;kinds[2]=3;}
            for(int i=0;i<3;i++)BindCard(i);
            Write(body,"Header/Source",(Cross?"第 7 层首领战后":view==View.Arrival?"第 1 层":"第 5 层")+
                  "　·　房主为全队选择 <color=#FFD689>"+needed+"</color> 项");
            Show(window,"Map/Resume/Icon",ArtAt("Gaze"));
            Write(window,"Map/Resume/Label","深渊震荡").fontSize=22;
            Write(footer,"Confirm/Label",Guest?"等待房主":"确认震荡");
            DrawMap();
            Forecast();
            window.gameObject.SetActive(true);
            BeginView(view);
        }
        void SetEnabled(Transform p,string name,bool enabled)
        {
            var control=At(p,name);
            control.GetComponent<Button>().interactable=enabled;
            foreach(var label in control.GetComponentsInChildren<TMP_Text>(true))
                captions[label.transform].color=enabled?label.color:Hue("B8ACBF");
        }
        void BindCard(int i)
        {
            var p=slots[i];int id=kinds[i];
            var rule=data.strategies[id];
            var art=Show(p,"Illustration/Art",ArtAt(rule.sprite));
            art.rectTransform.sizeDelta=new Vector2(rule.width,rule.height);
            Write(p,"Name",rule.name);
            Write(p,"Cost",rule.cost);
            Write(p,"Condition",rule.condition);
            Write(p,"Reward",rule.reward);
            Show(p,"Refresh/Face",ArtAt(spent[i]?"Spent":"Refresh"));
            Active(p,"Refresh/Spent",spent[i]);
            Active(p,"Refresh/Label",!spent[i]);
            Active(p,"Refresh/Count",!spent[i]);
            SetEnabled(p,"Refresh",!Guest&&!spent[i]);
        }
        void DrawMap()
        {
            Write(crown,"Floor","第 "+floor+" 层");
            Write(crown,"Phase",floor>=7?"无尽阶段":"潜行阶段");
            Write(crown,"Gaze",gaze);Write(crown,"Evolution",evolution);
        }
        void Forecast()
        {
            increases.Clear();
            if(Has(0))increases.Add("有人未装备遗物，献祭使全队注视 +1");
            if(Has(1)&&current==View.MissingTargets)increases.Add("裂痕无目标 +1");
            if(Has(3))increases.Add("选择注视 +1");
            if(Cross)increases.Add("战后注视 +1");
            for(int i=0;i<3;i++)
            {
                Active(slots[i],"Halo",picked[i]);
                Active(slots[i],"Selected",picked[i]);
            }
            Write(footer,"Count","已选  "+Count+" / "+needed);
            Write(footer,"GazeNow",gaze);Write(footer,"GazeNext",NextGaze);
            Write(footer,"EvolutionNow",evolution);Write(footer,"EvolutionNext",NextEvolution);
            SetEnabled(footer,"Confirm",!Guest&&Count==needed&&!done);
            hint=increases.Count==0?"每位队员分别承担代价并获得收益":string.Join("　·　",increases);
            RestoreHint();
        }
        void RestoreHint()=>Write(footer,"Explanation",hint);
        void Details(int i)
        {
            if(Guest)Write(footer,"Explanation",data.strategies[kinds[i]].detail);
        }
        void SelectCard(int i)
        {
            if(done||collapsed)return;
            last=i;
            if(Guest){Details(i);return;}
            if(!picked[i]&&needed==1)Array.Clear(picked,0,picked.Length);
            if(!picked[i]&&Count>=needed)
            {
                Write(footer,"Explanation","已选满 "+needed+" 项。先取消一项，再选择其他策略。");
                return;
            }
            picked[i]=!picked[i];Forecast();
        }
        void RefreshSlot(int i)
        {
            if(Guest||done||collapsed||spent[i])return;
            last=i;
            kinds[i]=Enumerable.Range(0,4).First(id=>!kinds.Contains(id));
            spent[i]=true;picked[i]=false;
            BindCard(i);Forecast();Focus(At(slots[i],"Choose"));
        }
        void Confirm()
        {
            if(Guest||done||collapsed||Count!=needed)return;
            gaze=NextGaze;evolution=NextEvolution;
            DrawMap();
            if(floor==1)FinishStep();
            else EnterRewards();
        }
        static void Focus(Transform target)
        {
            if(Application.isPlaying&&EventSystem.current)
                EventSystem.current.SetSelectedGameObject(target?target.gameObject:null);
        }
        void ShowLayer()
        {
            Focus(null);
            if(ShowJourney())return;
            Active(window,"Shock",!collapsed);
            Active(window,"Map/Resume",collapsed&&!done);
            if(done)return;
            Focus(collapsed?At(window,"Map/Resume"):At(slots[last],"Choose"));
        }
        public void Collapse(bool fold)
        {
            if(step!=Step.Shock){FoldJourney(fold);return;}
            if(done||fold==collapsed)return;
            if(fold&&EventSystem.current&&EventSystem.current.currentSelectedGameObject)
            {
                var selected=EventSystem.current.currentSelectedGameObject.transform;
                for(int i=0;i<3;i++)if(selected.IsChildOf(slots[i]))last=i;
            }
            collapsed=fold;ShowLayer();
        }
        void Update()
        {
            if(Application.isPlaying&&window&&!collapsed&&Input.GetKeyDown(KeyCode.Escape))BackOneLevel();
        }
    }
}
#endif
