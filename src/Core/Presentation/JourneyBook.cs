using System;
using System.Linq;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class JourneyWindow
{
    bool bookOpen;
    int chapter,pick,partyPage;
    string TomeLabel=>L("魔女书卷","魔女書卷","Grimoire","魔女の書");
    string InviteLabel=>L("联机协作","聯機協作","Co-op","マルチ");
    string ClosedToday=>L("今日关闭，明早重开","今日關閉，明早重開","Closed until dawn","明朝まで休業");
    string Experience=>L("历练 ","歷練 ","EXP ","経験 ")+Me.Experience;
    string PagesTitle=>L("书页","書頁","Pages","頁");
    string SpellTitle=>L("术式","術式","Spells","術式");
    void Invite()
    {
        if(!Host)Notify(L("由房主邀请好友","由房主邀請好友","Only the host can invite","招待はホストのみ"));
        else if(Frame.Members.Count>=4)Notify(L("房间已满","房間已滿","Party full","満員です"));
        else link.Invite();
    }
    void OpenBook(int section)
    {
        if(Frame.Target!="")return;
        sounds?.Play(WorldCue.Page,bookOpen?.42f:.68f,bookOpen?1.24f:1);
        CancelApproach();bookOpen=true;chapter=section;pick=partyPage=0;dirty=true;
        if(section==2&&Frame.Leaf!="")pick=Definition.Magic.Leaves.ToList().FindIndex(x=>x.Id==Frame.Leaf);
    }
    void ShutBook(){sounds?.Play(WorldCue.Page,.36f,.9f);bookOpen=false;dirty=true;}
    private void DrawBook()
    {
        var d=Definition;var a=d.Magic;
        var sheet=view.OpenTome(Art(a.Book));
        string[] tabs={L("旅程","旅程","Journey","旅程"),SpellTitle,PagesTitle,L("队伍","隊伍","Party","仲間"),L("行囊","行囊","Bag","持ち物")};
        for(int i=0;i<tabs.Length;i++)
        {
            int n=i;
            var tab=view.Chapter(sheet,i,tabs[i],i==chapter,OnPage(()=>OpenBook(n)));
            tab.name="WorldAction.Chapter"+n;
            if(i==chapter)view.Preferred=tab;
        }
        view.CloseTome(sheet,BackLabel,OnPage(ShutBook)).name="WorldAction.CloseTome";
        void Ink(string s,float x,float y,float w,float h,float size,int color=0x41273b)
            =>view.Text(sheet,s,x,y,w,h,size,color);
        void H(string s,float x)=>view.FolioHeading(sheet,s,x);
        Button PageButton(string text,float x,float y,float width,Action? act,bool selected,string focus,bool entry=false)
        {
            var button=view.PageAction(sheet,text,x,y,width,act==null?null:OnPage(act),selected,entry?TravelWorldView.BookAction.ListEntry:TravelWorldView.BookAction.Ordinary);
            button.name="WorldAction."+focus;
            return button;
        }
        string Unlock(WorldUnlock key)=>key switch
        {
            WorldUnlock.Shop=>L("走进药铺","走進藥鋪","Visit the shop","薬屋へ入る"),
            WorldUnlock.Relay=>L("校准环日镜","校準環日鏡","Align the mirror","鏡を調整する"),
            WorldUnlock.Win=>L("击破失控的环日镜","擊破失控的環日鏡","Win a trial","鏡に勝利する"),
            _=>T(d.HeroName)
        };
        if(chapter==0)
        {
            H(WorldMap,-351);
            view.Illustration(sheet,Art(d.Atlas),-351,91,477,213);
            Ink(Place(Frame.Site)+"    ·    "+Clock(Frame.Hour),-351,-65,537,56,28);
            var next=Frame.Next(d);
            var note=Frame.Round>0?
                L("红区落下前走出范围，或踏进任意昨日回响。","紅區落下前走出範圍，或踏進任意昨日回響。",
                    "Move clear or step into an echo before impact.","着弾までに赤い範囲を出るか残響に入る。"):
                Frame.Wins>0?T(d.Trial.FirstWin):next==null?Unlock(WorldUnlock.Win):
                NextLabel+"  ·  "+T(next.Title)+Cost(next);
            Ink(note,-351,-146,518,105,28);
            if(Host&&Frame.Site!=""&&Frame.Round==0)
                PageButton(WorldMap,-351,-252,355,Frame.EveryoneSelected?()=>{ShutBook();Run("gather");}:null,false,"BookMap");
            else Ink(Host?Head:HostDecides,-351,-252,436,62,28);
            H(T(d.HeroName),351);
            view.Illustration(sheet,Art(d.Avatar),351,114,156,156);
            Ink("HP "+Me.Health+" / "+d.Vitality+"     ·     "+Experience,351,-3,528,54,31);
            Ink(L("已发现","已發現","Visited","探索済み")+" "+Frame.Visited.Length+" / "+d.Sites.Count+
                "      "+L("试炼胜利","試煉勝利","Victories","勝利")+" "+Frame.Wins,351,-65,521,56,26);
            Ink(a.Leaf(Frame.Closed) is {} closed?T(closed.Name)+"   ·   "+ClosedToday:
                string.Join("  ·  ",Me.Cards.Select(k=>T(a.Spell(k)!.Name))),351,-145,520,89,25);
            if(Host&&Frame.Round==0&&(area?.Kind==WorldSiteKind.Town&&Me.Room==""||area==null&&Frame.Closed!=""))
                PageButton(L("休息至明早","休息至明早","Rest until dawn","翌朝まで休む"),351,-252,350,
                    Frame.EveryoneSelected?()=>{ShutBook();Run("rest");}:null,false,"BookRest");
            else PageButton(SpellTitle,351,-252,337,()=>OpenBook(1),false,"BookSpells");
        }
        else if(chapter==1)
        {
            H(SpellTitle,-351);
            var atlas=Art(a.Cards);
            for(int i=0;i<a.Spells.Count;i++)
            {
                var card=a.Spells[i];int idx=i;
                bool known=Frame.Known(d,card.Unlock);
                var slot=Array.IndexOf(Me.Cards,card.Id);
                string note=!known?L("未解锁","未解鎖","Locked","未解放"):slot>=0?
                    L("已带","已帶","Slot","装備")+" "+(slot+1):ShortEffect(card);
                var b=view.SpellChoice(sheet,atlas,i,-490+i%2*276,130-i/2*161,T(card.Name),note,
                    OnPage(()=>{pick=idx;dirty=true;}),i==pick,"",260,!known);
                b.name="WorldAction.Spell"+i;
                if(i==pick)view.Preferred=b;
            }
            var choice=a.Spells[pick];
            H(T(choice.Name),351);
            view.SpellArt(sheet,atlas,pick,351,99,187);
            Ink(T(choice.Help),351,-62,492,114,27);
            if(!Frame.Known(d,choice.Unlock))
                Ink(L("解锁条件","解鎖條件","Unlock","解放条件")+"   ·   "+Unlock(choice.Unlock),351,-207,516,90,27);
            else if(Frame.Round>0||Me.Cards.Contains(choice.Id))
                Ink(Frame.Round>0?L("试炼结束后可换牌","試煉結束後可換牌","Swap outside battle","戦闘後に交換可能"):
                    L("已装备，选择其他术式可替换","已裝備，選擇其他術式可替換","Equipped. Pick another to swap.","装備中。別の術式を選んで交換。"),351,-205,501,119,27);
            else
            {
                Ink(L("选择要替换的牌","選擇要替換的牌","Choose a slot to replace","交換する札を選択"),351,-155,490,53,26);
                for(int i=0;i<3;i++)
                {
                    int slot=i;
                    PageButton(T(a.Spell(Me.Cards[i])!.Name),181+170*i,-218,156,()=>Run("equip",choice.Id,slot),false,"Equip"+slot);
                }
            }
        }
        else if(chapter==2)
        {
            H(L("折叠圣都","折疊聖都","Fold the city","街を折る"),-351);
            for(int i=0;i<a.Leaves.Count;i++)
            {
                var item=a.Leaves[i];int n=i;
                view.Illustration(sheet,Art(item.Scene),-533,136-i*153,140,99);
                var button=PageButton(T(item.Name),-251,136-i*153,344,()=>{pick=n;dirty=true;},pick==i,"Page"+i,true);
                TravelWorldView.IncludePicture(button);
                if(i==pick)view.Preferred=button;
            }
            var page=a.Leaves[pick];bool known=Frame.Known(d,page.Unlock);
            H(T(page.Name),351);
            view.Illustration(sheet,Art(page.Scene),351,91,464,204);
            Ink(T(page.Help),351,-67,500,100,28);
            if(!known)Ink(Unlock(page.Unlock),351,-194,517,88,28);
            else if(Frame.Closed!="")Ink(T(a.Leaf(Frame.Closed)!.Name)+"   ·   "+ClosedToday,351,-206,510,107,27);
            else if(!Host||Frame.Round==0||Frame.Running)
                Ink(L("每天限用一页，由房主在规划时选择。","每天限用一頁，由房主在規劃時選擇。",
                    "One per day. The host selects during planning.","1日1枚。計画時にホストが選ぶ。"),351,-209,477,100,27);
            else
            {
                Ink(L("每天一页，执行前可收回。","每天一頁，執行前可收回。","One per day. Undo before casting.","1日1枚。実行前は取り消し可。"),351,-151,524,65,23);
                bool active=Frame.Leaf==page.Id;
                PageButton(active?L("收回书页","收回書頁","Remove","取り消す"):L("准备折叠","準備折疊","Prepare fold","準備"),
                    351,-245,336,()=>{Run("fold",active?"":page.Id);ShutBook();},true,active?"Unfold":"Fold");
            }
        }
        else if(chapter==4)
        {
            var items=a.Spells.Skip(3).ToArray();
            int known=items.Count(s=>Frame.Known(d,s.Unlock));
            H(L("旅途纪念","旅途紀念","Keepsakes","旅の記念")+"   "+known+" / "+items.Length,-351);
            for(int i=0;i<items.Length;i++)
            {
                int choice=i;
                var item=items[i];
                bool found=Frame.Known(d,item.Unlock);
                if(found)view.SpellArt(sheet,Art(a.Cards),i+3,-533,136-i*153,101);
                else Ink("?",-533,136-i*153,100,74,46);
                var button=PageButton(found?T(item.Item!):Unlock(item.Unlock),-251,136-i*153,344,
                    ()=>{pick=choice;dirty=true;},pick==i,"Item"+i,true);
                TravelWorldView.IncludePicture(button);
                if(pick==i)view.Preferred=button;
            }
            var entry=items[pick];
            bool owned=Frame.Known(d,entry.Unlock);
            H(owned?T(entry.Item!):L("尚未获得","尚未獲得","Undiscovered","未入手"),351);
            string picture=entry.Unlock switch
            {
                WorldUnlock.Shop=>d.Interior.Background,
                WorldUnlock.Relay=>d.Sites.FirstOrDefault(s=>s.Kind==WorldSiteKind.Relay)?.Background??d.Atlas,
                _=>d.Sites.FirstOrDefault(s=>s.Kind==WorldSiteKind.Encounter)?.Landscape(Frame.Wins)??d.Atlas
            };
            view.Illustration(sheet,Art(picture),351,91,464,204);
            Ink(owned?T(entry.Memory!):Unlock(entry.Unlock),351,-81,501,140,26);
            PageButton(SpellTitle+"  ·  "+T(entry.Name),351,-236,370,()=>{int index=pick+3;OpenBook(1);pick=index;},false,"BookItem"+pick);
        }
        else
        {
            H(L("全员同行","全員同行","Travel together","全員同行"),-351);
            // Offline history stays in the host book. Only connected members are sent over the wire.
            var rows=Frame.Members.Select(m=>(m.Name,State:!m.Selected?L("选角","選角","Choosing","選択中"):
                m.Waiting?L("候场","候場","Waiting","待機"):m.Id==Frame.Host?L("房主","房主","Host","ホスト"):
                L("同行","同行","Here","同行"),Online:true)).ToList();
            if(Host)foreach(var hero in link.Party!.Save.Heroes)
                if(Frame.Find(hero.Player)==null)rows.Add((hero.Name,L("离线","離線","Offline","オフライン"),false));
            partyPage=Math.Min(partyPage,Math.Max(0,(rows.Count-1)/4));
            for(int i=0;i<4&&i+partyPage*4<rows.Count;i++)
            {
                var member=rows[partyPage*4+i];
                view.PartyRow(sheet,i,member.Name,member.State,member.Online);
            }
            if(rows.Count>4)
            {
                PageButton(L("上一页","上一頁","Previous","前へ"),-470,-252,184,partyPage==0?null:()=>{partyPage--;dirty=true;},false,"EarlierMembers");
                PageButton(L("下一页","下一頁","Next","次へ"),-231,-252,184,partyPage*4+4>=rows.Count?null:()=>{partyPage++;dirty=true;},false,"LaterMembers");
            }
            H(Host?L("房主","房主","Host","ホスト"):L("同行","同行","Guest","同行"),351);
            string consequence=Host?L("房主离开时会保存世界，并结束全队旅途。","房主離開時會儲存世界，並結束全隊旅途。",
                "Leaving saves and ends this session for everyone.","退出時に保存し全員の旅を終了。"):
                L("进度保存在房主的世界中。","進度儲存在房主的世界中。","The host keeps your progress.","進行状況はホストが保存。");
            view.PartyActions(sheet,consequence,InviteLabel,Host?OnPage(Invite):null,
                L("全队撤离","全隊撤離","Withdraw","撤退"),Host&&Frame.Round>0&&!Frame.Blocked?
                    OnPage(()=>{ShutBook();confirmingRetreat=true;}):null,
                LeaveLabel,OnPage(()=>{ShutBook();Go(Page.Exit);}));
        }
    }
}
