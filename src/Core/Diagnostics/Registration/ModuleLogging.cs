using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private readonly Dictionary<(string Provider,string Name), Registration> declarations = new();
    private sealed class Registration
    {
        internal LogEventSpec Spec;
        internal readonly HashSet<SessionAccess> Holders = new();
        internal Registration(LogEventSpec spec) => Spec=spec;
        internal bool Equivalent(LogEventSpec other) => Spec.System == other.System && Spec.Level == other.Level &&
            Spec.SystemAlias == other.SystemAlias &&
            Spec.Category == other.Category && Spec.Visibility == other.Visibility && Spec.Aggregate == other.Aggregate &&
            Spec.Fields.Count == other.Fields.Count && Spec.Fields.All(a => other.Fields.Any(b => a.Name == b.Name &&
                a.Type == b.Type && a.Values.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(b.Values.OrderBy(x=>x,StringComparer.Ordinal))));
    }
    private sealed partial class Bound
    {
        public IModuleLogger Logger => this;
        public bool Enabled => access.IsActive && !log.closed && log.MetricsEnabled;
        private static Result<Unit> Invalid(string text) => Result<Unit>.Failure(CoreErrorCode.InvalidInput,text);
        private static Result<Unit> Deny() => Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前模块没有该声明或本机诊断的管理权限。");
        private (string,string) Key(string id) => (access.Provider.Value,id);
        private static bool Valid(LogEventSpec spec) => spec != null && Identifier(spec.Id) && Identifier(spec.System) &&
            spec.SystemAlias.Length<=64 && !spec.SystemAlias.Any(char.IsControl) &&
            Enum.IsDefined(typeof(LogCategory),spec.Category) && Enum.IsDefined(typeof(Severity),spec.Level) &&
            Enum.IsDefined(typeof(LogVisibility),spec.Visibility) && spec.Fields.Count <= 32 &&
            spec.Fields.All(f=> f!=null && Identifier(f.Name,48) && !Reserved.Contains(f.Name) &&
                Enum.IsDefined(typeof(LogFieldType),f.Type) && f.Values.Count<=64 &&
                (f.Type != LogFieldType.Code || f.Values.Count>0) && f.Values.All(v=>Identifier(v,64))) &&
            spec.Fields.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()==spec.Fields.Count;
        private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "provider","module","actor","player","owner","operation","parent","trace","scope","battle","adventure","ticket","intent","role","step","revision","scopeKind" };
        public Result<Unit> Register(LogEventSpec spec) => Declare(spec,false);
        public Result<Unit> Update(LogEventSpec spec) => Declare(spec,true);
        private Result<Unit> Declare(LogEventSpec spec,bool update)
        {
            var control=access.CheckControl();
            if(!control.IsSuccess)return control;
            if(!Valid(spec))return Invalid("事件或字段声明无效。");
            var key=Key(spec.Id);
            if(!log.declarations.TryGetValue(key,out var entry))
            {
                if(update)return Deny();
                log.declarations.Add(key,entry=new Registration(spec));
            }
            else if(update && (!entry.Holders.Contains(access)||entry.Holders.Count!=1))return Deny();
            else if(update)entry.Spec=spec;
            else if(!entry.Equivalent(spec))return Result<Unit>.Failure(CoreErrorCode.Conflict,"同一事件已有不同声明。");
            entry.Holders.Add(access);
            return Result<Unit>.Success(Unit.Value);
        }
        public Result<Unit> Unregister(string id)
        {
            var control=access.CheckControl();if(!control.IsSuccess)return control;
            if(!Identifier(id)||!log.declarations.TryGetValue(Key(id),out var entry)||!entry.Holders.Remove(access))return Deny();
            if(entry.Holders.Count==0)log.declarations.Remove(Key(id));
            return Result<Unit>.Success(Unit.Value);
        }
        private void ReleaseRegistrations()
        {
            foreach(var p in log.declarations.Where(p=>p.Value.Holders.Contains(access)).ToArray())
            { p.Value.Holders.Remove(access); if(p.Value.Holders.Count==0)log.declarations.Remove(p.Key); }
        }
        private bool Resolve(string id,out LogEventSpec spec)
        {
            spec=null!;
            if(!Identifier(id) || !access.IsActive || log.closed || !log.declarations.TryGetValue(Key(id),out var entry) || !entry.Holders.Contains(access))return false;
            spec=entry.Spec;return true;
        }
        private bool Allowed(LogEventSpec s)
        {
            if(s.Visibility != LogVisibility.Public && !access.HasLocalPlayer)return false;
            if(s.Visibility==LogVisibility.Developer && log.options.Mode!="开发")return false;
            if(s.Category==LogCategory.Performance&&!log.MetricsEnabled)return false;
            if(s.Level>=Severity.Info)return true;
            var spec=new Definition(s.Category,s.Level,s.System,s.Aggregate,s.SystemAlias);
            return log.MayTrace(spec,s.Id)&&log.ProviderMatches(spec,s.Id,access.Provider.Value,access.Module.Value);
        }
        public bool IsEnabled(string id) => access.CheckRead(access.Runtime).IsSuccess && Resolve(id,out var spec) && Allowed(spec);
        public Result<Unit> Emit(string id,LogContext context,params (string Key,object Value)[] fields)
        {
            var read=access.CheckRead(context.Scope);if(!read.IsSuccess)return read;
            if(!Resolve(id,out var spec))return Deny();
            if(!Allowed(spec))return Result<Unit>.Success(Unit.Value);
            if(fields==null || fields.Length!=spec.Fields.Count || context.Trace!=null &&
                (context.Trace.Length!=32 || !Guid.TryParseExact(context.Trace,"N",out _)))return Invalid("字段数量或追踪身份无效。");
            var data=new (string Key,object? Value)[fields.Length];
            for(int i=0;i<fields.Length;i++)
            {
                var field=fields[i];
                var def=spec.Fields.FirstOrDefault(f=>f.Name==field.Key);
                if(def==null || fields.Take(i).Any(f=>f.Key==field.Key))return Invalid("字段未声明或重复。");
                bool valid=def.Type switch
                {
                    LogFieldType.Count=>field.Value is int or long,
                    LogFieldType.Number=>field.Value is double d && double.IsFinite(d) || field.Value is float f && float.IsFinite(f),
                    LogFieldType.Flag=>field.Value is bool,
                    LogFieldType.Code=>field.Value is string value && def.Values.Contains(value),
                    LogFieldType.Identifier=>field.Value is string key && key.Length<=512,
                    _=>false
                };
                if(!valid)return Invalid("字段类型或枚举值无效。");
                data[i]=(field.Key,def.Type==LogFieldType.Identifier?Token((string)field.Value):field.Value);
            }
            try { log.Capture(spec.Id,data,new Definition(spec.Category,spec.Level,spec.System,spec.Aggregate,spec.SystemAlias),context,access,spec.Visibility); }
            catch(Exception ex){log.WriterFault(ex);}
            return Result<Unit>.Success(Unit.Value);
        }
        public Result<string> BeginTrace(ScopeRef scope)
        {
            var read=access.CheckRead(scope);
            return read.IsSuccess?Result<string>.Success(Guid.NewGuid().ToString("N")):Result<string>.Failure(read.Error);
        }
        public Result<Unit> Measure(ScopeRef scope,string metric,long count,double milliseconds,long bytes=0)
        {
            var read=access.CheckRead(scope);if(!read.IsSuccess)return read;
            if(!Identifier(metric)||count<0||!double.IsFinite(milliseconds)||milliseconds<0||bytes<0)return Invalid("性能数据无效。");
            log.Measure(metric,count,milliseconds,bytes,access.Provider.Value,access.Module.Value,scope.InstanceId);
            return Result<Unit>.Success(Unit.Value);
        }
        private bool Manage => access.IsTool() && access.HasLocalPlayer;
        public Result<Unit> StartTrace(ScopeRef scope,TraceWindow window,DiagnosticFilter filter)
        {
            var check=access.CheckWrite(scope);if(!check.IsSuccess)return check;
            if(!Manage)return Deny();
            if(filter==null||!Enum.IsDefined(typeof(TraceWindow),window)||window==TraceWindow.Adventure&&log.currentAdventure==null||
                window==TraceWindow.View&&log.latestView==null)return Invalid("追踪窗口不适用。");
            log.Arm(window,new DiagnosticFilter { Minimum=filter.Minimum,Event=filter.Event,Category=filter.Category,
                System=filter.System,Provider=filter.Provider,Operation=filter.Operation,Trace=filter.Trace });
            return Result<Unit>.Success(Unit.Value);
        }
        public Result<Unit> StopTrace()
        {
            var check=access.CheckControl();if(!check.IsSuccess)return check;
            if(!Manage)return Deny();
            log.EndTrace();return Result<Unit>.Success(Unit.Value);
        }
    }
}
