using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Networking.Commands;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Content.Catalog;
using Aura.Core.Diagnostics;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Logging;
using Newtonsoft.Json.Linq;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class DiagnosticChecks
{
    internal static void Run(string root)
    {
        var game=new List<string>();
        var world=new RoundServices("diagnostic-checks",4,root,game.Add);
        var tools=world.Bind("AuraTools","DiagnosticSettings");
        var terrias=world.Bind("Terrias","Loneer");
        var runtime=world.Scopes.Root;
        var api=Take(tools.GetService<IDiagnosticQueryApi>());
        var settings=Take(tools.GetService<IDiagnosticSettingsApi>());
        var events=Take(terrias.GetService<ILogEventRegistry>());
        var logger=Take(terrias.GetService<ILoggingApi>()).Logger;
        var fileSettings=Take(tools.GetService<ISettingsApi>());
        var operationApi=Take(tools.GetService<IOperationApi>());
        void Set(string name,string json)
        {
            string key="Core/Diagnostics."+name;
            var item=Take(fileSettings.GetEffectiveSetting(key,runtime));
            var tx=Take(operationApi.BeginOperation(new OperationRequest(runtime,Guid.NewGuid().ToString("N"),world.Scopes.LocalPlayer,"SetDiagnostic"))).Transaction!;
            Take(fileSettings.SetPlayerOverride(tx,key,item.Revision,json));
            Check(Take(operationApi.Commit(tx)).Status==OperationStatus.Committed,"setting "+name+" committed");
        }
        try
        {
            int expensive=0;
            for(int i=0;i<276;i++)Diag.For(world.Log,"content.applied")?.Write(("id",++expensive));
            for(int i=0;i<235;i++)Diag.For(world.Log,"resource.published")?.Write(("id",++expensive));
            for(int i=0;i<58;i++)Diag.For(world.Log,"module.activated")?.Write(("module",++expensive));
            for(int i=0;i<16;i++)Diag.For(world.Log,"registration.created")?.Write(("id",++expensive));
            Check(expensive==0 && game.Count==0,"585 routine startup events skip field evaluation and game output");
            world.Diagnostics.Module("Terrias","Loneer",ModuleHealth.Available);
            world.Diagnostics.Module("AuraTools","Tools",ModuleHealth.Available);
            world.Diagnostics.Started(new[]{"Terrias","AuraTools"},2,41);
            Check(game.Count==3 && game.Last().Contains("2 个模块可用"),"two product summaries and one aggregate");
            var spec=new LogEventSpec("score.progress","Terrias.Characters.Loneer",LogCategory.Business,LogLevel.Debug,
                new[]{new LogField("count",LogFieldType.Count),new LogField("play",LogFieldType.Identifier)}).WithSystemAlias("洛奈尔");
            Take(events.Register(spec));Take(events.Register(spec));
            Check(!events.Register(spec.WithSystemAlias("另一别名")).IsSuccess,"alias changes require explicit update");
            Check(!events.Register(new LogEventSpec(spec.Id,"Other",LogCategory.Business,LogLevel.Error,spec.Fields)).IsSuccess,
                "conflicting declaration cannot replace registered fields");
            Check(!logger.IsEnabled(spec.Id),"standard mode excludes character debug data");
            Check(!Take(terrias.GetService<IDiagnosticSettingsApi>()).StartTrace(runtime,TraceWindow.Manual,new DiagnosticFilter()).IsSuccess,
                "third party cannot enable global trace");
            world.Diagnostics.ViewChanged("archive",true);
            Take(settings.StartTrace(runtime,TraceWindow.View,new DiagnosticFilter{Minimum=LogLevel.Debug}));
            Check(logger.IsEnabled(spec.Id),"view trace is active while its owner exists");
            world.Diagnostics.ViewChanged("other",true);world.Diagnostics.ViewChanged("other",false);
            Check(logger.IsEnabled(spec.Id),"closing an unrelated overlay does not end the origin trace");
            world.Diagnostics.ViewChanged("archive",false);
            Check(!logger.IsEnabled(spec.Id),"closing the tracked view disarms detail");
            Take(settings.StartTrace(runtime,TraceWindow.NextBattle,new DiagnosticFilter{System="Loneer",Minimum=LogLevel.Trace}));
            Check(!logger.IsEnabled(spec.Id),"next battle trace is dormant before battle");
            var adventure=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"first");
            var battle=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"first");
            string trace=Take(terrias.GetService<ITraceApi>()).BeginTrace(battle).Value;
            var ctx=new LogContext(battle,new OperationId("sensitive-operation"),new OperationId("parent"),new StepId("child"),trace,17);
            Check(logger.IsEnabled(spec.Id),"selected battle opens the specified trace");
            Check(!logger.Emit(spec.Id,ctx,("count",8),("actor","foreign")).IsSuccess,"cannot inject an actor or undeclared field");
            Take(logger.Emit(spec.Id,ctx,("count",3),("play","hidden-play")));
            var page=Take(api.Query(battle,new DiagnosticFilter{Trace=trace}));
            var row=page.Entries.Single();
            Check(!Take(api.Query(battle,new DiagnosticFilter{Trace=trace},limit:1)).HasMore,"A full last page offered an empty next page.");
            Check(row.Provider=="Terrias"&&row.Module=="Loneer"&&row.Operation.Length>0&&row.Battle.Length>0&&
                row.Revision==17&&row.Step.Length>0&&row.ParentOperation.Length>0,"scope, module, step, revision and parent survive query");
            Check(Take(api.Query(adventure,new DiagnosticFilter{Operation=row.Operation})).Entries.Count==1,"adventure includes child battle");
            var privateSpec=new LogEventSpec("score.local","Terrias.Characters.Loneer",LogCategory.Business,LogLevel.Info,
                new[]{new LogField("play",LogFieldType.Identifier)},LogVisibility.Personal,aggregate:true);
            Take(events.Register(privateSpec));
            Take(logger.Emit(privateSpec.Id,ctx,("play","secret-personal-value")));
            Take(logger.Emit(privateSpec.Id,ctx,("play","secret-personal-value")));
            Check(Take(api.Query(runtime,new DiagnosticFilter{Event=privateSpec.Id})).Entries.Count==0,"private event stays out of public API");
            world.Scopes.Close(battle);
            Check(!logger.IsEnabled(spec.Id)&&!logger.Emit(spec.Id,ctx,("count",12),("play","x")).IsSuccess,"closed scope expires trace and rejects stale producer");
            Check(!api.Query(battle,new DiagnosticFilter()).IsSuccess,"scope checks apply to diagnostic reads");
            Take(settings.StartTrace(runtime,TraceWindow.Manual,new DiagnosticFilter{Minimum=LogLevel.Trace}));
            Diag.For(world.Log,"presentation.transition")?.Write(("action","field.ready"),("binding","private-lease"),("frame",83));
            Diag.For(world.Log,"combat.segment")?.Write(("operation","one"),("step","hit"),("actor","76561198000012345"),("hp",4));
            Diag.For(world.Log,"operation.finished")?.Write(("operation","one"),("status",OperationStatus.Committed));
            var segment=Take(api.Query(runtime,new DiagnosticFilter{Event="combat.segment"})).Entries.Single();
            var one=Take(api.Query(runtime,new DiagnosticFilter{Operation=segment.Operation},limit:1));
            var two=Take(api.Query(runtime,new DiagnosticFilter{Operation=segment.Operation},one.Cursor,1));
            Check(one.HasMore&&!two.HasMore&&two.Entries.Count==1,"Lookahead lost an entry or exposed a phantom page.");
            Check(Take(api.Query(runtime,new DiagnosticFilter{Operation=segment.Operation})).Entries.Count==2,"combat step and transaction join on canonical id");
            using(world.Diagnostics.Correlate("one-intent"))
            {
                Diag.For(world.Log,"network.command.received")?.Write(("ticket","one-ticket"),("intent","one-intent"));
                Diag.For(world.Log,"network.command.committed")?.Write(("ticket","one-ticket"),("intent","one-intent"),("operation","shared-op"));
            }
            var command=Take(api.Query(runtime,new DiagnosticFilter{Event="network.command.received"})).Entries.Single();
            Check(Take(api.Query(runtime,new DiagnosticFilter{Trace=command.Trace})).Entries.Count==2&&command.Ticket.Length>0,"host and receipt correlation");
            Take(settings.StopTrace());
            for(int i=0;i<100;i++)Diag.For(world.Log,"gui.library.icon-unavailable")?.Write(("id","icon-A"),("reason",new IOException(@"C:\Users\private-name\bad.png")));
            Diag.For(world.Log,"gui.library.icon-unavailable")?.Write(("id","icon-B"),("reason",new IOException(@"C:\Users\private-name\bad.png")));
            Check(game.Count(l=>l.Contains("gui.library.icon-unavailable"))==2,"repeat key preserves distinct resource failures");
            Diag.For(world.Log,"module.stop-failed")?.Write(("reason",new InvalidOperationException("{\"token\":\"never-log-this\"}")));
            using(Diag.Time(world.Log,"media.inactive")){}
            using(Diag.Time(world.Log,"field.frame.embers")){}
            Set("Metrics","true");
            var perf=Take(terrias.GetService<IPerformanceApi>());
            Check(perf.Enabled,"independent metrics setting");
            Take(perf.Measure(runtime,"character.resolve",3,1.25,128));
            var measured=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"timing");
            for(int i=0;i<3;i++)using(Diag.Time(world.Log,"media.tick")){}
            world.Diagnostics.Measure("field.publish",1,0);
            using(Diag.Time(world.Log,"field.mount")){}
            for(int i=0;i<4;i++)using(Diag.Time(world.Log,"field.frame.embers")){}
            world.Scopes.Close(measured);
            Set("Mode","\"诊断\"");
            Set("Systems","\"洛奈尔\"");
            Check(logger.IsEnabled(spec.Id),"character filter resolves Chinese alias");
            Take(events.Update(spec.WithSystemAlias("晨星")));
            Check(!logger.IsEnabled(spec.Id),"old alias no longer enables new events");
            Set("Systems","\"晨星\"");
            Check(logger.IsEnabled(spec.Id),"provider supplies arbitrary search aliases");
            Take(events.Unregister(spec.Id));
            Check(!logger.IsEnabled(spec.Id),"unregister removes emission rights");
            Set("Enabled","false");
            Diag.For(world.Log,"operation.finished")?.Write(("operation","disabled-file"));
            Check(Take(api.Query(runtime,new DiagnosticFilter{Operation=RuntimeDiagnostics.Token("disabled-file")})).Entries.Count==1,"file switch leaves in-memory diagnostics usable");
        }
        finally { terrias.Close();tools.Close();world.Close(); }
        string[] files=Directory.GetFiles(Path.Combine(root,"Core","Diagnostics"),"*",SearchOption.AllDirectories);
        string full=string.Join("\n",files.Select(File.ReadAllText).Concat(game));
        foreach(var raw in new[]{"76561198000012345","hidden-play","private-name","sensitive-operation","never-log-this","secret-personal-value",
            RuntimeDiagnostics.Token("disabled-file")})
            Check(!full.Contains(raw),"sensitive or disabled data absent");
        var rows=files.Where(p=>p.EndsWith(".jsonl")).SelectMany(File.ReadLines).Select(JObject.Parse).ToList();
        var metrics=rows.Where(r=>(string?)r["event"]=="diagnostics.metric").Select(r=>r["data"]!).ToArray();
        Check(rows.Any(r=>(string?)r["event"]=="presentation.transition"&&(int?)r["data"]?["frame"]==83&&
            (string?)r["data"]?["binding"]==RuntimeDiagnostics.Token("private-lease"))&&!full.Contains("private-lease"),
            "Presentation frame trace omits raw binding names");
        Check(!metrics.Any(r=>(string?)r["metric"]=="media.inactive")&&
              metrics.Any(r=>(string?)r["metric"]=="media.tick"&&(long?)r["count"]>=3&&(double?)r["ms"]>=0)&&
              metrics.Any(r=>(string?)r["metric"]=="field.mount"&&(long?)r["count"]==1)&&
              metrics.Any(r=>(string?)r["metric"]=="field.frame.embers"&&(long?)r["count"]==4&&(double?)r["ms"]>=0)&&
              metrics.Any(r=>(string?)r["metric"]=="field.publish"&&(long?)r["count"]==1),"opt-in presentation timings");
        Check(rows.Any(r=>(string?)r["event"]=="module.stop-failed" && (string?)r["data"]?["exceptionType"]=="System.InvalidOperationException"
             && r["data"]?["stack"]==null),"public journal excludes exception text and stacks");
        Check(rows.Any(r=>(string?)r["event"]=="score.progress" && (int?)r["data"]?["count"]==3),"typed trace data written");
        Check(rows.Any(r=>(string?)r["event"]=="operation.finished"),"JSONL runtime output");
        Check(files.Any(p=>p.EndsWith(".log")) && !rows.Any(r=>(string?)r["event"]=="score.local"),"player-scoped file isolation");
        Check(!game.Any(l=>l.Contains("score.local")) && !rows.Any(r=>(string?)r["data"]?["originalEvent"]=="score.local"),"repeat summaries inherit personal visibility");
        Check(game.Any(l=>l.Contains("99 次")),"suppressed events summarized on shutdown");
        FailedActivation(Path.Combine(root,"startup-failure"));
        NetworkRoundTrip(root);
        Overload();
        Rotate(root);
    }

    private sealed class FailingCatalog:INativeContentBoundary
    {
        public string Locale=>"zh-CN";
        public IEnumerable<NativeDefinition> Read(IEnumerable<ContentPackage> packages)=>
            throw new InvalidOperationException(@"C:\Users\private-player\bad.dat");
        public void Close(){}
        public bool Cached(ContentKind kind,string id)=>throw new NotSupportedException();
        public (bool?,bool?) Admission(ContentKind kind,string id,IReadOnlyDictionary<string,string> fields)=>throw new NotSupportedException();
        public Result<Unit> Apply(ContentKind kind,string id,IReadOnlyDictionary<string,string>? original,
            IReadOnlyDictionary<string,string>? before,IReadOnlyDictionary<string,string>? after)=>throw new NotSupportedException();
    }

    private static void FailedActivation(string root)
    {
        var round=new ModuleRound("bootstrap-test",1,new ModuleAssemblyStore());
        var game=new List<string>();
        bool failed=false;
        try { round.Start(new[]{Path.Combine(root,"Fixture")},game.Add,new FailingCatalog()); }
        catch(InvalidOperationException error) when(error.Message.Contains("private-player")) { failed=true; }
        finally { round.Stop(game.Add); }
        var path=Directory.GetFiles(root,"Runtime.jsonl",SearchOption.AllDirectories).Single();
        var rows=File.ReadLines(path).Select(JObject.Parse).ToList();
        var row=rows.Single(r=>(string?)r["event"]=="runtime.failed");
        Check(failed && (string?)row["level"]=="Critical" && (string?)row["data"]?["point"]=="ContentCatalog.AttachNative" &&
            (string?)row["data"]?["exceptionType"]=="System.InvalidOperationException" &&
            rows.Skip(rows.IndexOf(row)+1).Any(r=>(string?)r["event"]=="runtime.deactivated"),
            "Activation failure must be journaled before teardown and propagated to the entry");
        Check(!File.ReadAllText(path).Contains("private-player") && !game.Any(s=>s.Contains("private-player")||s.Contains("runtime.failed")),
            "Startup diagnostics exposed the exception text or duplicated the entry's error");
    }

    private static void NetworkRoundTrip(string root)
    {
        var h=new RoundServices("local-host",8,Path.Combine(root,"h"),_=>{});
        var c=new RoundServices("local-guest",73,Path.Combine(root,"c"),_=>{});
        var hl=h.Scopes;var cl=c.Scopes;
        hl.LocalPlayer=new OwnerRef(OwnerKind.Player,"host-id");
        cl.LocalPlayer=new OwnerRef(OwnerKind.Player,"client-id");cl.Authority=()=>false;
        var host=h.Bind("AuraTools","Network");var client=c.Bind("AuraTools","Network");
        try
        {
            hl.Open(ScopeKind.Lobby,hl.Root,OwnerRef.System,"lobby");
            var lobby=cl.Open(ScopeKind.Lobby,cl.Root,OwnerRef.System,"lobby");
            var filter=new DiagnosticFilter{Minimum=LogLevel.Trace};
            Take(Take(host.GetService<IDiagnosticSettingsApi>()).StartTrace(hl.Root,TraceWindow.Manual,filter));
            Take(Take(client.GetService<IDiagnosticSettingsApi>()).StartTrace(cl.Root,TraceWindow.Manual,filter));
            var server=h.NetworkActions;var guest=c.NetworkActions;
            server.SetServer(true);server.SetMembers("host-id",new[]{"host-id","client-id"});
            string? original=null;
            void Deliver(string wire)
            {
                if((string?)JObject.Parse(wire)["type"]=="command")original=wire;
                server.ReceiveFromClient(new NetworkActionService.Sender("client-id",false,()=>true),wire,guest.ReceiveFromHost);
            }
            guest.SetClient(Deliver);guest.Hello();
            var spec=new NetworkActionSpec("Observe",1,ScopeKind.Lobby,NetworkInitiator.RoomMember,"Check.v1","Record.v1");
            int executed=0;
            var send=Take(client.GetService<INetworkActionApi>());
            Take(send.RegisterNetworkAction<int>(spec,_=>Result<Unit>.Success(Unit.Value),(_,__)=>Result<string>.Success("{}")));
            Take(Take(host.GetService<INetworkActionApi>()).RegisterNetworkAction<int>(spec,_=>Result<Unit>.Success(Unit.Value),
                (_,__)=>{executed++;return Result<string>.Success("{}");}));
            var ticket=Take(send.SubmitNetworkAction(new NetworkActionRequest<int>("AuraTools/Observe",1,lobby,"trace-intent",4)));
            var receipt=Take(send.GetNetworkResult(ticket));
            Check(receipt.Status==OperationStatus.Committed && original!=null,"host committed a real named action through the loopback transport");
            Deliver(original!);
            var hostRows=Take(Take(host.GetService<IDiagnosticQueryApi>()).Query(hl.Root,new DiagnosticFilter{Category=LogCategory.Network})).Entries;
            var clientRows=Take(Take(client.GetService<IDiagnosticQueryApi>()).Query(cl.Root,new DiagnosticFilter{Category=LogCategory.Network})).Entries;
            var written=hostRows.Single(r=>r.Event=="network.command.committed");
            var reply=clientRows.Single(r=>r.Event=="network.receipt.received");
            Check(written.Ticket==reply.Ticket && reply.Ticket!="" && written.Operation==reply.Operation && reply.Operation!="" &&
                written.Trace==reply.Trace && written.Trace!="" && written.Role=="Host" && reply.Role=="Client",
                "host and guest correlate despite different local runtime and scope IDs");
            Check(executed==1 && hostRows.Count(r=>r.Event=="network.command.reused")==1,"replayed intent yields one commit and one reuse");
        }
        finally {client.Close();host.Close();c.Close();h.Close();}
    }

    private static void Overload()
    {
        using var entered=new ManualResetEventSlim();
        using var resume=new ManualResetEventSlim();
        var output=new List<int>();long lost=0;
        var writer=new LogDispatcher<int>((batch,gap)=>{ entered.Set();resume.Wait(2000);output.AddRange(batch);lost+=gap.Count; },e=>throw e);
        writer.Offer(1,2,1,8,1);
        Check(entered.Wait(2000),"worker received first event");
        for(int i=2;i<=80;i++)writer.Offer(i,0,i,8,100);
        writer.Offer(81,2,81,8,100);
        resume.Set();
        Check(writer.Close(2000)&&output.Last()==81&&lost+output.Count==81,"bounded queue preserves errors and accounts for every loss");
    }
    private static void Rotate(string root)
    {
        string path=Path.Combine(root,"rotation");
        var first=new SessionLog(path,55);first.Open("{}");first.Append("Runtime","{\"a\":1}\n");first.Append("Runtime","{\"a\":2}\n");
        first.Close();
        var dir=Directory.GetDirectories(path).Single();
        File.WriteAllText(Path.Combine(dir,"foreign.jsonl"),"unowned");
        Check(Directory.GetFiles(dir,"Runtime*.jsonl").Length==2,"size-based segment rotation");
        Thread.Sleep(15);
        var second=new SessionLog(path,55);second.Open("{}");second.Append("Trace","{}\n");second.Sweep(1,10000,10000);second.Close();
        Check(File.Exists(Path.Combine(dir,"foreign.jsonl"))&&Directory.GetFiles(dir,"Runtime*.jsonl").Length==0,
            "retention removes only files carrying the matching ownership header");
    }
}
