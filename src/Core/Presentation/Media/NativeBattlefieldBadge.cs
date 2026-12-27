using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class FieldBadge
    {
        internal ScopeRef Scope;
        internal string Field="",Lease="",Identity="",Language="";
        internal FightManager Fight=null!;
        internal TopBarUI Bar=null!;
        internal FightUI Page=null!;
        internal object Epoch=null!;
        internal BattlefieldStatus Style=null!;
        internal BattlefieldBadge? View;
        internal int Stacks,Maximum,Percent,Bonus;
        internal bool Ready,Quiet;
        internal string? Session;
        internal long Activation;

        internal void Update(BattleFieldSnapshot current,FieldDisplayValues values,FieldCue cue)
        {
            if(View==null)return;
            if(Stacks!=current.Stacks||Maximum!=values.Maximum||Language!=Globals.Language||Percent!=values.Percent||Bonus!=values.Bonus)
            {
                if(Language!=Globals.Language)View.ClearNotice();
                Stacks=current.Stacks;Maximum=values.Maximum;Language=Globals.Language;Percent=values.Percent;Bonus=values.Bonus;
                var text=Stacks>=Maximum?Style.MaximumDescription??Style.Description:Style.Description;
                View.Bind(Style.Title.Resolve(Language),text.Resolve(Language),FieldCaption.Resolve(Language),
                    Stacks,Maximum,Style.Color,Stacks*Percent,Bonus);
            }
            if(cue==FieldCue.None)return;
            if((cue&~FieldBadgeSchedule.Reactions)!=0)
                View.Notice((cue&FieldCue.Enter)!=0?Style.Title.Resolve(Language):"",!Quiet);
            if(Style.Reactions is {} r)
            {
                if((cue&FieldCue.Charged)!=0)View.Notice(r.Charged.Resolve(Language),false);
                if((cue&FieldCue.Bloom)!=0)View.Notice(r.Bloom.Resolve(Language),false);
                if((cue&FieldCue.Crystal)!=0)View.Notice(r.Crystal.Resolve(Language),false);
            }
        }
    }
    private static readonly GuiText FieldCaption=new("场地","場地","Field","フィールド");
    private FieldBadge? badge;
    private float badgeRetry;
    private string badgeSubject="";

    private void DropBadge()
    {
        var b=badge;badge=null;
        if(b==null)return;
        if(b.View!=null){b.View.gameObject.SetActive(false);Object.Destroy(b.View.gameObject);}
        player.Stop(b.Lease);
    }

    private bool BadgeLive(FieldBadge b)=>badge==b&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&battle.Equals(b.Scope)&&
        scopes.IsLive(b.Scope)&&b.Fight!=null&&!b.Fight.IsFake&&CardSceneHistory.Active(b.Fight.fightType)&&!FightUI.IsReset&&
        ReferenceEquals(FightManager.Instance,b.Fight)&&ReferenceEquals(b.Fight.TempVarsMap,b.Epoch)&&b.Page!=null&&b.Page.isActiveAndEnabled&&
        ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),b.Page)&&b.Bar!=null&&b.Bar.isActiveAndEnabled&&
        ReferenceEquals(UIManager.Instance?.GetUI<TopBarUI>("TopBarUI"),b.Bar);

    // The authoritative status remains available independently of personal scenery and its streaming lease.
    private void RefreshBadge(ScopeRef scope,BattleFieldSnapshot active,bool changed,bool quiet)
    {
        var rule=careers.ActiveDisplay(scope,active);
        void Update(FieldBadge target,BattleFieldSnapshot state,FieldDisplayValues values)
        {
            if(target.View==null)return;
            var cue=badgeNotice.Take(fieldCursor,state.Revision,Time.unscaledTime);
            target.Update(state,values,cue);
        }
        if(badge is {} old)
        {
            if(!BadgeLive(old)||old.Field!=active.Field||old.Ready&&old.View==null||rule.Maximum<=0||
                old.Session!=fieldCursor.Session||old.Activation!=fieldCursor.Activation||old.Style.Emblem.Id.Provider.Value!=rule.Provider)DropBadge();
            else if(!changed&&(!old.Ready||badgeRetry<=0||Time.unscaledTime<badgeRetry))
            {Update(old,active,rule);return;}
        }
        if(!changed&&badge==null&&badgeSubject==active.Field&&Time.unscaledTime<badgeRetry)return;
        badgeSubject=active.Field;badgeRetry=0;
        var fight=FightManager.Instance;var ui=UIManager.Instance;
        var bar=ui?.GetUI<TopBarUI>("TopBarUI");var page=ui?.GetUI<FightUI>("FightUI");
        if(rule.Maximum<=0||fight==null||fight.IsFake||FightUI.IsReset||!CardSceneHistory.Active(fight.fightType)||
            bar==null||!bar.isActiveAndEnabled||page==null||!page.isActiveAndEnabled){DropBadge();return;}
        var style=media.FieldStatus(active.Field,rule.Provider);
        if(style==null){DropBadge();badgeRetry=Time.unscaledTime+2;return;}
        var asset=media.FieldEmblem(scope,active.Field,rule.Provider);
        if(badge is {} same&&same.Identity==(asset?.Identity??"")&&same.Style==style)
        {
            // Suppress a pending flash without shortening a static reaction caption.
            if(quiet&&!same.Quiet)same.View?.Notice("",false);
            same.Quiet=quiet;Update(same,active,rule);
            if(asset==null)badgeRetry=Time.unscaledTime+2;
            return;
        }
        DropBadge();
        var b=new FieldBadge{Scope=scope,Field=active.Field,Bar=bar,Fight=fight,Epoch=fight.TempVarsMap,Page=page,
            Lease="field-badge/"+(++serial),Identity=asset?.Identity??"",Style=style,Session=fieldCursor.Session,Activation=fieldCursor.Activation,Quiet=quiet};
        badge=b;
        if(asset!=null)player.Probe(asset,b.Lease,Ready);
        else Ready(false);
        void Ready(bool ok)
        {
            if(badge!=b)return;
            try{Mount(ok);}
            catch(System.Exception error)
            {
                if(badge==b){DropBadge();badgeRetry=Time.unscaledTime+2;}
                Diag.For(log,"presentation.icon-unavailable")?.Write(("field",b.Field),("reason",error.GetBaseException()));
            }
        }
        void Mount(bool ok)
        {
            if(!BadgeLive(b)||fieldCursor.Session!=b.Session){DropBadge();badgeRetry=Time.unscaledTime+1;return;}
            var current=fieldReader!.ReadField(scope);
            var info=current.IsSuccess?careers.ActiveDisplay(scope,current.Value):default;
            if(!current.IsSuccess||current.Value.Field!=b.Field||current.Value.Stacks<=0||info.Maximum<=0||
                media.FieldStatus(b.Field,info.Provider)!=style||
                media.FieldEmblem(scope,b.Field,info.Provider)?.Identity!=asset?.Identity||
                bar.transform.Find("Content") is not RectTransform host||
                host.Find("PlayerStatus/FightStatus/Health/background") is not RectTransform solo||
                host.Find("PlayerStatusList") is not RectTransform party||host.Find("Buttons") is not RectTransform buttons)
            {DropBadge();return;}
            var sprite=ok&&asset!=null?player.SpriteFor(asset):null;
            if(sprite==null){b.Identity="";badgeRetry=Time.unscaledTime+2;}
            var font=host.GetComponentInChildren<TMP_Text>(true)?.font;
            b.View=BattlefieldBadge.Create(host,solo,party,buttons,child=>child.gameObject!=bar.statusPrefab&&
                child.TryGetComponent<Witch.TopStatusItem>(out _),sprite,font);
            b.Ready=true;Update(b,current.Value,info);b.View.gameObject.SetActive(true);
        }
    }
}
