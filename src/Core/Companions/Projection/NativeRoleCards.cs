using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using System.Text.RegularExpressions;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static int RoleInteger(IDictionary<string,string> vars,string key)=>
        vars.TryGetValue(key,out var n)&&int.TryParse(n,NumberStyles.Integer,CultureInfo.InvariantCulture,out var result)?result:0;
    private static int RolePrice(RoleDeckCard card,IStatusManager actor)
    {
        if(card.FixedCost.HasValue)return card.FixedCost.Value;
        if(card.Config==null)return card.Price;
        float multiplier=actor.dynamicVariables.TryGetValue("CardCost",out float factor)?factor:1f;
        if(float.IsNaN(multiplier)||float.IsInfinity(multiplier))throw new InvalidOperationException("原投影费用倍率无效。");
        var vars=card.Config.Vars;
        return (int)Math.Clamp(Math.Clamp((long)(card.Price*(double)multiplier),0,4)+(long)RoleInteger(vars,"TotalExCost")+
            RoleInteger(vars,"ExCost")+RoleInteger(vars,"OnceExCost"),0,int.MaxValue);
    }
    private static void RoleTags(RoleDeckCard card)
    {
        var tags=card.Tags;tags.Clear();tags.UnionWith(card.InstanceTags);tags.UnionWith(card.OnceTags);
        Add(card.Config);
        // The sampled card already includes its enchantment after all suppression rules.
        // Keep the script, but do not re-import the raw enchantment tags over that snapshot.
        if(!card.FrozenTags)Add(card.Enchantment);
        void Add(DataConfig? config)
        {
            if(config==null)return;
            foreach(var line in new[]{config.Vars.GetValueOrDefault("Tag",config.data.GetValueOrDefault("Tag","")),config.Vars.GetValueOrDefault("SpecialTag","")})
                foreach(var t in (line??"").Split(new[]{',','|',';','，','；',' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries))tags.Add(t);
        }
        card.Retain=tags.Contains("Retain");
        card.Burn=tags.Contains("Burnout")||tags.Contains("Fragmented")||tags.Contains("Annihilation")||card.Config?.Vars.GetValueOrDefault("NeedRemove","False")=="True";
        card.Recycle=tags.Contains("Recycle");card.Ouroboros=tags.Contains("Ouroboros");card.Combo=tags.Contains("Combo");
    }
    private static bool PrepareNativeCard(RoleDeckCard card,RoleProgramFrame frame,bool refresh)
    {
        if(card.Unavailable||!frame.Live())return false;
        if(!card.NativeProgram)return true;
        if(card.CareerProgramVersion!=null)
        {
            var program=frame.AcceptedProgram??=Aura.Core.Combat.Careers.CareerScriptBridge.Current?.CaptureActorCard(card.Id);
            if(program==null||!program.Available())throw new RoleOwnerPending("原职业牌或场地的投影声明已退出。");
            if(card.CareerProgramVersion!=program.Signature){card.CareerProgramVersion=program.Signature;card.Prepared=false;}
        }
        card.Config??=new DataConfig(card.Id,DataType.Card);
        if(card.Attachment.Length>0)card.Enchantment??=new DataConfig(card.Attachment,DataType.EnchTag);
        if(!SameRoleScript(card.Config,card.Id,card.Source,DataType.Card)||card.Enchantment!=null&&!SameRoleScript(card.Enchantment,card.Attachment,card.AttachmentSource,DataType.EnchTag))
        {card.Unavailable=true;return false;}
        if(!card.Prepared||(!card.Restored||card.CareerProgramVersion!=null)&&refresh&&card.InitializedAt!=frame.Deck.Revision)
        {
            var targets=frame.Selected;
            var original=frame.Card;
            try
            {
                frame.Selected=new[]{frame.Actor};frame.Card=card;
                RequireRoleOwners(card,frame,"InitScript");
                RunNativeRoleScript(card.Config,"InitScript",frame);
                if(card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,"InitScript",frame);
                RoleTags(card);card.Prepared=true;card.InitializedAt=frame.Deck.Revision;
            }
            finally{frame.Selected=targets;frame.Card=original;}
        }
        return true;
    }
    private static string RoleOption(RoleDeckCard card,string name)
    {
        var cfg=card.Config;
        return cfg?.Vars.TryGetValue(name,out var value)==true&&!string.IsNullOrEmpty(value)?value:cfg?.data.GetValueOrDefault(name,"")??"";
    }
    private static string ProjectionOption(RoleDeckCard card,string name)=>RoleOption(card,"Projection"+name);
    private static bool NeedsRoleTarget(RoleDeckCard card)
    {
        string mode=ProjectionOption(card,"TargetMode").ToLowerInvariant();
        if(mode.Length!=0)return mode is "singlefriendly" or "singleenemy" or "anysingleunit" or "declaredtargetset"
            or "randomenemyn" or "randomenemies" or "randomfriendlyn" or "randomfriendlies" or "randomfriends";
        return AttacksSingle(card)||
            card.Use.Any(x=>x.Target==RoleTarget.Enemy);
    }
    private static bool AttacksSingle(RoleDeckCard card)
    {
        string kind=RoleOption(card,"BaseScript");
        if(kind.Length!=0)return kind.EndsWith("AttackCardItem",StringComparison.Ordinal);
        return LiteralTargetOption(card,"BaseScript")=="AttackCardItem";
    }
    // A card in the draw pile may not have been initialized. Only read constant
    // assignments to targeting options, never execute the initialization script here.
    private static readonly Regex TargetAssignment=new(
        @"^\s*(?:self[.:])?Vars\s*(?:\[\s*[""'](?<key>BaseScript|CanEnemy|CanSelf)[""']\s*\]\s*=|[.:]set_Item\(\s*[""'](?<key>BaseScript|CanEnemy|CanSelf)[""']\s*,)\s*[""'](?<value>AttackCardItem|CommonCardItem|True|False|0|1)[""']\s*\)?\s*$",
        RegexOptions.CultureInvariant);
    private static string LiteralTargetOption(RoleDeckCard card,string key)
    {
        string value=RoleOption(card,key);
        if(value.Length!=0||card.Config==null)return value;
        return TargetOption(card.Config.data.GetValueOrDefault("InitScript","")??"",key);
    }
    internal static string TargetOption(string init,string key)
    {
        foreach(string line in init.Split(';'))
        {
            var match=TargetAssignment.Match(line);
            if(match.Success&&match.Groups["key"].Value==key)return match.Groups["value"].Value;
        }
        return "";
    }
    internal static AutoTargetUse TargetPurpose(string script,Func<string,CareerBuffPolarity> polarity)
    {
        if(script.Contains("Damage"))return AutoTargetUse.Offence;
        if(script.Contains("Heal")||script.Contains("ChangeHp"))return AutoTargetUse.Healing;
        if(script.Contains("ChangeDefence"))return AutoTargetUse.Support;
        var result=AutoTargetUse.Ordered;
        foreach(string statement in script.Split(';').Select(s=>s.Trim()).Where(s=>s.Length>0))
        {
            var tokens=ScriptLexemes.Matches(statement).Cast<Match>().Where(m=>!m.Groups["space"].Success&&!m.Groups["comment"].Success)
                .Select(t=>t.Value).ToArray();
            int i=tokens.Length>=2&&tokens[0]=="self"&&tokens[1] is "." or ":"?2:0;
            if(tokens.Length<=i+3)return AutoTargetUse.Ordered;
            if(tokens[i]=="SetStatus"&&tokens[i+2].Trim('"','\'')=="Target")continue;
            if(tokens[i]!="AddBuff"||tokens[i+1]!="(")return AutoTargetUse.Ordered;
            int offset=i+2;
            if(tokens[offset]=="DataId"&&tokens[offset+1]==".")offset+=2;
            else if(!tokens[offset].StartsWith("\"")&&!tokens[offset].StartsWith("'"))return AutoTargetUse.Ordered;
            if(tokens.Length!=offset+4||tokens[offset+1]!=","||tokens[offset+3]!=")"||
                !int.TryParse(tokens[offset+2].Trim('"','\''),out int amount)||amount<=0)return AutoTargetUse.Ordered;
            var use=polarity(tokens[offset].Trim('"','\'')) switch
            {
                CareerBuffPolarity.Positive=>AutoTargetUse.Support,
                CareerBuffPolarity.Negative=>AutoTargetUse.Offence,
                _=>AutoTargetUse.Ordered
            };
            if(use==AutoTargetUse.Ordered||result!=AutoTargetUse.Ordered&&use!=result)return AutoTargetUse.Ordered;
            result=use;
        }
        return result;
    }
    private static IStatusManager[] RoleTargets(RoleDeckCard c,RoleProgramFrame frame,bool preview=false)
    {
        var cfg=c.Config;string body=cfg?.data.GetValueOrDefault("UseScript","")??"";
        string Option(string name)=>LiteralTargetOption(c,name);
        string explicitMode=ProjectionOption(c,"TargetMode").ToLowerInvariant();
        IStatusManager[] One(IStatusManager[] units)
        {
            units=units.Where(x=>frame.Deck.Decisions.Allows(c.VirtualId,x.InstanceId)).ToArray();
            if(preview||units.Length==0)return units;
            var purpose=ProjectionOption(c,"TargetUse").ToLowerInvariant() switch
            {
                "healing"=>AutoTargetUse.Healing,
                "support"=>AutoTargetUse.Support,
                "offence"=>AutoTargetUse.Offence,
                _ when explicitMode=="singleenemy"=>AutoTargetUse.Offence,
                _=>TargetPurpose(body,CareerRuleService.Polarity)
            };
            var decision=frame.Decide(units.Select(x=>new AutoCandidate(x.InstanceId,purpose,
                frame.Allies.Contains(x),x.CurHp,x.MaxHp)));
            return units.Where(u=>u.InstanceId==decision?.Id).Take(1).ToArray();
        }
        var friends=frame.Allies.Where(x=>!ReferenceEquals(x,frame.Actor)).ToArray();
        var enemies=SeatCardTargets(c,frame);
        bool include=string.Equals(ProjectionOption(c,"IncludeSelf"),"True",StringComparison.OrdinalIgnoreCase);
        var friendSet=include?friends.Concat(new[]{frame.Actor}).ToArray():friends;
        int n=int.TryParse(ProjectionOption(c,"TargetCount"),out int actual)?Math.Clamp(actual,1,128):1;
        if(explicitMode.Length==0&&AttacksSingle(c))
        {
            bool self=string.Equals(Option("CanSelf"),"True",StringComparison.OrdinalIgnoreCase)||Option("CanSelf")=="1";
            bool enemy=!string.Equals(Option("CanEnemy"),"False",StringComparison.OrdinalIgnoreCase)&&Option("CanEnemy")!="0";
            if(frame.SeatCard?.Effect?.Kind==Aura.Core.Api.Companions.CompanionCardEffectKind.ControlTarget)
                return One(enemies);
            var allies=self?frame.Allies:friends;
            if(!enemy)return One(allies);
            return One(enemies.Concat(allies).ToArray());
        }
        switch(explicitMode)
        {
            case "self":return new[]{frame.Actor};case "notarget":return Array.Empty<IStatusManager>();
            case "singlefriendly":return One(friendSet);case "singleenemy":return One(enemies);
            case "allenemies":return enemies;case "allfriends":case "allfriendlies":return friendSet;
            case "randomenemyn":case "randomenemies":return preview?enemies:enemies.OrderBy(_=>frame.Random.Next()).Take(n).ToArray();
            case "randomfriendlyn":case "randomfriendlies":case "randomfriends":return preview?friendSet:friendSet.OrderBy(_=>frame.Random.Next()).Take(n).ToArray();
            case "anysingleunit":return One(enemies.Concat(frame.Allies).ToArray());
            case "declaredtargetset":
                var kinds=new HashSet<string>(ProjectionOption(c,"TargetSet").Split(new[]{',',';','|',' '},StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
                return (kinds.Contains("Enemies")?enemies:Array.Empty<IStatusManager>()).Concat(kinds.Contains("Friendlies")?friends:Array.Empty<IStatusManager>())
                    .Concat(include||kinds.Contains("Self")?new[]{frame.Actor}:Array.Empty<IStatusManager>()).OrderBy(x=>x.InstanceId,StringComparer.Ordinal).Take(n).ToArray();
        }
        if(body.Contains("AllTarget"))return enemies;
        if(body.Contains("AllFriends"))return frame.Allies;
        if(body.Contains("Damage")||c.Use.Any(e=>e.Target!=RoleTarget.Self))return One(enemies);
        return new[]{frame.Actor};
    }
    private static void RunRolePhase(RoleDeckCard card,string phase,RoleProgramFrame frame)
    {
        if(card.Config==null||!frame.Live())return;
        if(phase!="UseScript")
        {
            RunNativeRoleScript(card.Config,phase,frame);
            if(card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,phase,frame);
        }
        else
        {
            // Instant's native use callback bypasses the ordinary PreUseScript.
            bool timed=IsTimedTemplate(card.Tags.Contains("Instant"),frame.SeatCard?.Effect?.Kind,frame.SeatCard?.Form!=null);
            if(!timed&&card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,"PreUseScript",frame);
            int count=(int)Math.Clamp((long)(frame.Actor.dynamicVariables.TryGetValue("UseCount",out float uses)?uses:1)+RoleInteger(card.Config.Vars,"ExUseCount"),1,256);
            frame.Actor.dynamicVariables["UseCount"]=1;
            for(int i=0;i<count&&frame.Live();i++)
            {
                frame.EffectStep=i+1;
                frame.SkippedStep=null;
                if(timed){DelaySeatTemplate(card,frame);frame.Results.FinishStep(null);continue;}
                if(card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,"UseScript",frame);
                if(!RunSeatCardEffect(card,frame))RunNativeRoleScript(card.Config,"UseScript",frame);
                frame.Results.FinishStep(frame.SkippedStep);
                foreach(var grant in frame.Benefits)
                {
                    if(!frame.Live())break;
                    if(grant.Gold>0)NativeCompanions.TryCreditSeat(frame.Actor,grant.Gold);
                    frame.Deck.EarnedTruth=(int)Math.Min(int.MaxValue,(long)frame.Deck.EarnedTruth+grant.Truth);
                }
            }
            card.Config.Vars["OnceExCost"]="0";
        }
        RoleTags(card);
    }
    private static void RoleCombo(RoleProgramFrame frame)
    {
        if(!frame.Live())return;
        frame.Actor.AddBuff("buff_revelation",1);
        var draw=frame.Deck.Draw;int index=draw.FindIndex(s=>s.Combo||s.Config?.data.GetValueOrDefault("Tag","")?.Split(',').Contains("Combo")==true);
        if(index<0)return;
        int top=draw.Count-1;var next=draw[index];draw[index]=draw[top];draw[top]=next;
        frame.Draw(1);
    }
}
