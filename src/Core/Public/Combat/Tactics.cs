using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat;

public enum TacticalMode { Offline, EachAction, TurnPlan, Difficult }
public enum TacticalWeight { Forbid, AvoidStrongly, Avoid, Normal, Prefer, PreferStrongly }
public enum TacticalSubject
{
    Any, Card, Skill, Attack, Shield, Heal, IgniteAllies, SpendEmber, EndTurn,
    Target, BurnChoice, DiscardChoice, CardChoice, Form, Option, Confirm, Cancel
}
public enum TacticalFact
{
    Always, All, Any, Not, HealthPercent, Shield, Power, Round, HandSize, Enemies, Allies,
    LowestAllyPercent, TargetHealth, TargetPercent, TargetShield, Friendly, Cost, Buff, TargetBuff,
    Career, HandContains, SkillCooldown, Tag, Previous, PreviousSkipped, Threat, Damage, Healing, Block
}
public enum TacticalCompare { Equal, Less, AtMost, Greater, AtLeast, Different }

[Flags]
public enum TacticalEffect
{
    None=0, Attack=1, Shield=2, Heal=4, IgniteAllies=8, SpendEmber=16, BurnOne=32,
    DiscardOne=64, AllEnemies=128, AllySupport=256, SelfDamageWithoutStatus=512, SelectEnemy=1024,
    MayBurnAllies=2048, PossibleShield=4096
}

/// <summary>Basic action semantics, not a promise of a final damage or healing amount.</summary>
public sealed class TacticalKnowledge
{
    public string Definition {get;}
    public string Title {get;}
    public string Detail {get;}
    public TacticalEffect Effects {get;}
    public int Amount {get;}
    public string SkillCareer {get;}
    public string Resource {get;}
    public int Minimum {get;}
    public TacticalKnowledge(string definition,string title,string detail,TacticalEffect effects=TacticalEffect.None,
        int amount=0,string skillCareer="",string resource="",int minimum=0)
    {
        Definition=definition;Title=title;Detail=detail;Effects=effects;Amount=amount;
        SkillCareer=skillCareer;Resource=resource;Minimum=minimum;
    }
}
public enum TacticalChatter { Passive, Active }
[Flags]
public enum TacticalSources { None=0, Game=1, Declared=2, Other=4, All=Game|Declared|Other }
public enum TacticalProvider { Custom, DeepSeek, OpenAI, Google, Qwen }
public enum TacticalQuery { Advice, Compare, Reference, Forecast }
public sealed class TacticalReference
{
    public string Label {get;internal set;}="";
    public string Description {get;internal set;}="";
    public string HandInstance {get;internal set;}="";
    public int Slot {get;internal set;}
}
public enum TacticalResource { Power, Shield, Health }
/// <summary>One visible resource measured before and after the complete suggested sequence.</summary>
public sealed class TacticalReading
{
    public TacticalResource Resource {get;}
    public string Name=>Resource switch {TacticalResource.Power=>"魔能",TacticalResource.Shield=>"护盾",_=>"生命"};
    public int Before {get;}
    public int After {get;}
    internal TacticalReading(TacticalResource resource,int before,int after){Resource=resource;Before=before;After=after;}
}
public sealed class TacticalLine
{
    internal long PlanVersion;
    public bool FromModel {get;internal set;}
    public bool Player {get;internal set;}
    public string Text {get;internal set;}="";
    public string Question {get;internal set;}="";
    public bool Outdated {get;internal set;}
    public string Basis {get;internal set;}="";
    public IReadOnlyList<TacticalReading> Readings {get;internal set;}=Array.Empty<TacticalReading>();
    public string HandInstance {get;internal set;}="";
    public bool Deep {get;internal set;}
}
public interface ITacticalKnowledgeApi
{
    Result<Unit> RegisterProjection(Aura.Core.Api.Companions.CompanionCollectionRegistration collection);
    Result<Unit> Register(string version,IReadOnlyList<TacticalKnowledge> entries);
}

/// <summary>Serializable rule drafts. Core copies and validates every published revision.</summary>
public sealed class TacticalCondition
{
    public TacticalFact Fact {get;set;}
    public TacticalCompare Compare {get;set;}
    public int Value {get;set;}
    public string Key {get;set;}="";
    public List<TacticalCondition> Children {get;set;}=new();
    /// <summary>Only automatic decisions have a preceding action and its outcome.</summary>
    public bool RequiresHistory()=>Fact is TacticalFact.Previous or TacticalFact.PreviousSkipped||Children.Any(c=>c.RequiresHistory());
}
public sealed class TacticalRule
{
    public string Name {get;set;}="";
    public string Career {get;set;}="";
    public TacticalSubject Subject {get;set;}
    public string Definition {get;set;}="";
    public TacticalWeight Weight {get;set;}
    public TacticalCondition When {get;set;}=new();
}
public sealed class TacticalPlan
{
    public string Name {get;set;}="";
    public List<TacticalRule> Rules {get;set;}=new();
}
public sealed class TacticalModel
{
    public string Name {get;set;}="";
    public string Endpoint {get;set;}="http://127.0.0.1:11434/v1";
    public string Model {get;set;}="";
    public TacticalProvider Provider {get;set;}
    public string KeyVariable {get;set;}="";
    public int Tokens {get;set;}=65536;
    public int InputTokens {get;set;}=131072;
    public int Context {get;set;}=196608;
    public int Seconds {get;set;}=90;
    public int Tools {get;set;}=16;
    /// <summary>Empty for a usable profile. Does not connect to the service.</summary>
    public string ValidationError()
    {
        static bool Named(string text,int limit)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=limit&&!text.Any(char.IsControl);
        if(!Named(Name,40))return "请填写显示名称，最多 40 字。";
        if(!Named(Endpoint,512)||!Uri.TryCreate(Endpoint,UriKind.Absolute,out var address)||
            address.UserInfo!=""||address.Query!=""||address.Fragment!=""||
            !(address.Scheme=="https"||address.IsLoopback&&address.Scheme=="http"))
            return "请填写不含凭据和参数的 HTTPS 地址，本机可用 HTTP。";
        if(!Named(Model,128))return "请填写模型名称，最多 128 字。";
        if(!Enum.IsDefined(typeof(TacticalProvider),Provider))return "请选择服务商。";
        if(KeyVariable is not {Length:<=128}||KeyVariable.Length>0&&char.IsDigit(KeyVariable[0])||
           !KeyVariable.All(c=>c<128&&(char.IsLetterOrDigit(c)||c=='_')))
            return "请填写完整的环境变量名，仅限英文、数字和下划线，不能以数字开头。";
        if(Context is <2048 or >4194304)return "总上下文需在 2,048 至 4,194,304 之间。";
        if(InputTokens<512||InputTokens>Context)return "输入上限至少为 512，不能超过总上下文。";
        if(Tokens is <64 or >1048576||Tokens>Context-512)return "输出上限需为 64 至 1,048,576，并至少预留 512 输入。";
        if(Seconds is <1 or >600)return "超时秒数需在 1 至 600 之间。";
        return Tools is <0 or >128?"工具轮数需在 0 至 128 之间。":"";
    }
}
/// <summary>Each consumer owns its own catalog, model bindings, notes and revision.</summary>
public abstract class TacticalSetup
{
    internal object? Editor {get;set;}
    public long Revision {get;set;}
    public string Notes {get;set;}="";
    public List<TacticalPlan> Plans {get;set;}=new();
    public List<TacticalModel> Models {get;set;}=new();
}
/// <summary>Only a deliberate settings change authorizes new background model requests.</summary>
public enum AdvisorMode { Manual, Turn, Continuous }
public enum GuidanceDisplay { Hidden, Next, Sequence }
public enum DecisionTrace { Off, Summary, Full }
public enum AdviceIssue { Order, Target, Synergy, Calculation, State, Intent, Other }
public sealed class TacticalOptions:TacticalSetup
{
    /// <summary>Version 2 classifies declared and derived libraries independently of the product name.</summary>
    public int SourceVersion {get;set;}=2;
    public TacticalSources Sources {get;set;}=TacticalSources.All;
    public List<LibraryChoice> Libraries {get;set;}=new();
    public TacticalChatter Chatter {get;set;}=TacticalChatter.Active;
    public int PromptLimit {get;set;}
    public string Preference {get;set;}="";
    public bool Advisor {get;set;}
    public DecisionTrace Trace {get;set;}
    public bool EnablePilot {get;set;}
    public bool PilotWholeBattle {get;set;}
    public bool PilotSkills {get;set;}=true;
    public bool PilotSelection {get;set;}=true;
    public bool PilotEndTurn {get;set;}
    public int AdvicePlan {get;set;}
    public int AdviceModel {get;set;}=-1;
    public int DeepModel {get;set;}=-1;
    public int ManualLimit {get;set;}=20;
    public AdvisorMode Guidance {get;set;}
    public GuidanceDisplay Highlights {get;set;}=GuidanceDisplay.Sequence;
    public int BattleLimit {get;set;}=12;
    public int TurnLimit {get;set;}=2;
}
public sealed class ProjectionOptions:TacticalSetup
{
    public bool Projection {get;set;}
    public int AutoPlan {get;set;}
    public int AutoModel {get;set;}=-1;
    public TacticalMode Mode {get;set;}
    public int AutoSeconds {get;set;}=3;
    public int AutomaticLimit {get;set;}=12;
    public int RoundLimit {get;set;}=3;
}

public sealed class TacticalStep
{
    public string Action {get;internal set;}="";
    public string HandInstance {get;internal set;}="";
    public string Target {get;internal set;}="";
    public string Condition {get;internal set;}="";
    public int? Cost {get;internal set;}
    public int? RemainingPower {get;internal set;}
}

/// <summary>Opaque handle to a local action and target on a single plan revision.</summary>
public sealed class TacticalOption
{
    internal TacticalOption(){}
    internal string Token="";
    internal object? Owner;
    public string Title {get;internal set;}="";
    public string HandInstance {get;internal set;}="";
    public bool Current {get;internal set;}
    public bool Suggested {get;internal set;}
}
public sealed class TacticalComparison
{
    internal TacticalComparison(){}
    public string Current {get;internal set;}="";
    public string Alternative {get;internal set;}="";
    public string Difference {get;internal set;}="";
    public string Detail {get;internal set;}="";
}
public sealed class TacticalReport
{
    public string TraceStatus {get;internal set;}="";
    public string IntentOffer {get;internal set;}="";
    public string AppliedIntent {get;internal set;}="";
    public bool Piloting {get;internal set;}
    public string PilotStatus {get;internal set;}="";
    public string Activity {get;internal set;}="";
    public string Risk {get;internal set;}="";
    public string Strategy {get;internal set;}="";
    public TacticalStep[] Route {get;internal set;}=Array.Empty<TacticalStep>();
    public long PlanVersion {get;internal set;}
    public string ChangeReason {get;internal set;}="";
    public bool Comparing {get;internal set;}
    public TacticalComparison? Comparison {get;internal set;}
    public TacticalOption[] Candidates {get;internal set;}=Array.Empty<TacticalOption>();
    public string RouteOrigin {get;internal set;}="";
    public string PartialText {get;internal set;}="";
    public string[] Recent {get;internal set;}=Array.Empty<string>();
    public string Performance {get;internal set;}="";
    public string StateKey {get;internal set;}="";
    public string Alert {get;internal set;}="";
    public bool Muted {get;internal set;}
    public string Objective {get;internal set;}="";
    public string Journey {get;internal set;}="";
    public TacticalLine[] Conversation {get;internal set;}=Array.Empty<TacticalLine>();
    public TacticalReference[] References {get;internal set;}=Array.Empty<TacticalReference>();
    public string Hint {get;internal set;}="";
    public string[] Alternatives {get;internal set;}=Array.Empty<string>();
    public string[] Forecasts {get;internal set;}=Array.Empty<string>();
    public string[] Knowledge {get;internal set;}=Array.Empty<string>();
    public string[] Messages {get;internal set;}=Array.Empty<string>();
    public string Preview {get;internal set;}="";
    public string Usage {get;internal set;}="";
    public bool Pending {get;internal set;}
    public bool Automatic {get;internal set;}
}

/// <summary>Model requests and strategy never grant control. Only the player's explicit battle action can start a pilot.</summary>
public interface ITacticalApi
{
    Result<Unit> SetPilot(ScopeRef battle,string stateKey,long planVersion,bool start);
    Result<Unit> SetPreference(ScopeRef battle,string stateKey,long planVersion,string? caption);
    Result<Unit> OpenTraceDirectory();
    Result<Unit> ReportProblem(ScopeRef battle,string stateKey,long planVersion,AdviceIssue issue,string note);
    Result<Unit> ComparePlan(ScopeRef battle,string stateKey,long planVersion,TacticalOption option);
    Result<Unit> PreferPlan(ScopeRef battle,string stateKey,long planVersion,TacticalComparison comparison);
    Result<Unit> ForecastPlan(ScopeRef battle,string stateKey,long planVersion);
    Result<Unit> ConsultLocal(ScopeRef battle,string stateKey,TacticalQuery query,int reference=-1,string question="");
    Result<Unit> SetMute(ScopeRef battle,bool mute);
    Result<Unit> SetObjective(ScopeRef battle,string text);
    Result<IReadOnlyDictionary<string,string>> Careers();
    bool ProjectionAvailable {get;}
    string ProjectionProvider {get;}
    Result<ProjectionOptions> LoadProjection();
    Result<Unit> ApplyProjection(ProjectionOptions options,ScopeRef? battle=null,TacticalPlan? temporary=null,bool cancelAnalysis=false);
    Result<TacticalPlan> ProjectionTemporary(ScopeRef battle);
    Result<string> ProjectionStatus(ScopeRef battle);
    Result<TacticalOptions> Load();
    Result<string> PreviewPrompt(TacticalOptions draft);
    Result<IDisposable> TestConnection(TacticalSetup draft,TacticalModel model,Action<Result<string>> completed);
    Result<Unit> Apply(TacticalOptions options,ScopeRef? battle=null,TacticalPlan? temporary=null,bool cancelAnalysis=false);
    Result<Unit> SetTemporary(ScopeRef battle,TacticalPlan temporary);
    Result<TacticalPlan> Temporary(ScopeRef battle);
    Result<TacticalReport> Inspect(ScopeRef battle,bool deep=false);
    Result<Unit> LocateCard(ScopeRef battle,string stateKey,string instance);
    Result<Unit> Ask(ScopeRef battle,string text,bool deep=false,string stateKey="");
    Result<Unit> Cancel(ScopeRef battle,bool clear);
    Result<IDisposable> Observe(Action changed);
    Result<Unit> Export(TacticalPlan plan);
    Result<TacticalPlan> Import();
}
