using System;
using System.IO;
using Aura.Gui.Preview;
using UnityEngine;
using UnityEngine.EventSystems;
using View=Aura.Gui.Preview.EndlessAbyssPreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static void CheckJourney(EndlessAbyssPreview demo,Action<string> press,Func<string,string> read,
            Func<string,bool> active,Func<string,bool> enabled,Func<string,Transform> locate)
        {
            const string stage="Journey/Stage/",header=stage+"Header/",fold=header+"Fold",back=header+"Back";
            const string book=stage+"Opening/Book/",guide=stage+"Opening/Guide/",start=stage+"Opening/Confirm";
            const string rewards=stage+"Milestone/",accept=rewards+"Confirm",resume="Map/Resume";
            const string picker=stage+"TargetPicker/",page=picker+"Page/",confirm=picker+"Confirm";
            const string details=stage+"Detail/Dialog/",result=stage+"Progress/Dialog/",exit=stage+"Departure/Dialog/";
            const string leave="@ExpeditionExit",forward="@Advance",shock="Shock/Body/";
            string Offer(int i)=>rewards+"Slot"+i+"/";
            string Slot(int i)=>page+"Slot"+i+"/";
            bool Focused(string path)=>EventSystem.current.currentSelectedGameObject==locate(path).gameObject;
            void Check(bool ok,string why){if(!ok)throw new InvalidDataException("Abyss preview: "+why);}

            demo.Draw(View.AcademyOnly);
            Check(!enabled(start)&&!active(book+"Theme1")&&!enabled(book+"Pages/Next"),"Only academy is available, not selected");
            Check(read(book+"Slot2/Card/Caption")=="圣疗术"&&read(book+"Slot3/Card/Caption")=="圣疗术","Separate starter copies");
            press(book+"Theme0");press(guide+"Pages/Next");
            Check(Focused(guide+"Pages/Next"),"Reversed page navigation");
            press(guide+"Pages/Next");Check(Focused(guide+"Pages/Prev"),"Focus on last guide page");
            press(guide+"Pages/Prev");press(fold);
            Check(active(resume)&&!active("Shock")&&read(resume+"/Label")=="选择主题","Opening resume");
            press(leave);
            Check(enabled(start)&&read(guide+"Pages/Index")=="2 / 3"&&!active(exit+"Confirm"),"Resume before withdrawal");
            press(start);press(result+"Back");
            Check(active("Shock")&&read(shock+"Header/Source").Contains("第 1 层"),"Opening must precede first shock");
            press(shock+"Slot0/Choose");press(shock+"Footer/Confirm");
            Check(!active(resume)&&!active("Journey")&&enabled(leave)&&Focused(leave),"No first-floor milestone");

            demo.Draw(View.Opening);
            press(book+"Theme0");
            EventSystem.current.SetSelectedGameObject(locate(book+"Theme1").gameObject);
            Check(active(book+"Theme0/Selected")&&!active(book+"Theme1/Selected")&&read(book+"Slot0/Card/Caption")=="吐纳","Focus is preview only");
            press(book+"Slot0");Check(!enabled(book+"Theme0")&&read(details+"Name")=="吐纳","Modal inspection");
            press(details+"Back");Check(Focused(book+"Slot0"),"Return from opening detail");
            for(int i=0;i<11;i++)
            {
                if(i>0&&i%4==0)press(book+"Pages/Next");
                press(book+"Theme"+(i%4));
                for(int j=0;j<4;j++)Check(read(book+"Slot"+j+"/Card/Caption").Length>0,"Incomplete opening theme "+i);
            }
            Check(!active(book+"Theme3")&&read(book+"Slot1/Card/Caption")=="超位：黄昏再临","Last page");
            press(fold);press(forward);
            Check(read(book+"Pages/Index")=="3 / 3"&&active(book+"Theme2/Selected"),"Last page after folding");

            foreach(var waiting in new[]{View.WaitingStart,View.WaitingReward,View.Receipt})
            {
                demo.Draw(waiting);press(result+"Back");
                Check(active(resume)&&!active("Shock"),"Missing pending status");
                press(forward);Check(active(result+"Back"),"Waiting cannot advance");
                press(result+"Back");press(leave);Check(active(result+"Back")&&!active(exit+"Confirm"),"Waiting cannot leave");
            }
            demo.Draw(View.CrossFloor);press(shock+"Footer/Confirm");
            Check(active(accept)&&read(header+"Source").Contains("第 8 层")&&!enabled(accept),"Next-floor personal choice");
            demo.Draw(View.FloorSeven);
            Check(active(accept)&&read("Map/Crown/Gaze")=="5"&&!active("Shock"),"Seventh floor");
            demo.Draw(View.Milestone);
            press(Offer(1)+"Refresh");
            Check(active(Offer(0)+"Selected")&&!enabled(Offer(1)+"Refresh")&&read(Offer(1)+"Name")=="绝灭铭刻","Refresh changed another slot");
            press(accept);Check(!enabled(confirm)&&active(page+"Tiers"),"Gift needs an item");
            press(page+"Tiers/Tier2");press(Slot(1)+"Choose");press(Slot(1)+"Inspect");
            Check(active(details+"Art")&&!enabled(back)&&!enabled(confirm),"Relic details");
            press(details+"Back");
            Check(Focused(Slot(1)+"Inspect")&&active(Slot(1)+"Choose/Selected"),"Relic detail focus");
            press(fold);press(resume);
            Check(active(page+"Tiers/Tier2/Chosen")&&enabled(confirm),"Lost tier or selected relic");
            press(back);
            Check(active(Offer(0)+"Selected")&&Focused(Offer(0)+"Choose")&&!enabled(Offer(1)+"Refresh"),"Lost milestone draft");
            press(Offer(0)+"Refresh");Check(!enabled(accept)&&read(Offer(0)+"Name")=="异界来客","Refreshing selected slot");
            press(Offer(1)+"Choose");press(accept);
            Check(read(page+"Available").StartsWith("可选 9 张")&&!active(page+"Tiers"),"Unenchanted main cards only");
            press(Slot(0)+"Choose");press(confirm);
            Check(read(result+"Result").Contains("第 2 张")&&read(result+"Result").Contains("绝灭"),"Wrong etching target");

            demo.Draw(View.Purify);
            Check(read(page+"Available").StartsWith("可选 9 张")&&read(Slot(1)+"Choose/Card/Tag").Contains("裂痕"),"Burned main cards only");
            press(Slot(2)+"Choose");press(Slot(2)+"Inspect");
            Check(read(details+"Note").Contains("第 3 张")&&read(details+"Note").Contains("末日"),"Duplicate card identity");
            press(details+"Back");press(confirm);
            Check(read(result+"Result").Contains("第 3 张")&&read(result+"Result").Contains("焚毁"),"Purification target");
            demo.Draw(View.Invalidated);
            Check(!enabled(confirm)&&!active(Slot(1)+"Choose/Selected")&&read(picker+"Hint").Contains("重新选择"),"Replaced invalid original");
            Check(read(Slot(1)+"Choose/Etching")=="第 2 张　·　末日火漆","Stale deck positions after removal");
            press(Slot(1)+"Inspect");Check(read(details+"Note").Contains("主牌组第 2 张")&&read(details+"Note").Contains("末日"),"Current copy identity");
            press(details+"Back");press(page+"Pages/Next");press(Slot(0)+"Choose");press(fold);press(resume);
            Check(read(page+"Pages/Index")=="2 / 2"&&enabled(confirm),"Target paging after recovery");
            demo.Draw(View.Visitor);press(accept);
            Check(read(result+"Result").Contains("备用区")&&read(result+"Result").Contains("焚毁")&&!active(confirm),"Direct visitor receipt");
            demo.Draw(View.Pending);Check(!enabled(accept)&&!enabled(Offer(0)+"Refresh")&&read(Offer(0)+"Refresh/Count")=="1 / 1","Pending list spent a refresh");
            demo.Draw(View.Unavailable);Check(Focused(fold),"Empty exit focused by default");
            Check(!enabled(Offer(0)+"Choose")&&!enabled(Offer(2)+"Refresh")&&enabled(accept)&&read(accept+"/Label")=="无奖励退出","Confirmed empty choice");
            press(accept);Check(!active(resume)&&enabled(leave),"Empty exit");

            demo.Draw(View.Relic);press(page+"Tiers/Tier3");press(page+"Pages/Next");press(Slot(0)+"Choose");press(confirm);
            Check(read(result+"Result").Contains("3 阶"),"Gift tier receipt");
            demo.Draw(View.ExitGuest);Check(!enabled(exit+"Confirm"),"Guest can withdraw");
            press(exit+"Back");press(leave);Check(!enabled(exit+"Confirm"),"Guest reentry");
            demo.Draw(View.CardInfo);
            demo.BackOneLevel();Check(Focused(Slot(1)+"Inspect")&&!active(details+"Back"),"Escape from item");
            demo.BackOneLevel();Check(Focused(Offer(2)+"Choose")&&active(Offer(2)+"Selected"),"Escape from picker");
            demo.BackOneLevel();Check(Focused(resume),"Escape from milestone");
            demo.Draw(View.Evacuate);
            Check(Focused(exit+"Back")&&read(exit+"Stat2/Value")=="45","Safe default or depth");
            demo.BackOneLevel();Check(Focused(leave)&&!active("Journey"),"Cancel withdrawal");
            press(leave);press(exit+"Confirm");
            Check(!enabled(leave)&&!enabled(result+"Back")&&read(result+"Result").Contains("45"),"Duplicate evacuation");
        }
    }
}
