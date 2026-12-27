#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class EndlessAbyssPreview
    {
        enum Step { Shock, Free, Opening, Milestone, Target, Progress, Departure }
        Step step;
        RectTransform stage,opening,milestone,picker,detail,departure,progress,exitHit,advanceHit;
        Transform detailSource,returnFocus;
        string progressLabel;
        int floor,nodes;
        bool finalDecision;
        Action progressAction;
        static readonly string Native=Path.Combine("开发参考资料","资源解包","27493125","导出","ExportedProject","Assets");
        public Sprite ReferenceArt(string key)
        {
            var id=key.Substring(key.IndexOf('/')+1);
            if(key.StartsWith("Card/",StringComparison.Ordinal))return LocalArt(FindCard(id).icon,"Visitor");
            if(key.StartsWith("Relic/",StringComparison.Ordinal))return LocalArt(data.relics[int.Parse(id.Substring(1))].icon,"RelicGift");
            int index=Array.IndexOf(new[]{"cardpack_1","cardpack_3","cardpack_4","cardpack_6","cardpack_7","cardpack_9","cardpack_12","cardpack_14","cardpack_15","cardpack_18","cardpack_19"},id);
            if(index<0)throw new InvalidDataException(key);
            return ImageFile(Path.Combine(Repo,Native,"Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/卡包封面",data.themes[index].cover+".png"));
        }
        Sprite LocalArt(string icon,string fallback)
        {
            var sprite=ImageFile(Path.Combine(Repo,Native,"GameResources",icon+".png"));
            return sprite?sprite:ArtAt(fallback);
        }

        // These two hit regions exist only on the local map reference in the preview scene.
        RectTransform MapControl(string name,int x,int y,string fallback,Action callback)
        {
            var map=transform.Find("LocalMapReference");
            var control=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(Button)){layer=5,hideFlags=HideFlags.HideAndDontSave};
            var r=(RectTransform)control.transform;
            r.SetParent(map,false);r.anchorMin=r.anchorMax=Vector2.up;
            r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(66,66);
            var face=r.GetComponent<Image>();
            if(HasStage)face.color=Color.clear;
            else
            {
                face.sprite=fallback=="Exit"?ImageFile(Path.Combine(Art,"GUI/Map/evacuate.png")):Core("Icons/Sprites/ToolDisclosure");
                if(!face.sprite)face.sprite=ArtAt("Seal");
                face.preserveAspect=true;
            }
            var button=r.GetComponent<Button>();
            button.targetGraphic=face;
            button.onClick.AddListener(()=>callback());
            var mark=new GameObject("Focus",typeof(RectTransform),typeof(Image)){layer=5,hideFlags=HideFlags.HideAndDontSave};
            var frame=(RectTransform)mark.transform;
            frame.SetParent(r,false);frame.sizeDelta=new Vector2(72,72);
            var ink=mark.GetComponent<Image>();ink.sprite=Core("Indicators/Sprites/FocusCorners");
            ink.type=Image.Type.Sliced;ink.raycastTarget=false;mark.SetActive(false);
            var trigger=control.AddComponent<EventTrigger>();
            Bind(trigger,EventTriggerType.Select,()=>mark.SetActive(true));
            Bind(trigger,EventTriggerType.Deselect,()=>mark.SetActive(false));
            return r;
        }
        void PrepareJourney()
        {
            stage=At(window,"Journey/Stage");
            opening=At(stage,"Opening");milestone=At(stage,"Milestone");picker=At(stage,"TargetPicker");
            detail=At(stage,"Detail/Dialog");departure=At(stage,"Departure/Dialog");progress=At(stage,"Progress/Dialog");
            exitHit=MapControl("ExpeditionExit",1124,42,"Exit",()=>{if(step==Step.Free)ShowExit();else Collapse(false);});
            advanceHit=MapControl("Advance",1443,290,"Advance",()=>Collapse(false));
            Click(stage,"Header/Fold",()=>Collapse(true));
            Click(stage,"Header/Back",BackToRewards);
            Click(detail,"Back",CloseDetail);
            Click(departure,"Back",FinishStep);
            Click(departure,"Confirm",Settle);
            Click(progress,"Back",()=>progressAction?.Invoke());
            ConnectBook();ConnectRewards();ConnectTargets();
        }
        void ResetJourney(View view)
        {
            step=Step.Shock;returnFocus=detailSource=null;
            progressAction=null;finalDecision=false;
            floor=view switch {
                View.Arrival or View.Guide or View.Opening or View.OpeningChosen or View.AcademyOnly or View.ThemePreview or View.Ritual or View.WaitingStart=>1,
                View.FloorSeven=>7,
                View.CrossFloor or View.Evacuate or View.ExitGuest or View.Settling=>8,_=>5
            };
            nodes=view is View.Evacuate or View.ExitGuest or View.Settling?3:0;
            ResetBook();ResetRewards();
            Active(stage,"Detail",false);
        }
        void BeginView(View view)
        {
            if(view<View.Opening)
            {
                if(view==View.Complete)FinishStep();
                else ShowLayer();
                return;
            }
            gaze=floor==1?1:floor==8?10:floor==7?5:6;
            evolution=floor==1?0:floor==8?3:2;
            DrawMap();
            switch(view)
            {
                case View.Guide:case View.Opening:case View.OpeningChosen:case View.AcademyOnly:case View.ThemePreview:case View.Ritual:
                    OpenBook();break;
                case View.WaitingStart:
                    Waiting(true);break;
                case View.WaitingMap:
                    Waiting(false);Collapse(true);break;
                case View.VisitorReceipt:
                    VisitorResult(true);break;
                case View.WaitingReward:
                    Waiting(false);break;
                case View.Receipt:
                    ShowProgress("正在核对奖励","已选异界来客，等待确认收到的牌。","到账前无法再次领取、前进或撤离。","Visitor","等待到账");break;
                case View.Evacuate:case View.ExitGuest:ShowExit();break;
                case View.Settling:Settle();break;
                default:EnterRewards();break;
            }
        }
        void FinishStep()
        {
            done=true;step=Step.Free;collapsed=true;ShowLayer();
            Focus(exitHit);
        }
        bool ShowJourney()
        {
            bool map=collapsed||step==Step.Free;
            exitHit.gameObject.SetActive(map&&!finalDecision);
            advanceHit.gameObject.SetActive(map&&step!=Step.Free&&!finalDecision);
            Active(window,"Journey",!map&&step!=Step.Shock);
            if(step==Step.Shock)return false;
            Active(window,"Shock",false);
            Active(window,"Map/Resume",map&&step!=Step.Free);
            if(step==Step.Free)return true;
            if(map)
            {
                Write(window,"Map/Resume/Label",step switch {
                    Step.Opening=>"选择主题",Step.Target=>"继续选择",Step.Progress=>progressLabel,_=>"领取里程碑"
                }).fontSize=20;
                Show(window,"Map/Resume/Icon",ArtAt(step==Step.Target?data.boons[rewardKind].sprite:"Seal"));
                Focus(At(window,"Map/Resume"));
                return true;
            }
            bool full=step is Step.Opening or Step.Milestone or Step.Target;
            Active(stage,"Landscape",full);Active(stage,"Landscape/Wash",step!=Step.Milestone);
            Active(stage,"Header",full);Active(stage,"Header/Back",step==Step.Target);
            Active(stage,"Opening",step==Step.Opening);Active(stage,"Milestone",step==Step.Milestone);
            Active(stage,"TargetPicker",step==Step.Target);Active(stage,"Departure",step==Step.Departure);
            Active(stage,"Progress",step==Step.Progress);
            if(returnFocus&&returnFocus.gameObject.activeInHierarchy&&returnFocus.GetComponent<Button>().IsInteractable())
                Focus(returnFocus);
            return true;
        }
        void Enter(Step next,Transform focus,string title="",string source="")
        {
            step=next;collapsed=false;returnFocus=focus;
            if(title.Length>0)
            {
                Write(stage,"Header/Title",string.Join(" ",title.ToCharArray()));
                Write(stage,"Header/Source",source);
            }
            ShowLayer();
        }
        void FoldJourney(bool fold)
        {
            if(step==Step.Free||finalDecision||fold==collapsed)return;
            if(detailSource){CloseDetail();return;}
            if(step==Step.Departure){FinishStep();return;}
            if(fold&&EventSystem.current&&EventSystem.current.currentSelectedGameObject)
            {
                var selected=EventSystem.current.currentSelectedGameObject.transform;
                if(selected.IsChildOf(stage)&&!selected.IsChildOf(At(stage,"Header")))returnFocus=selected;
            }
            collapsed=fold;ShowLayer();
        }
        public void BackOneLevel()
        {
            if(detailSource)CloseDetail();
            else if(step==Step.Target)BackToRewards();
            else if(step==Step.Progress&&progressAction!=null)progressAction();
            else Collapse(true);
        }
        void ShowProgress(string heading,string result,string next,string icon,string label,Action action=null,string button="查看地图")
        {
            progressLabel=label;progressAction=action??(()=>Collapse(true));
            Show(progress,"Icon",ArtAt(icon));
            Write(progress,"Name",heading);Write(progress,"Result",result);Write(progress,"Next",next);
            Write(progress,"Back/Label",button);
            SetEnabled(progress,"Back",!finalDecision);
            Enter(Step.Progress,At(progress,"Back"));
        }
        void Waiting(bool starter)
        {
            ShowProgress(starter?"等待队友选牌":"等待队友领取",starter?"已确认学院必修，起始牌组共 15 张。":"你已领取本层奖励。",
                starter?"已完成 2 / 4　·　还有 2 人未选定主题":"已完成 2 / 4　·　还有 2 人未领取里程碑","Seal","已完成 2/4");
        }
        void ShowExit()
        {
            bool guest=current==View.ExitGuest;
            Write(departure,"Stat0/Value","第 "+floor+" 层");
            Write(departure,"Stat1/Value",nodes+" / 6");
            Write(departure,"Stat2/Value",(floor-1)*6+nodes);
            Write(departure,"Reason",guest?"仅房主可以确认撤离。":"所有人已完成本层选择，现在可以撤离。");
            Write(departure,"Back/Label",guest?"返回地图":"取消");
            Write(departure,"Confirm/Label",guest?"等待房主":"确认撤离");
            SetEnabled(departure,"Confirm",!guest);
            Enter(Step.Departure,At(departure,"Back"));
        }
        void Settle()
        {
            if(current==View.ExitGuest||finalDecision)return;
            finalDecision=true;
            ShowProgress("撤离已确认","全队成功撤离　·　累计深度 "+((floor-1)*6+nodes),
                "中断后继续本次结算，已收到的奖励不会重复发放。","Seal","",null,"正在结算");
        }
    }
}
#endif
