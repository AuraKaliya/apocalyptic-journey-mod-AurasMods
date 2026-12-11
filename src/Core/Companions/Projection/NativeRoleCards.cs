using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static int RoleInteger(IDictionary<string,string> vars,string key)=>
        vars.TryGetValue(key,out var n)&&int.TryParse(n,NumberStyles.Integer,CultureInfo.InvariantCulture,out var result)?result:0;
    private static int RolePrice(RoleDeckCard card,IStatusManager actor)
    {
        if(!card.NativeProgram||card.Config==null)return card.Price;
        float multiplier=actor.dynamicVariables.TryGetValue("CardCost",out float factor)?factor:1f;
        if(float.IsNaN(multiplier)||float.IsInfinity(multiplier))throw new InvalidOperationException("原投影费用倍率无效。");
        var vars=card.Config.Vars;
        return (int)Math.Clamp(Math.Clamp((long)(card.Price*(double)multiplier),0,4)+(long)RoleInteger(vars,"TotalExCost")+
            RoleInteger(vars,"ExCost")+RoleInteger(vars,"OnceExCost"),0,int.MaxValue);
    }
    private static void RoleTags(RoleDeckCard card)
    {
        var tags=card.Tags;tags.Clear();
        foreach(var config in new[]{card.Config,card.Enchantment})
        {
            if(config==null)continue;
            foreach(var line in new[]{config.data.GetValueOrDefault("Tag",""),config.Vars.GetValueOrDefault("Tag",""),config.Vars.GetValueOrDefault("SpecialTag","")})
                foreach(var t in (line??"").Split(new[]{',','|',';','，','；',' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries))tags.Add(t);
        }
        card.Retain=tags.Contains("Retain")||tags.Contains("Retained")||tags.Contains("Froze");
        card.Burn=tags.Contains("Burnout")||tags.Contains("Fragmented")||card.Config?.Vars.GetValueOrDefault("NeedRemove","False")=="True";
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
        if(!card.Prepared||refresh&&card.InitializedAt!=frame.Deck.Revision)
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
    // Keep the original package spelling readable without tying new providers to that package.
    private static string ProjectionOption(RoleDeckCard card,string name)
    {
        string current=RoleOption(card,"Projection"+name);
        return current.Length!=0?current:RoleOption(card,"TerriasProjection"+name);
    }
    private static bool NeedsRoleTarget(RoleDeckCard card)
    {
        string mode=ProjectionOption(card,"TargetMode").ToLowerInvariant();
        if(mode.Length!=0)return mode is "singlefriendly" or "singleenemy" or "anysingleunit" or "declaredtargetset";
        return RoleOption(card,"BaseScript").EndsWith("AttackCardItem",StringComparison.Ordinal)||
            card.Use.Any(x=>x.Target==RoleTarget.Enemy);
    }
    private static IStatusManager[] RoleTargets(RoleDeckCard c,RoleProgramFrame frame)
    {
        var cfg=c.Config;string body=cfg?.data.GetValueOrDefault("UseScript","")??"";
        string Option(string name)=>RoleOption(c,name);
        string explicitMode=ProjectionOption(c,"TargetMode").ToLowerInvariant();
        bool support=body.Contains("ChangeHp")||body.Contains("ChangeDefence")||body.Contains("Heal");
        bool attack=body.Contains("Damage")||cfg?.Vars.GetValueOrDefault("BaseScript","")?.EndsWith("AttackCardItem",StringComparison.Ordinal)==true||
            c.Use.Any(e=>e.Target!=RoleTarget.Self);
        IStatusManager[] One(IStatusManager[] units)=>units.Length==0?Array.Empty<IStatusManager>():new[]{units[frame.Random.Next(units.Length)]};
        var friends=frame.Allies.Where(x=>!ReferenceEquals(x,frame.Actor))
            .OrderBy(x=>x.MaxHp>0?x.CurHp/(double)x.MaxHp:1).ThenBy(x=>x.InstanceId,StringComparer.Ordinal).ToArray();
        var enemies=frame.Opponents;
        bool include=string.Equals(ProjectionOption(c,"IncludeSelf"),"True",StringComparison.OrdinalIgnoreCase);
        var friendSet=include?friends.Concat(new[]{frame.Actor}).ToArray():friends;
        int n=int.TryParse(ProjectionOption(c,"TargetCount"),out int actual)?Math.Clamp(actual,1,128):1;
        if(explicitMode.Length==0&&Option("BaseScript").EndsWith("AttackCardItem",StringComparison.Ordinal))
            explicitMode=string.Equals(Option("CanSelf"),"True",StringComparison.OrdinalIgnoreCase)?"anysingleunit":"singleenemy";
        switch(explicitMode)
        {
            case "self":return new[]{frame.Actor};case "notarget":return Array.Empty<IStatusManager>();
            case "singlefriendly":return friendSet.Take(1).ToArray();case "singleenemy":return One(enemies);
            case "allenemies":return enemies;case "allfriends":case "allfriendlies":return friendSet;
            case "randomenemyn":case "randomenemies":return enemies.OrderBy(_=>frame.Random.Next()).Take(n).ToArray();
            case "randomfriendlyn":case "randomfriendlies":case "randomfriends":return friendSet.OrderBy(_=>frame.Random.Next()).Take(n).ToArray();
            case "anysingleunit":return support?frame.Allies.OrderBy(x=>x.CurHp/(double)Math.Max(1,x.MaxHp)).Take(1).ToArray():One(enemies);
            case "declaredtargetset":
                var kinds=new HashSet<string>(ProjectionOption(c,"TargetSet").Split(new[]{',',';','|',' '},StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
                return (kinds.Contains("Enemies")?enemies:Array.Empty<IStatusManager>()).Concat(kinds.Contains("Friendlies")?friends:Array.Empty<IStatusManager>())
                    .Concat(include||kinds.Contains("Self")?new[]{frame.Actor}:Array.Empty<IStatusManager>()).OrderBy(x=>x.InstanceId,StringComparer.Ordinal).Take(n).ToArray();
        }
        if(body.Contains("AllTarget"))return enemies;
        if(body.Contains("AllFriends"))return frame.Allies;
        if(attack)return One(enemies);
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
            if(card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,"PreUseScript",frame);
            int count=(int)Math.Clamp((long)(frame.Actor.dynamicVariables.TryGetValue("UseCount",out float uses)?uses:1)+RoleInteger(card.Config.Vars,"ExUseCount"),1,256);
            frame.Actor.dynamicVariables["UseCount"]=1;
            for(int i=0;i<count&&frame.Live();i++)
            {
                frame.EffectStep=i+1;
                if(card.Enchantment!=null)RunNativeRoleScript(card.Enchantment,"UseScript",frame);
                RunNativeRoleScript(card.Config,"UseScript",frame);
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
