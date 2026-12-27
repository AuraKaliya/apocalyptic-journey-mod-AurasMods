using System;
using System.Linq;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Worlds;
using TMPro;
using UnityEngine;

namespace Aura.Core.Presentation;

internal sealed partial class JourneyWindow
{
    float clockAt;
    TMP_Text? timeLine;
    RectTransform? timer;
    int lastTenth=-1;
    bool CanCast(string id)=>Definition.Magic.Spell(id)?.Effect!=WorldArt.Nova||Me.Health>2;
    int CardIndex(string id)
    {
        var spells=Definition.Magic.Spells;
        for(int i=0;i<spells.Count;i++)if(spells[i].Id==id)return i;
        return 0;
    }
    private string ShortEffect(WorldSpell card)=>card.Effect switch
    {
        WorldArt.Ward=>L("守护","守護","Guard","防御"),
        WorldArt.Mend=>L("治疗","治療","Heal","回復")+" "+card.Strength,
        WorldArt.Repeat=>L("复现","復現","Repeat","再現"),
        WorldArt.Nova=>"−2 HP",
        _=>L("伤害","傷害","Hit","威力")+" "+card.Strength
    };
    private string BandTitle(int band)=>band switch
    {
        0=>L("近侧弧刃","近側弧刃","Near crescent","手前に弧刃"),
        1=>L("远侧棱枪","遠側稜槍","Far lances","奥に晶槍"),
        _=>L("全场日蚀","全場日蝕","Eclipse · all","全域に日蝕")
    };
    private static TravelWorldView.MirrorAttack Pattern(int round,WorldChorus score)=>
        new(WorldChorus.Band(round),score.Mist,score.Shatter,score.Shields.Count!=0);
    private void DrawRite(TravelWorldView.Sheets sheets)
    {
        var d=Definition;
        var art=d.Magic;
        int band=WorldChorus.Band(Frame.Round);
        var seal=Art(art.Seal);
        var fold=art.Leaf(Frame.Leaf);
        var cards=Art(art.Cards);
        var score=WorldChorus.Score(art,Frame.Chorus,Frame.Leaf,Frame.Burn);
        bool stopped=Frame.Running&&score.StopsCounter(Frame.Enemy);
        view.Arena(Art(d.Trial.EnemyArt),seal,fold!=null?Art(fold.Scene):null,Pattern(Frame.Round,score),!stopped);
        if(Frame.Running)view.LockChorus(score.Effects);
        int index=0;
        foreach(var member in Frame.Members)
        {
            if(member.Trail.Length>0)
            {
                var points=member.Trail.Select(n=>new Vector2(WorldPulse.X(n),WorldPulse.Y(n))*.001f).ToArray();
                var extra=WorldChorus.EchoDamage(d,Frame.Round,member.Prior);
                view.Echo(sheets,seal,points,index,art.EchoRadius,L("回响","回響","Echo","残響")+"  +"+extra);
            }
            if(view.Walkers.TryGetValue(member.Id,out var walker))
            {
                if(member.Health<=0)walker.Caption.gameObject.SetActive(false);
                else if(Frame.Running&&member.Played)
                {
                    var effect=score.Effects[member.Slot];
                    int hue=effect switch{
                        WorldArt.Frost=>0x91f5ff,WorldArt.Ward=>0xffdc78,WorldArt.Mend=>0x74ffc6,
                        WorldArt.Repeat=>0xd7a3ff,WorldArt.Nova=>0xff6549,_=>0xffc270};
                    view.Channel(walker,member.Slot,hue,art.Spell(member.Move)!.Effect,effect);
                }
            }
            index++;
        }
        view.Veil();
        view.Waymark(L("第 ","第 ","Round ","第 ")+Frame.Round+L(" 轮"," 輪",""," ラウンド"),
            Frame.Held?L("房主暂停","房主暫停","Paused","一時停止"):Frame.Running?
                L("行动中","行動中","Move","行動中"):L("规划中","規劃中","Planning","計画中"),seal);
        string combination=score.Mist?L("雾幕","霧幕","Mist","霧幕"):score.Delay?L("停滞","停滯","Stasis","停滞"):
            score.Shatter?L("碎冰","碎冰","Shatter","砕氷"):score.Shields.Count!=0?
            L("守护","守護","Ward","守護"):L("术式","術式","Spell","術式");
        string forecast=combination+"  "+score.Damage+L(" 伤害"," 傷害"," damage"," ダメージ")+
            (score.Healing>0?"  +"+score.Healing+" HP":"");
        if(score.Damage>=Frame.Enemy)forecast=L("足以击破","足以擊破","Finishing blow","撃破可能")+"   ·   "+forecast;
        int baseHit=d.Trial.DamageAt(Frame.Round),pressure=score.Pressure(d.Trial,Frame.Round);
        string impact=score.Mist?L("雾幕免伤","霧幕免傷","Mist blocks","霧で無効"):
            score.Delay?L("停滞","停滯","Stasis","停滞"):
            (pressure<baseHit?baseHit+" → ":"")+pressure+L(" 伤害"," 傷害"," damage"," ダメージ");
        string threat=stopped?(score.Damage>=Frame.Enemy?L("足以击破","足以擊破","Finishing blow","撃破可能"):
            L("镜光停滞","鏡光停滯","Mirror halted","鏡光停止")):BandTitle(band)+"   ·   "+impact;
        view.BossStrip(T(d.Trial.Opponent),Frame.Enemy,Frame.Capacity,threat,Frame.Running||Frame.Chorus.Length==0&&Frame.Leaf==""&&Frame.Burn==0?"":forecast);
        if(!Frame.Running)for(int i=0;i<Frame.Chorus.Length;i++)
        {
            var member=Frame.Members.FirstOrDefault(x=>x.Slot==i);
            view.Sequence(cards,i,Frame.Chorus.Length,CardIndex(Frame.Chorus[i]),T(art.Spell(Frame.Chorus[i])!.Name),
                member==null?0xb7acc4:TravelWorldView.Identity(Frame.Members.IndexOf(member)),member?.Id==link.Local);
        }
        if(Frame.Members.Count>1)for(int i=0;i<Frame.Members.Count;i++)
        {
            var m=Frame.Members[i];
            string status=!m.Selected?L("选角","選角","Choosing","選択中"):m.Waiting||m.NextRound?L("候场","候場","Waiting","待機"):m.Health==0?L("倒下","倒下","Down","戦闘不能"):
                Frame.Running?m.Health+" / "+d.Vitality:m.Played?T(art.Spell(m.Move)!.Name):L("选牌","選牌","Choosing","選択中");
            view.Squad(i,m.Name,status,m.Health,d.Vitality,!Frame.Running&&m.Played?m.Slot:-1);
        }
        view.Vitals(Art(d.Avatar),T(d.HeroName),Me.Health,d.Vitality,fold!=null?T(fold.Name):Experience);
        lastTenth=-1;timeLine=null;timer=null;
        bool outOfPlay=Me.Waiting||Me.NextRound||Me.Health<=0;
        bool warded=score.Mist||score.Delay||score.Shields.Contains(Me.Slot)||stopped;
        view.Footing(!outOfPlay,warded);
        string idle=!Frame.HasFighter?L("等待参战队友重连，或由房主撤离","等待參戰隊友重連，或由房主撤離",
            "Wait for an ally to reconnect or withdraw.","仲間の再接続を待つか撤退。"):Me.NextRound?L("本轮观战，下轮参与","本輪觀戰，下輪參與","Join next round","次のターンから参加"):Me.Waiting?L("试炼结束后归队","試煉結束後歸隊","Rejoin after battle","戦闘後に合流"):
            L("已倒下，等待队友","已倒下，等待隊友","Down · watching allies","戦闘不能");
        if(Frame.Running)
        {
            if(Frame.Resuming&&Host&&Frame.HasFighter)
                view.Preferred=Key(view.Root,L("继续执行","繼續執行","Resume","再開"),752,-447,298,()=>Run("resume"),true,"Resume");
            timeLine=view.Text(view.Root,"",0,-415,940,50,33);
            timer=view.Countdown();
            if(!Frame.HasFighter||Frame.Resuming||outOfPlay)
                view.Text(view.Root,!Frame.HasFighter||outOfPlay?idle:
                    L("可以先邀请队友，房主确认后继续计时。","可以先邀請隊友，房主確認後繼續計時。",
                      "Invite allies before the host resumes the clock.","仲間を招待後、ホストが再開。"),
                    0,-496,1030,43,24,0xfff2cf);
            else
                view.FootingHint(band==0?L("向远侧躲避","向遠側躲避","Move to the far side","奥へ移動"):
                        L("向近侧躲避","向近側躲避","Move to the near side","手前へ移動"),
                    L("回响护身","回響護身","Echo secured","残響の守り"),
                    L("已在安全区","已在安全區","Outside sweep","範囲外"),
                    L("全场日蚀","全場日蝕","Eclipse · all","全域に日蝕"),
                    stopped?L("本轮无反击","本輪無反擊","No counterattack","反撃なし"):L("术式保护","術式保護","Warded","防御中"),
                    warded,
                    L("落点确认中","落點確認中","Confirming position","位置確認中"));
        }
        else
        {
            if(outOfPlay)view.Text(view.Root,idle,0,-444,790,77,32);
            else if(!Me.Played)
            {
                for(int n=0;n<3;n++)
                {
                    string id=Me.Cards[n];var card=art.Spell(id)!;
                    bool ok=CanCast(id);
                    var btn=view.SpellChoice(view.Root,cards,CardIndex(id),-289+272*n,-452,T(card.Name),
                        ok?ShortEffect(card):L("需 3 生命","需 3 生命","Need 3 HP","HP 3 必要"),
                        ok?OnPage(()=>Run("cast",id)):null,false,(n+1).ToString());
                    btn.name="WorldAction.Card"+n;
                    if(ok&&view.Preferred==null)view.Preferred=btn;
                }
            }
            else
            {
                view.Preferred=Key(view.Root,L("撤回","撤回","Undo","取下げ")+" · "+T(art.Spell(Me.Move)!.Name),
                    -20,-449,288,()=>Run("unpick"),false,"Undo");
                view.Shift(L("提前","提前","Earlier","前へ"),true,Me.Slot>0?
                    OnPage(()=>Run("shift","",-1)):null).name="WorldAction.Earlier";
                view.Shift(L("推后","推後","Later","後へ"),false,Me.Slot+1<Frame.Chorus.Length?
                    OnPage(()=>Run("shift","",1)):null).name="WorldAction.Later";
            }
            if(Host)
            {
                Hint(Key(view.Root,PagesTitle,525,-447,213,()=>OpenBook(2),false,"Pages"),"Q  "+PagesTitle,PagesTitle);
                string execute=L("执行","執行","Cast","実行");
                if(Frame.AllPlanned)
                {
                    var release=Key(view.Root,execute,794,-447,241,()=>Run("release"),true,"Release");
                    Hint(release,"R  "+execute,execute);
                    if(Me.Played)view.Preferred=release;
                }
                else if(Me.Played||outOfPlay)
                {
                    var fighters=Frame.Members.Where(m=>!m.Waiting&&m.Health>0).ToArray();
                    view.WaitingForParty(L("等待同伴","等待同伴","Waiting","仲間を待つ"),
                        fighters.Count(m=>m.Played),fighters.Length);
                }
            }
            else view.Text(view.Root,HostDecides,666,-449,435,52,26);
            var hint=Me.Played?T(art.Spell(Me.Move)!.Help):Frame.Members.Any(x=>x.Trail.Length!=0)?
                L("镜光落下时，金圈为你免伤并追加伤害，每圈限一人","鏡光落下時，金圈為你免傷並追加傷害，每圈限一人",
                    "At impact a gold echo protects you and deals extra damage. One per circle.","着弾時に金の円で被害を防ぎ追加攻撃。各円1名のみ。"):
                band==2?L("全场日蚀无法躲开，碎冰或日轮盾可减伤，效果不叠加","全場日蝕無法躲開，碎冰或日輪盾可減傷，效果不疊加",
                    "Eclipse hits everyone. Shatter or Ward reduces damage once.","日蝕は回避不能。砕氷か日輪盾で一度だけ軽減できます。"):
                L("先选一张术式，执行时走出红区","先選一張術式，執行時走出紅區","Choose a spell. Leave the red zone during execution.","術式を選び、実行中に赤い範囲を避けよう");
            if(!outOfPlay)view.PlanningHint(hint);
        }
        if(!Frame.Running&&Time.unscaledTime-hitAt<1.45f)
        {
            string cost=costSpell!=""&&art.Spell(costSpell) is {} paid?T(paid.Name):"";
            view.Impact(dealt>0?"−"+dealt:"",loss==0?"":(loss<0?"+":"−")+Math.Abs(loss),loss<0,lastBlow,cost);
        }
        AnimateTrial();
    }
    readonly System.Collections.Generic.Dictionary<string,string> claims=new();
    bool hostEcho;
    void AnimateTrial()
    {
        int duration=Definition.Magic.ExecutionMs;
        float progress=Frame.Running?Mathf.Clamp01((Frame.Elapsed+(Frame.Held?0:Mathf.Min(.12f,Time.unscaledTime-clockAt)*1000))/duration):0;
        if(Frame.Running)progress=launches.Advance(progress);
        int index=0;
        bool mine=false;
        view.PendingFooting=Frame.Blocked||!Host&&walk.Urgent(Frame,Me,Definition.Magic.EchoRadius);
        if(Host)link.Party!.CurrentClaims(claims);
        foreach(var member in Frame.Members)
        {
            if(member.Trail.Length==0)continue;
            TravelMember? claimant=null;
            if(Host)
            {
                if(claims.TryGetValue(member.Id,out var owner))claimant=Frame.Find(owner);
            }
            else if(member.Claimant>=0)claimant=Frame.Members.FirstOrDefault(x=>x.Slot==member.Claimant);
            if(view.PendingFooting&&claimant?.Id==link.Local)claimant=null;
            bool self=claimant?.Id==link.Local;
            mine|=self;
            view.Claim(index++,claimant?.Name??"",self);
        }
        if(Host&&Frame.Running&&!Frame.Held)
        {
            if(mine&&!hostEcho)sounds?.Play(WorldCue.Chime,.45f,1.18f);
            hostEcho=mine;
        }
        // Keep the floating mirror on its last execution phase across the redraw.
        float clock=!Frame.Running&&hitAt>=0?TravelCastBeat.Duration+(Time.unscaledTime-hitAt):Time.unscaledTime;
        view.AnimateRite(clock,Time.unscaledDeltaTime,progress,Frame.Running);
        if(!Frame.Running)view.Settle(Time.unscaledTime-hitAt);
        if(timer==null||timeLine==null)return;
        timer.localScale=new Vector3(1-progress,1,1);
        int tenth=Mathf.CeilToInt((1-progress)*duration/100);
        if(tenth==lastTenth)return;
        lastTenth=tenth;
        timeLine.text=Frame.Blocked?L("正在重试保存结算","正在重試儲存結算","Retrying settlement","結果保存を再試行中"):Frame.Held?L("房主暂停","房主暫停","Paused by host","ホストが一時停止中"):
            (view.CounterStopped?L("术式生效","術式生效","Spells resolve","術式発動"):L("镜光落下","鏡光落下","Impact","着弾"))+
            "    "+(tenth*.1f).ToString("0.0")+" s";
    }
}
