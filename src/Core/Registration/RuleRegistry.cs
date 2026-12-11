using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Registration;

internal sealed partial class RegistrationRegistry
{
    internal readonly RuleSchedule Schedule=new();
    internal IRuleApi BindRules(SessionAccess access)
    {
        access.OnClose(()=>Schedule.Release(access));
        return new Rules(this,access);
    }

    private readonly Dictionary<string,BusinessWindow> windows=new(StringComparer.Ordinal);
    private void DescribeWindow(RegistrationPoint point)
    {
        var type=point.GetType();
        if(!type.IsGenericType)return;
        if(type.GetGenericTypeDefinition()==typeof(TransformPoint<,>))
            windows[point.Id]=point.Window??new BusinessWindow(point.Id,WindowTiming.BeforeConsume,false,
                "只允许返回该输入契约开放的字段。","由所属机制合并并再次校验。");
        else if(type.GetGenericTypeDefinition()==typeof(AppendPoint<>))
            windows[point.Id]=point.Window??new BusinessWindow(point.Id,WindowTiming.AfterStage,true,
                "以机制提交的事实为准。等待仅延后子步骤，不能暂停宿主。","显式依赖先行，独立步骤按优先级和稳定身份排序。");
    }

    private sealed class Rules : IRuleApi
    {
        private readonly RegistrationRegistry registry;
        private readonly SessionAccess access;
        internal Rules(RegistrationRegistry registry,SessionAccess access){this.registry=registry;this.access=access;}
        public IReadOnlyList<BusinessWindow> Windows=>registry.windows.Values.OrderBy(w=>w.Id,StringComparer.Ordinal).ToArray();

        public Result<RegistrationHandle> Register<T>(BusinessRule<T> rule)=>Save(null,default,rule);
        public Result<RegistrationHandle> Update<T>(RegistrationHandle handle,Revision expected,BusinessRule<T> rule)=>
            handle==null?Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"缺少原规则。"):Save(handle,expected,rule);
        private Result<RegistrationHandle> Save<T>(RegistrationHandle? old,Revision expected,BusinessRule<T> rule)
        {
            if(rule==null)return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"缺少规则。");
            var p=rule.Policy;
            if(p.WaitBefore.HasValue && p.WaitBefore is not (RuleMilestone.Choice or RuleMilestone.Moment) || p.Limit<0 || p.Pool!=null && !RegistrationData.IsName(p.Pool) ||
                !Enum.IsDefined(typeof(RuleConsumption),p.Consume) || !Enum.IsDefined(typeof(RuleReentry),p.Reentry) ||
                (p.Consume==RuleConsumption.OnConfirmation)!=p.ConfirmAt.HasValue ||
                (p.Reentry==RuleReentry.AllowLimitedReentry?p.ExtraEntries<1:p.ExtraEntries!=0) ||
                new[]{p.WaitBefore,p.ConfirmAt}.Any(m=>m.HasValue&&!Enum.IsDefined(typeof(RuleMilestone),m.Value)) ||
                rule.After.Any(d=>!RegistrationData.IsName(d.Provider.Value)||!RegistrationData.IsName(d.LocalId)))
                return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"次数、重入、等待或依赖声明无效。");
            var signature=RegistrationData.Freeze(new{rule.Parameters,Policy=p,After=rule.After
                .Select(d=>RegistrationData.StepKey(d.Provider,d.LocalId)).Distinct().OrderBy(s=>s,StringComparer.Ordinal).ToArray()});
            return registry.Save(access,RegistrationDefinition.Rule(rule,signature),old,expected);
        }
        public Result<Unit> Unregister(RegistrationHandle handle,Revision expected)=>registry.Remove(access,handle,expected);
        public Result<IDisposable> Observe(ScopeRef scope,Action<RuleStatus> changed)=>
            registry.Schedule.Observe(access,scope,changed);
        public Result<IReadOnlyList<RuleStatus>> Read(ScopeRef scope,OperationId? parent=null)=>
            registry.Schedule.Read(access,scope,parent);
        public Result<RuleStatus> Resume(ScopeRef scope,string ticket,RuleMilestone milestone,RuleDecision decision,string? value=null)=>
            registry.Schedule.Resume(access,scope,ticket,milestone,decision,value);
    }
}
