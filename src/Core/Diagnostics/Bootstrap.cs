using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private int startupWarnings, startupErrors;
    private bool activated;
    internal void Bootstrap(string[] entry)
    {
        if (entry == null || entry.Length!=10 || !Identifier(entry[0])) return;
        // Before a profile exists keep a compact, safe history even when detailed tracing is off.
        try
        {
            var level=EventCatalog.Resolve(entry[0]).Level;
            Capture(entry[0],new (string,object?)[] { ("provider",entry[1]),("core",entry[2]),("api",entry[3]),
                ("reason",entry[4]),("successful",entry[5]),("entered",entry[6]),("hostLoaded",entry[7]),
                ("assembly",entry[8]),("sourceUtcTicks",long.TryParse(entry[9],out long ticks)?ticks:0L) },
                new Definition(LogCategory.Bootstrap,level<Severity.Info?Severity.Info:level,"Core.Bootstrap"),hostReported:true);
        }
        catch (Exception ex) { WriterFault(ex); }
    }
    internal void StartupFailed(Exception error)
    {
        try
        {
            var cause=error.GetBaseException();
            // Only expose a Core method name. Native errors can contain private paths or player data.
            var site=new System.Diagnostics.StackTrace(cause,false).GetFrames()?.Select(f=>f.GetMethod())
                .FirstOrDefault(m=>m?.DeclaringType?.Assembly==typeof(RuntimeDiagnostics).Assembly &&
                    Identifier(m.DeclaringType.Name) && Identifier(m.Name));
            string point=site==null?"":site.DeclaringType!.Name+"."+site.Name;
            Capture("runtime.failed",new (string,object?)[]{("point",point),("reason",cause)},
                EventCatalog.Resolve("runtime.failed"),hostReported:true);
        }
        catch(Exception ex){WriterFault(ex);}
    }
    internal void Started(IEnumerable<string> packages, int active,double elapsed)
    {
        foreach (var provider in packages.Distinct(StringComparer.Ordinal).OrderBy(v=>v,StringComparer.Ordinal))
        {
            var rows = health.Values.Where(x=>x.Provider==provider && x.Module.Length>0).ToArray();
            int available = rows.Count(x=>x.State==ModuleHealth.Available);
            int degraded = rows.Count(x=>x.State==ModuleHealth.Degraded);
            int rejected = rows.Count(x=>x.State==ModuleHealth.Rejected);
            Diag.For(Write,"startup.product")?.Write(("provider",provider),("available",available),
                ("degraded",degraded),("rejected",rejected));
            if (!echoEvents) Game("["+SafeTag(provider)+"] "+available+" 个模块正常"+
                (degraded>0?"，"+degraded+" 个降级":"")+(rejected>0?"，"+rejected+" 个未启用":""));
        }
        activated=true;
        Diag.For(Write,"startup.summary")?.Write(("active",active),("warnings",startupWarnings),
            ("errors",startupErrors),("activationMs",elapsed));
        if (!echoEvents) Game("运行时初始化结束，"+active+" 个模块可用，"+startupWarnings+
            " 项警告，"+startupErrors+" 项错误，激活耗时 "+elapsed.ToString("0")+" ms");
    }
}
