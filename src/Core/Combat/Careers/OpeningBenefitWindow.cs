using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OpeningWindow
    {
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager? First;
        internal bool Closed;
    }
    private readonly Dictionary<ScopeRef,OpeningWindow> openingWindows=new();
    private void OpeningScope(ScopeChange change)
    {
        if(change.Scope.Kind!=ScopeKind.Battle)return;
        if(change.Kind==ScopeChangeKind.Closed){openingWindows.Remove(change.Scope);return;}
        if(change.Source=="Fight_Start.Init"&&FightManager.Instance is FightManager fight&&!fight.IsFake)
        {
            var window=new OpeningWindow{Fight=fight,Epoch=fight.TempVarsMap};openingWindows[change.Scope]=window;
            ObserveOpeningWindow(window);
        }
    }
    private void SealPaidOpening(ScopeRef scope,OwnerRef who,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
    {if(who.Equals(scopes.LocalPlayer)&&openingWindows.TryGetValue(scope,out var window))window.Closed=true;}
    private void ObserveOpeningWindow(OpeningWindow w)
    {
        if(w.Closed)return;
        var fight=FightManager.Instance;
        if(!ReferenceEquals(fight,w.Fight)||fight.IsFake||FightUI.IsReset||!ReferenceEquals(fight.TempVarsMap,w.Epoch)||fight.fightType is
            FightType.Enemy or FightType.Partner or FightType.OtherTurn or FightType.Win or FightType.Escape or FightType.Loss)
        {w.Closed=true;return;}
        var body=FightPlayer.Instance?.Status as StatusManager;
        if(body==null||body.InstanceId!=scopes.LocalPlayer.Id||fight.statuses==null||!fight.statuses.TryGetValue(body.InstanceId,out var visible)||!ReferenceEquals(visible,body))return;
        if(w.First==null)w.First=body;
        else if(!ReferenceEquals(w.First,body))w.Closed=true;
    }
    internal bool? IsOriginalPersonalOpening(ScopeRef scope,StatusManager body)
    {
        if(!openingWindows.TryGetValue(scope,out var window))return false;
        ObserveOpeningWindow(window);if(window.Closed)return false;
        return window.First==null?null:ReferenceEquals(window.First,body);
    }
    internal bool ContainsBattleField(string nativeStatus)=>fieldRules.Values.Any(r=>r.Spec.Field==nativeStatus);
    private bool? CanOpenBenefit(ScopeRef scope,RankOrder order)
    {
        if(!openingWindows.TryGetValue(scope,out var w))return false;
        ObserveOpeningWindow(w);
        if(w.Closed)return false;
        var body=w.First;
        if(body==null||FightPlayer.Instance?.Status is not StatusManager current||!ReferenceEquals(body,current)||
            RoleTable.Instance?.Id!=order.Player||!IsLocalBuffOwner(body)||!Living(w.Fight,body))return null;
        ObserveFieldBody(body);
        if(!fieldBodies.TryGetValue((scope,order.Player),out var original)||!ReferenceEquals(body,original.Status)||original.Birth<order.Birth)return null;
        return original.Birth==order.Birth;
    }
    private static bool SameBuffData(IDictionary<string,string> row,IDictionary<string,string>? actual)=>
        actual!=null&&row.Count==actual.Count&&row.All(p=>actual.TryGetValue(p.Key,out var value)&&p.Value==value);
    internal string OpeningBuffVersion(string id)
    {
        var game=GameConfigManager.Instance;
        var row=game?.GetTable(DataType.Buff)?.GetOneById(id);
        if(row==null||!game!.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=DataType.Buff||cache.isCompiling||!SameBuffData(row,cache.data))
            throw new InvalidOperationException("原状态表与当前编译缓存不一致："+id);
        return OriginalBenefitSource(DataType.Buff,id);
    }
    internal bool OpeningBuffMatches(StatusManager owner,string id,string proof)
    {
        if(OpeningBuffVersion(id)!=proof)return false;
        var actual=owner.GetBuff(id);
        if(actual==null)return true;
        return actual.buffConfig is BuffItemConfig config&&OpeningBuffConfigMatches(owner,id,proof,config);
    }
    internal bool OpeningBuffConfigMatches(StatusManager owner,string id,string proof,BuffItemConfig actual)
    {
        if(OpeningBuffVersion(id)!=proof)return false;
        var cache=GameConfigManager.Instance.DataConfigCache[id];
        if(actual.dataConfig is not DataConfig current||current.Type!=DataType.Buff||actual.BuffId!=id||
            !ReferenceEquals(actual.status,owner)||!SameBuffData(cache.data,current.data))return false;
        var script=current.scriptExecutor?.ScriptDict;var compiled=cache.scriptExecutor?.ScriptDict;
        if(script==null||compiled==null)return false;
        return compiled.All(k=>script.TryGetValue(k.Key,out var handler)&&Equals(handler,k.Value))&&
            script.All(k=>compiled.TryGetValue(k.Key,out var handler)&&Equals(handler,k.Value));
    }
}
