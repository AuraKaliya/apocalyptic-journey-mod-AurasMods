using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal sealed class StartFileChecks:ICoreSession,IDisposable
{
    private readonly SessionAccess access;
    private readonly ISystemFileApi files;
    private readonly IOperationApi ops;
    private readonly object store;
    private readonly Type state;
    private const BindingFlags Local=BindingFlags.NonPublic|BindingFlags.Instance;
    public ProviderId Provider=>access.Provider;
    public ModuleId Module=>access.Module;
    public Result<T> GetService<T>() where T:class=>Result<T>.Success(new object[]{files,ops,access}.OfType<T>().Single());
    public Result<ScopeRef> GetScope(ScopeKind kind,ScopeRef? parent,OwnerRef owner)=>access.Resolve(kind,parent,owner);
    private StartFileChecks(Assembly runtime,string root,string player)
    {
        Directory.CreateDirectory(root);
        var scopes=new ScopeCatalog("start-test",1,_=>{}){LocalPlayer=new OwnerRef(OwnerKind.Player,player),ProfileReady=true,Authority=()=>true};
        access=new SessionAccess(scopes,"AuraTools","Starter",_=>{});
        var coordinator=new OperationCoordinator(root,_=>{});
        files=new SystemFileStore(root,coordinator).Bind(access);ops=coordinator.Bind(access);
        var setup=runtime.GetType("AuraTools.Storage.SettingsFiles",true)!.GetMethod("Register",BindingFlags.NonPublic|BindingFlags.Static)!;
        _=((Result<Unit>)setup.Invoke(null,new object[]{files})!).Value;
        state=runtime.GetType("AuraTools.Storage.StartWorkspace",true)!;
        store=Activator.CreateInstance(runtime.GetType("AuraTools.Storage.ConfiguredStartFile",true)!,Local,null,new object[]{this},null)!;
    }
    public void Dispose()=>access.Close();
    private object Call(string name,params object[] args)=>store.GetType().GetMethods(Local).Single(m=>m.Name==name&&m.GetParameters().Length==args.Length).Invoke(store,args)!;
    private object Load()
    {
        var result=Call("Load");
        return result.GetType().GetProperty("Value")!.GetValue(result)!;
    }
    private static void Check(bool condition,string reason)
    {if(!condition)throw new InvalidOperationException("Start workspace: "+reason);}
    internal static void Run(Assembly runtime,string root)
    {
        const string original="{\"enabled\":true,\"global\":{\"cardsMode\":\"replace\",\"cards\":[\"a\",\"b\",\"a\"],\"relicsMode\":\"native\",\"relics\":[]},\"roles\":[]}";
        using(var file=new StartFileChecks(runtime,root,"p1"))
        {
            var empty=file.Load();
            var initial=JObject.FromObject(empty);
            Check((long)initial["appliedRevision"]! ==0 && !(bool)initial["applied"]!["enabled"]!,
                "a new player has no active plan");
            var update=file.state.GetMethod("Update",Local)!;
            var draft=file.state.GetField("Draft")!;
            var profileData=JObject.Parse(original).ToObject(draft.FieldType)!;
            var next=update.Invoke(empty,new[]{profileData,true,false})!;
            using(ExecutionGuard.Restrict(file.access))
                Check(!((Result<Unit>)file.Call("Save",file.access.Runtime,next)).IsSuccess,"a read-only observation cannot activate a plan");
            _=((Result<Unit>)file.Call("Save",file.access.Runtime,next)).Value;
            var current=file.Load();var stale=file.Load();
            var profile=draft.GetValue(current)!;
            var deck=profile.GetType().GetField("Global")!.GetValue(profile)!;
            ((System.Collections.IList)deck.GetType().GetField("Cards")!.GetValue(deck)!)[1]="missing";
            _=((Result<Unit>)file.Call("SavePreset",file.access.Runtime,profile,"named",0L)).Value;
            Check(!((Result<Unit>)file.Call("SavePreset",file.access.Runtime,profile,"named",0L)).IsSuccess,"preset overwrite requires the observed revision");
            _=((Result<Unit>)file.Call("Save",file.access.Runtime,current)).Value;
            var conflict=(Result<Unit>)file.Call("Save",file.access.Runtime,stale);
            Check(!conflict.IsSuccess&&conflict.Error.Code==CoreErrorCode.StaleRevision,"a stale editor cannot replace the current plan");
        }
        using(var file=new StartFileChecks(runtime,root,"p1"))
        {
            var stored=JObject.FromObject(file.Load());
            Check((long)stored["appliedRevision"]! ==1&&(string?)stored["applied"]!["global"]!["cards"]![1]=="b"&&
                (string?)stored["draft"]!["global"]!["cards"]![1]=="missing"&&stored["draft"]!["global"]!["cards"]!.Values<string>().SequenceEqual(new[]{"a","missing","a"}),
                "reopen the original active revision and independent draft including order and duplicates");
            var preset=file.Call("ReadPreset","named");
            Check((string?)JObject.FromObject(preset.GetType().GetProperty("Value")!.GetValue(preset)!)["global"]!["cards"]![1]=="missing","named preset restored");
        }
        using(var other=new StartFileChecks(runtime,root,"p2"))
            Check((long)JObject.FromObject(other.Load())["appliedRevision"]! ==0,"another player cannot inherit the first player's revision");
        Console.WriteLine("pass personal start file revision, isolation and restart");
    }
}
