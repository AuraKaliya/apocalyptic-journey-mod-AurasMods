using System;
using System.Linq;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Adventure.Worlds;
using TMPro;
using UnityEngine;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation;

internal sealed partial class JourneyWindow
{
    private void DrawSetup()
    {
        if(screen==Page.Prologue)
        {
            view.SkyGate(Art(Definition.Gate));
            view.Prelude(Head,T(Definition.Prologue));
            Key(view.Root,L("跳过","跳過","Skip","スキップ"),810,-475,206,Back);
            return;
        }
        DrawSelection();
    }

    private void EnterAccount()
    {
        if(screen!=Page.Role||dirty||!ProfileMatches())return;
        if(current!=null)
        {
            if(!Me.Selected&&!Host&&selectionDeadline<=0)
            {
                selectionDeadline=Time.unscaledTime+6;
                carousel?.Waiting(HostDecides);
                if(!link.Submit(Frame.Order(link.Local,"select")))Problem("sync");
            }
            return;
        }
        OpenWorld(null,false);
    }
    AdventureSaveSummary? savePrompt;
    bool confirmWorld;
    Result<Unit> RequestWorldSave(AdventureSaveSummary expected,SaveCommand command)
    {
        if(Open&&ProfileMatches()&&CapturesInput&&!dirty&&!link.Switching)
        {
            if(command==SaveCommand.Save&&Host&&link.Party!.Save.Id==expected.SaveId)
            {
                link.Party.Flush();
                return Result<Unit>.Success(Unit.Value);
            }
            if(command!=SaveCommand.Save&&screen==Page.Role&&current==null&&!Host&&choiceArmed&&
                (expected.CanContinue||command==SaveCommand.New))
            {
                savePrompt=expected;confirmWorld=command==SaveCommand.New;Go(Page.Save);
                return Result<Unit>.Success(Unit.Value);
            }
        }
        return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"当前世界窗口不可用。");
    }
    void WorldSaveDialog()
    {
        var snapshot=savePrompt!;
        view.Backdrop(Art(Definition.Atlas),.62f);
        var pane=view.Plate(view.Root,0,0,1020,446,true);
        string start=L("开新档","開新檔","New game","新しく始める");
        bool choose=snapshot.CanContinue&&!confirmWorld;
        view.Heading(pane,Head,0,143,912,43);
        string text=!snapshot.CanContinue&&snapshot.Status!=AdventureSaveStatus.Empty?
            L("当前存档无法读取。原文件会保留，是否开新档？","目前存檔無法讀取。原檔會保留，是否開新檔？",
              "This save cannot be loaded. Start a new game and keep the old files?","読み込めません。元のデータを残して新しく始めますか？"):
            !choose?L("原存档会保留。将新旅途设为当前进度吗？","原存檔會保留。將新旅途設為目前進度嗎？",
                "Keep the previous save and start a new journey?","前のデータを残して、新しい旅を始めますか？"):
            snapshot.Status==AdventureSaveStatus.Backup?L("主存档无法读取。要从备份继续旅途吗？","主存檔無法讀取。從備份繼續旅途嗎？",
                "Continue from the backup?","予備のデータから再開しますか？"):
                L("要继续上次的旅途吗？","要繼續上次的旅途嗎？","Continue your last journey?","前回の旅を続けますか？");
        view.Text(pane,text,0,25,926,122,31);
        view.Preferred=Key(pane,BackLabel,choose?-314:-200,-116,276,Back,!choose);
        if(choose)view.Preferred=Key(pane,L("继续游戏","繼續遊戲","Continue","続きから"),0,-116,288,()=>OpenWorld(snapshot,false),true);
        Key(pane,start,choose?314:200,-116,284,()=>{
            if(choose){confirmWorld=true;dirty=true;}
            else OpenWorld(snapshot,true);
        });
    }
    void OpenWorld(AdventureSaveSummary? expected,bool startNew)
    {
        if(link.Switching||Host||current!=null||!ProfileMatches()||!catalog.Owner!.IsAuthority)return;
        try
        {
            var files=catalog.Storage(profile);
            if(expected==null)
            {
                expected=files.Inspect();
                Diag.For(log,"mode.save-selection")?.Write(("mode",Definition.Id),("status",expected.Status));
                if(expected.Status!=AdventureSaveStatus.Empty){savePrompt=expected;confirmWorld=false;Go(Page.Save);return;}
            }
            var save=files.Open(WorldConnection.Clean(GameConfigManager.Instance?.PlayerName,"P1"),out bool backup,expected,startNew);
            savePrompt=null;
            var owner=catalog.Owner;
            var world=Definition;
            link.Host(new WorldParty(world,save,snapshot=>{
                if(catalog.Owner!=owner||!owner.IsAuthority||!ProfileMatches()||Definition!=world||profile!=snapshot.Owner)
                    throw new UnauthorizedAccessException("World host changed");
                files.Write(snapshot);
            }));
            if(backup)Notify(L("已从备份恢复","已從備份恢復","Loaded from backup","予備から復元しました"));
        }
        catch(Exception e)
        {
            Diag.For(log,"data.file.failed")?.Write(("provider",catalog.Owner!.Provider),("module",catalog.Owner.Module),("reason",e));
            Problem(e is System.UnauthorizedAccessException?"access":e is System.IO.InvalidDataException?"damaged":
                e is System.IO.PathTooLongException or System.IO.DirectoryNotFoundException?"path":"save");
            return;
        }
    }
    private void ExitDialog()
    {
        view.Backdrop(Art(Definition.Atlas),.62f);
        var pane=view.Plate(view.Root,0,0,946,418,true);
        view.Heading(pane,LeaveLabel,0,132,822,41);
        if(walk.Pending)
        {
            view.Text(pane,L("正在等待房主确认最后的位置。现在离开可能回到上次确认的位置。","正在等待房主確認最後的位置。現在離開可能回到上次確認的位置。",
                "Waiting for the host. Leaving now may restore your last confirmed position.",
                "ホストの位置確認待ちです。退出すると直前の位置に戻ることがあります。"),0,22,850,112,29);
            Key(pane,BackLabel,-195,-110,330,Back,true);
            Key(pane,L("仍然离开","仍然離開","Leave anyway","そのまま退出"),195,-110,330,()=>Close(true,true));
            return;
        }
        if(flushFailed)
        {
            string warning=Frame.Blocked?L("本轮结算保存失败。现在离开可能丢失伤害、奖励和本轮结果。","本輪結算儲存失敗。現在離開可能失去傷害、獎勵和本輪結果。",
                "Round not saved. Leaving may lose all damage, rewards and this round’s result.","結果の保存に失敗。退出するとダメージや報酬が失われる場合があります。"):
                Frame.Running?L("行动进度保存失败。现在离开可能回到上次保存的时刻与位置。","行動進度儲存失敗。現在離開可能回到上次儲存的時刻與位置。",
                "Leaving may restore the last saved timer and positions.","退出すると最後に保存された時間と位置に戻る場合があります。"):
                L("位置保存失败。放弃移动记录会回到上次保存的位置。","位置儲存失敗。放棄移動記錄會回到上次儲存的位置。",
                "Position not saved. Discarding movement restores the last saved position.",
                "位置を保存できません。破棄すると前回の位置に戻ります。");
            view.Text(pane,warning,0,25,854,116,30);
            Key(pane,BackLabel,-304,-112,238,Back,true);
            Key(pane,L("重试","重試","Retry","再試行"),-37,-112,230,()=>Close(true));
            Key(pane,L("放弃保存并离开","放棄儲存並離開","Discard and exit","破棄して退出"),265,-112,326,()=>Close(true,true));
            return;
        }
        view.Text(pane,Host?L("保存当前进度并结束所有人的旅途？","儲存目前進度並結束所有人的旅途？",
            "Save and close this world for everyone?","全員の進行を保存して世界を閉じますか？"):
            L("离开后，角色进度由房主保留。","離開後，角色進度由房主保留。",
                "Your character stays in this world.","キャラクターはこの世界に残ります。"),0,22,850,100,31,0xfff6e1);
        Key(pane,BackLabel,-195,-110,330,Back,true);
        Key(pane,LeaveLabel,195,-110,330,()=>Close(true));
    }
    private Action OnPage(Action callback)
    {
        var source=view;
        return ()=>{if(view==source&&Open&&interactive&&!dirty&&CanInteract())Guard(callback);};
    }
    private void DrawWorld(TravelWorldView? street)
    {
        var d=Definition;
        area=d.Sites.FirstOrDefault(p=>p.Id==Frame.Site);
        interact=passage=null;route="";
        if(area==null)DrawMap();
        else DrawStreet(area,street);
        bool battle=Frame.Round>0;
        if(!battle)
        {
            string title=area==null?WorldMap:Me.Room!=""?T(d.Interior.Name):Place(area.Id);
            view.Waymark(title,Clock(Frame.Hour),Art(d.Magic.Seal));
            int i=0;
            if(Frame.Members.Count>1)foreach(var member in Frame.Members)
            {
                string state=!member.Selected?L("选角","選角","Choosing","選択中"):
                    Frame.Target!=""?(member.Ready?L("就绪","就緒","Ready","準備完了"):L("集合中","集合中","Gathering","集合中")):
                    member.Room!=""?T(d.Interior.Name):member.Id==Frame.Host?L("房主","房主","Host","ホスト"):L("同行","同行","Ally","同行");
                view.Companion(i++,Frame.Members.Count,Art(d.Avatar),member.Name,state,member.Id==link.Local);
            }
            if(area==null)
            {
                if(Host)Key(view.Root,InviteLabel,795,-459,248,Invite);
                if(Host&&Frame.Closed!=""&&Frame.EveryoneSelected)
                    view.Camp(L("扎营至明早","紮營至明早","Camp till dawn","翌朝まで野営"),OnPage(()=>Run("rest")));
            }
        }
        var book=view.BookShortcut(TomeLabel,area==null?-812:battle?-795:795,area==null?-457:battle?341:-455,OnPage(()=>OpenBook(0)));
        book.name="WorldAction.Book";
        if(view.Preferred==null)view.Preferred=book;
        if(Frame.Target!="")Gather();
        else if(confirmingRetreat)RetreatDialog();
        else if(bookOpen)DrawBook();
    }
    private void Gather()
    {
        var s=Definition.Sites.FirstOrDefault(x=>x.Id==Frame.Target);
        int cost=s==null||Frame.Visited.Contains(s.Id)?0:s.Hours;
        var pane=view.Rally(L("全员同行","全員同行","Travel together","全員で移動"),Place(Frame.Target)+(cost==0?"":"   +"+cost+" h"),
            L("已准备 ","已準備 ","Ready ","準備完了 ")+Frame.Members.Count(p=>p.Ready)+" / "+Frame.Members.Count);
        int index=0;
        foreach(var member in Frame.Members)view.ReadySlot(pane,index++,Frame.Members.Count,member.Name,member.Ready);
        if(Host)
        {
            var cancel=Key(pane,L("取消集合","取消集合","Cancel","中止"),-198,-191,330,()=>{
                if(Time.unscaledTime<guardCancelUntil){Problem("sync");return;}
                Run("cancel");
            },false,"Cancel");
            string leave=L("全队出发","全隊出發","Depart","出発");
            var depart=Frame.AllReady?view.Gold(pane,leave,198,-191,312,OnPage(()=>Run("depart"))):
                Key(pane,leave,198,-191,330,null);
            depart.name="WorldAction.Depart";
            view.Preferred=Frame.AllReady?depart:cancel;
        }
        else view.Preferred=Key(pane,Me.Ready?L("取消准备","取消準備","Not ready","準備を解除"):L("准备","準備","Ready","準備完了"),0,-191,355,()=>{if(Time.unscaledTime>=guardConsentUntil)Run("ready");},!Me.Ready);
    }
    string WaitingForRole=>L("等待旅伴选角","等待旅伴選角","Choosing hero","仲間が選択中");
    string HostDecides=>L("等待房主","等待房主","Host decides","ホスト待ち");
    string NextLabel=>L("下一站","下一站","Next","次の目的地");
    string Cost(WorldSite s)=>Frame.Visited.Contains(s.Id)||s.Hours==0?"":"   +"+s.Hours+" h";
    private void DrawMap()
    {
        var d=Definition;
        var drag=view.Map(Art(d.Atlas));
        view.Veil();
        var selected=d.Sites.FirstOrDefault(p=>p.Id==site)??Frame.Next(d)??d.Sites[0];
        site=selected.Id;
        bool Locked(WorldSite s)=>Frame.IsClosed(d,s.Kind)||s.Requires!=""&&!Frame.Visited.Contains(s.Requires);
        drag.Move=delta=>{offset+=delta;FitMap();};
        drag.Zoom=Zoom;
        UnityEngine.UI.Button? selectedPin=null;
        foreach(var s in d.Sites)
        {
            var button=view.Landmark(T(s.Title),s.X,s.Y,s==selected,Locked(s),OnPage(()=>{
                site=s.Id;
                if(zoom>1)offset=new Vector2(960-s.X,s.Y-540)*zoom;
                dirty=true;
            }));
            if(s==selected)selectedPin=button;
        }
        string action=Locked(selected)?L("尚未开放","尚未開放","Locked","未開放"):
            !Frame.EveryoneSelected?WaitingForRole:!Host?HostDecides:
            Frame.Members.Count==1?L("前往","前往","Visit","移動"):L("发起集合","發起集合","Gather","招集");
        var caption=Frame.IsClosed(d,selected.Kind)?ClosedToday:Locked(selected)?L("先完成 ","先完成 ","Complete ","先に完了 ")+Place(selected.Requires):T(selected.Description);
        var next=Frame.Next(d);
        string tag=next==selected?NextLabel+"   ·   ":Frame.Visited.Contains(selected.Id)?L("已探索","已探索","Explored","探索済")+"   ·   ":"";
        view.Location(tag+T(selected.Title)+Cost(selected),caption,action,
            Host&&Frame.EveryoneSelected&&!Locked(selected)?OnPage(()=>Run("gather",selected.Id)):null,Art(selected.Landscape(Frame.Wins)));
        if(view.Preferred==null)view.Preferred=selectedPin;
        Key(view.Root,"−",684,-341,63,()=>Zoom(-.25f));
        Key(view.Root,"+",862,-341,63,()=>Zoom(.25f));
        Key(view.Root,L("复位","復位","Reset","戻す"),763,-341,110,()=>{zoom=1;offset=Vector2.zero;FitMap();});
        FitMap();
    }
    private void DrawStreet(WorldSite region,TravelWorldView? street)
    {
        var d=Definition;
        bool battle=Frame.Round>0;
        var inside=Me.Room!="";
        var far=inside?Definition.Interior.Background:region.Landscape(Frame.Wins);
        view.Scene(Art(far),!inside&&region.Kind==WorldSiteKind.Town?Art(Definition.Foreground):null,
            Frame.Hour%24<6||Frame.Hour%24>=19,!inside&&region.Street!=""?Art(region.Street):null,
            inside?82:region.FloorDepth,battle);
        view.Atmosphere(inside?TravelLight.Weather.Interior:region.Kind==WorldSiteKind.Town?TravelLight.Weather.Garden:
            region.Kind==WorldSiteKind.Relay?TravelLight.Weather.Frost:Frame.Wins>0?TravelLight.Weather.Dawn:TravelLight.Weather.Fire);
        if(!inside&&region.Lantern!="")
            view.PlaceLight(Art(region.Lantern),new Vector2(region.LanternX,region.LanternY)*.001f);
        if(!inside)
        {
            var hit=view.Ground();
            var source=view;
            hit.End=(point,dragged)=>{
                if(dragged||dirty||source!=view||Frame.Target!=""||!interactive||!CanInteract()||bookOpen||confirmingRetreat||
                    battle&&(!Frame.Running||Frame.Held||Me.Health<=0||Me.Waiting||!Me.Played))return;
                CancelApproach();
                destination=TravelMotor.Aim(positions[link.Local],view.Point(point,null),view.Post);
            };
        }
        var group=Frame.Members.Where(p=>p.Selected&&p.Room==Me.Room&&(!battle||!p.Waiting)).ToList();
        var sheets=new TravelWorldView.Sheets(Definition.Gait,Art);
        foreach(var id in positions.Keys.Where(id=>group.All(member=>member.Id!=id)).ToArray())positions.Remove(id);
        for(int n=0;n<group.Count;n++)
        {
            var member=group[n];
            var at=NetworkPoint(member);
            if(inside)at=new Vector2(.5f+(n-(group.Count-1)*.5f)*.18f,n%2==0?.38f:.77f);
            else if(member.Id==link.Local&&walk.Pending&&positions.TryGetValue(member.Id,out var predicted))at=predicted;
            positions[member.Id]=at;
            var facing=inside?WorldFacing.Front:member.Id==link.Local&&walk.Pending?walk.Facing:member.Facing;
            var walker=view.AddWalker(member.Id,sheets,member.Name,member.Id==link.Local,Frame.Members.IndexOf(member),at,facing);
            if(battle&&member.Health>0)walker.BattleStance(.46f-(Time.unscaledTime-enterAt),member.Health<=d.Vitality/4);
            float elapsed=Time.unscaledTime-hitAt;
            if(!reactions.TryGetValue(member.Id,out var reaction))reaction=(member.Reaction,member.EchoSource);
            if(battle&&member.Health<=0&&(reaction.Kind!=WorldReaction.Down||elapsed>=.72f))walker.Hide();
            else if(elapsed<1.45f&&region.Kind==WorldSiteKind.Encounter)
            {
                if(elapsed<.345f&&releasedPoses.TryGetValue(member.Id,out var release))
                    walker.BeginRecovery(release.Pose,release.Art,release.Left);
                walker.React(reaction.Kind,reaction.Source,battle&&member.Health<=0);
            }
        }
        view.Pan(inside||!positions.TryGetValue(link.Local,out var own)?Vector2.one*.5f:own);
        if(street!=null)view.ResumeStreet(street);
        if(battle)
        {
            DrawRite(sheets);
            view.Arrange(Time.unscaledTime);
            return;
        }
        if(region.Kind==WorldSiteKind.Encounter&&Time.unscaledTime-hitAt<1.45f&&Frame.Outcome is "victory" or "defeat")
        {
            bool won=Frame.Outcome=="victory";
            view.MirrorPose=lastEnemyPose;
            view.Finale(Art(d.Trial.EnemyArt),won,won?L("击破","擊破","Shattered","撃破"):"",lastBlow);
            view.Settle(Time.unscaledTime-hitAt);
        }
        var next=Frame.Next(Definition);
        bool canLead=Host&&Frame.EveryoneSelected;
        string prompt;
        if(region.Kind==WorldSiteKind.Town)
        {
            prompt=T(inside?Definition.Interior.Leave:Definition.Interior.Enter);
            if(!inside&&Definition.Magic.Leaf(Frame.Closed)?.Effect==WorldFold.Sanctuary)prompt=ClosedToday;
            else interact=()=>Approach("room");
        }
        else if(region.Kind==WorldSiteKind.Relay)
        {
            bool done=Frame.Visited.Contains(region.Id);
            prompt=T(done?Definition.Relay.Completed:Definition.Relay.Action);
            if(!done&&canLead)interact=()=>Approach("explore");
        }
        else
        {
            prompt=L("迎战","迎戰","Face trial","挑戦する");
            if(canLead)interact=()=>Approach("fight");
        }
        bool onward=canLead&&next!=null&&next.Id!=region.Id&&!inside&&Frame.Visited.Contains(region.Id)&&!Frame.IsClosed(d,next.Kind);
        var point=new Vector2(region.ApproachX,region.ApproachY)*.001f;
        void Use(UnityEngine.UI.Button button)=>Hint(button,"E","X");
        objective=point;
        if(region.Kind==WorldSiteKind.Relay)
            view.Mirror(Art(d.Magic.Seal),Frame.Visited.Contains(region.Id),Frame.Host);
        if(inside)
        {
            view.Preferred=Key(view.Root,prompt,0,-444,342,interact,true);
            Hint(view.Preferred,"E   "+prompt,"X   "+prompt);
        }
        else
        {
            if(!onward||region.Kind==WorldSiteKind.Town)
            {
                var entry=view.PointOfInterest(point,prompt,interact==null?null:OnPage(interact),region.Kind.ToString());
                if(interact!=null)Use(entry);
            }
            if(onward)
            {
                objective=region.Kind==WorldSiteKind.Town?Arch:point;
                route=next!.Id;
                passage=()=>Approach("next");
                string exit=T(next.Title)+"   ›";
                Use(view.PointOfInterest(objective,exit,OnPage(passage),"Route"));
            }
            if(interact!=null||passage!=null)
            {
                string guide=L("引路","引路","Guide","道案内");
                var way=view.GuideShortcut(guide,OnPage(ShowWay));
                way.name="WorldAction.Guide";
                Hint(way,"G","Y");
            }
            else if(!Frame.EveryoneSelected||!Host)
                view.Text(view.Root,Frame.EveryoneSelected?HostDecides:WaitingForRole,0,-456,546,55,25);
        }
        if(Me.Health<d.Vitality)
        {
            view.Meter(view.Root,-776,389,220,(float)Me.Health/d.Vitality,0x7bedd5);
            view.Text(view.Root,Me.Health+" / "+d.Vitality,-612,389,108,37,21);
        }
        view.Arrange(Time.unscaledTime);
    }
    private void RetreatDialog()
    {
        var pane=view.Modal(L("全队撤离","全隊撤離","Withdraw party","全員撤退"),Place(Frame.Site),
            L("撤离会结束本次试炼，全队都无法获得本场历练。","撤離會結束本次試煉，全隊都無法獲得本場歷練。",
              "End the trial for everyone without EXP?","全員の試練が終了し、経験を得られません。"));
        view.Preferred=Key(pane,BackLabel,-183,-161,313,()=>{confirmingRetreat=false;dirty=true;},true);
        Key(pane,L("确认撤离","確認撤離","Withdraw","撤退する"),183,-161,313,()=>Run("retreat"));
    }
}
