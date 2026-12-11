using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Newtonsoft.Json.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;

namespace Aura.Core.Combat.Cards;

internal sealed class CardRuleCompiler : ICardRuleApi
{
    private readonly IRuleApi rules;
    private readonly ICombatCardApi cards;
    private readonly SessionAccess? access;
    private readonly RequestCardChoice? choose;
    internal CardRuleCompiler(IRuleApi rules,ICombatCardApi cards,SessionAccess? access=null,RequestCardChoice? choose=null)
    {this.rules=rules;this.cards=cards;this.access=access;this.choose=choose;}

    public Result<RegistrationHandle> RegisterChoice<T>(BusinessRule<T> rule,CardSelectionRequest request,
        Func<FactContext<T>,CombatCardView,bool> eligible)
    {
        if(rule==null || request==null || eligible==null || request.Minimum!=1 || request.Maximum!=1 ||
            rule.Policy.WaitBefore!=RuleMilestone.Choice || access==null || choose==null)
            return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"受管单选需要 Choice 等待、单张请求和候选条件。");
        var bound=new BusinessRule<T>(rule.Declaration,rule.Point,rule.Execute,rule.Policy,rule.Match,rule.CheckLive,
            rule.After,RegistrationData.Freeze(new{Selection=request,rule.Parameters}));
        bound.Open=(fact,live,complete)=>choose(access,fact.Scope,request,
            card=>{using var readOnly=ExecutionGuard.Restrict(access);return eligible(fact,card);},
            result=>{
                if(result.Cancelled || result.Selected.Count!=1)complete(RuleDecision.Cancel,null);
                else complete(RuleDecision.Continue,result.Selected[0].InstanceId);
            },live,()=>complete(RuleDecision.Cancel,null));
        return rules.Register(bound);
    }

    public Result<RegistrationHandle> Register(ScopeRef battle,string json)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(json)||json.Length>8192)throw new ArgumentException("规则为空或过长。");
            var data=JObject.Parse(json,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
            var fields=new[]{"Version","Template","Id","Tag","Add","Limit","BeforeLayout"};
            if(data.Properties().Any(p=>!fields.Contains(p.Name,StringComparer.Ordinal)) ||
                data["Version"]?.Type!=JTokenType.Integer || (int)data["Version"]! !=1 ||
                (string?)data["Template"]!="Cards.EntryCost" || data["Id"]?.Type!=JTokenType.String ||
                data["Tag"]?.Type!=JTokenType.String || data["Add"]?.Type!=JTokenType.Integer ||
                data["Limit"]!=null && data["Limit"]!.Type!=JTokenType.Integer ||
                data["BeforeLayout"]!=null && data["BeforeLayout"]!.Type!=JTokenType.Boolean)
                throw new ArgumentException("需要版本 1 的 Cards.EntryCost 声明，字段或参数类型不符。");
            var rule=new EntryCostRule((string)data["Id"]!,(string)data["Tag"]!,(int)data["Add"]!,
                (int?)data["Limit"]??0,(bool?)data["BeforeLayout"]??false);
            return rules.Register(rule.Bind(battle,cards));
        }
        catch(Exception error){return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,error.GetBaseException().Message);}
    }
}
