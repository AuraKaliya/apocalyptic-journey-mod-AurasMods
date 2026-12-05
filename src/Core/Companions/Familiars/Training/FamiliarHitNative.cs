using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Aura.Core.Api.Hosting;
using Fight.ObjTarget;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class HitEnvelope
    {
        public string Id="",Room="",Target="",Order="";
        public long Membership,Round=-1;
        public Dictionary<string,HitLevel> Levels=new(StringComparer.Ordinal);
    }
    private sealed class RemoteHit
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager Source=null!,Enemy=null!;
        internal object? OriginalParent;
        internal ScriptExecutor? OriginalScript;
        internal string Id="",Order="",Definition="",Target="",Room="";
        internal long Members,Round;
        internal bool TargetProven;
        internal string[] Values=Array.Empty<string>();
        internal bool OriginalUsed;
        internal Aura.Core.Api.Combat.Effects.CombatSettlement? OriginalFact;
        internal Dictionary<string,HitLevel> Levels=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<string,RemoteHit> sentPrimary=new(StringComparer.Ordinal),routedHits=new(StringComparer.Ordinal);
    private sealed class FamiliarHitNative:IDisposable
    {
        private const string PatchId="Aura.Core.Companions.OriginalFamiliarHit";
        private static readonly byte[] Tag=Encoding.ASCII.GetBytes("Aura.FamiliarHit/1");
        private readonly Harmony patches=new Harmony(PatchId);
        private readonly FamiliarSelectionService owner;
        private static FamiliarHitNative? current;
        [ThreadStatic] internal static RemoteHit? Active;
        [ThreadStatic] private static string? authenticated;
        [ThreadStatic] internal static int DamageDepth;
        [ThreadStatic] private static ScriptExecutor? dealing;
        internal static bool Emitting=>emittingEcho!=null&&ReferenceEquals(dealing,emittingEcho.Script)&&emittingEcho.Depth==DamageDepth;
        internal FamiliarHitNative(FamiliarSelectionService owner)
        {
            this.owner=owner;current=this;
            try
            {
                const BindingFlags all=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance;
                var methods=typeof(FightManager).GetMethods(all);
                var invoke=methods.Single(m=>m.Name.StartsWith("InvokeUserCode_CmdSendEvent__",StringComparison.Ordinal));
                var route=methods.Single(m=>m.Name.StartsWith("UserCode_CmdSendEvent__",StringComparison.Ordinal));
                HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(FamiliarHitNative),name);
                patches.Patch(AccessTools.Method(typeof(ScriptExecutor),"Damage",new[]{typeof(string),typeof(string)}),
                    prefix:Hook(nameof(BeforeDamage)),finalizer:Hook(nameof(AfterDamage)));
                patches.Patch(AccessTools.Method(typeof(FightManager),"CmdSendEvent"),prefix:Hook(nameof(Sending)));
                patches.Patch(invoke,prefix:Hook(nameof(ReadSender)),finalizer:Hook(nameof(ReleaseSender)));
                patches.Patch(route,prefix:Hook(nameof(Routing)));
                patches.Patch(AccessTools.Method(typeof(ObjTargetAction),"InternalExecute"),prefix:Hook(nameof(Entering)),finalizer:Hook(nameof(Leaving)));
            }
            catch(Exception e){patches.UnpatchAll(PatchId);owner.log("event=familiar.hit-native-unavailable reason="+e.GetBaseException().Message);}
        }
        private static void ReadSender(NetworkConnectionToClient __2,out string? __state)
        {__state=authenticated;authenticated=__2?.identity?.GetComponent<PlayerManager>()?.PlayerId;}
        private static void ReleaseSender(string? __state)=>authenticated=__state;
        private static void BeforeDamage(ScriptExecutor __instance,out ScriptExecutor? __state)
        {__state=dealing;dealing=__instance;DamageDepth++;}
        private static void AfterDamage(ScriptExecutor? __state){dealing=__state;DamageDepth--;}
        private static byte[] Append(byte[]? original,HitEnvelope mark)
        {
            var bytes=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(mark));
            if(bytes.Length>32768)throw new InvalidOperationException("本人原状态证明超过单次原传输边界。");
            int n=original?.Length??0;var result=new byte[checked(n+bytes.Length+4+Tag.Length)];
            if(n>0)Buffer.BlockCopy(original!,0,result,0,n);
            Buffer.BlockCopy(bytes,0,result,n,bytes.Length);Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length),0,result,n+bytes.Length,4);
            Buffer.BlockCopy(Tag,0,result,n+bytes.Length+4,Tag.Length);return result;
        }
        private static HitEnvelope? Mark(byte[]? original)
        {
            if(original==null||original.Length<4+Tag.Length)return null;
            int end=original.Length-Tag.Length;if(!Tag.SequenceEqual(original.Skip(end)))return null;
            int count=BitConverter.ToInt32(original,end-4);if(count<1||count>32768||count>end-4)return null;
            var mark=JsonConvert.DeserializeObject<HitEnvelope>(Encoding.UTF8.GetString(original,end-4-count,count));
            return mark!=null&&Guid.TryParseExact(mark.Id,"N",out _)&&mark.Round>=0&&mark.Order!=null&&mark.Target!=null&&mark.Levels!=null&&mark.Levels.All(p=>Key(p.Key)&&p.Value!=null&&p.Value.Level>=0&&Key(p.Value.Source))?mark:null;
        }
        private static bool Sending(string __0,string __1,string __2,string __3,ref byte[] __4,string[] __5)
        {
            if(__0!="OnlineDamage"||current==null||__5?.Length!=4||__5[1]!=__3||__5[2]!=__2)return true;
            var owner=current.owner;
            try
            {
                var mark=owner.MarkOwnDamage(__1,__2,__3,__5);
                if(mark==null)return !Emitting;
                __4=Append(__4,mark);return true;
            }
            catch(Exception e){owner.log("event=familiar.hit-wire-unavailable reason="+e.GetBaseException().Message);return !Emitting;}
        }
        private static bool Routing(string __0,string __1,string __2,string __3,byte[] __4,string[] __5)
        {
            if(current==null||__0!="OnlineDamage")return true;
            bool managed=false;try
            {
                var mark=Mark(__4);if(mark==null)return true;
                managed=mark.Order.Length!=0;
                bool admitted=authenticated==__2&&current.owner.AdmitRemoteHit(mark,__1,__2,__3,__5);
                return admitted||mark.Order.Length==0;
            }
            catch(Exception e){current.owner.log("event=familiar.hit-wire-rejected reason="+e.GetBaseException().Message);return !managed;}
        }
        private static bool Entering(ObjTargetAction __instance,out RemoteHit? __state)
        {
            __state=Active;Active=null;
            if(current==null||__instance.ToAction!="OnlineDamage")return true;
            bool managed=false;try
            {
                var mark=Mark(__instance.theData);if(mark==null)return true;
                managed=mark.Order.Length!=0;
                Active=current.owner.OpenRemoteHit(mark,__instance.InstanceId,__instance.SourceInstanceId,__instance.FromDataConfigId,__instance.ThisVars);
                // Only a managed after-hit payment has a second authorization at its native target.
                return Active!=null||mark.Order.Length==0;
            }
            catch(Exception e){current.owner.log("event=familiar.hit-target-unavailable reason="+e.GetBaseException().Message);return !managed;}
        }
        private static void Leaving(RemoteHit? __state)=>Active=__state;
        public void Dispose(){if(ReferenceEquals(current,this)){current=null;Active=null;patches.UnpatchAll(PatchId);}}
    }
    private HitEnvelope? MarkOwnDamage(string target,string from,string definition,string[] values)
    {
        var emitted=FamiliarHitNative.Emitting?emittingEcho:null;
        if(scopes.IsAuthority||hitRules.Count==0&&emitted==null||battleCards.Current is not ScopeRef scope||!scopes.IsLive(scope)||
            FightManager.Instance is not FightManager fight||fight.IsFake||Witch.UI.Window.FightUI.IsReset||FightPlayer.Instance?.Status is not StatusManager source||
            source.InstanceId!=from||host.LocalPlayer.Id!=from||!NativeCompanions.IsRoleWriter(source)||!fight.statuses.TryGetValue(target,out var enemy)||enemy.fatherObject is not Enemy)return null;
        var m=network.CurrentMembership;if(!m.Connected||m.IsHost)return null;
        string stamp=controllers.FamiliarHitTarget(scope,enemy);if(stamp.Length==0&&emitted!=null)return null;
        var mark=new HitEnvelope{Id=Guid.NewGuid().ToString("N"),Room=m.RoomId,Membership=m.Generation,Target=stamp,Round=benefits.ObservedPlayerRound(scope,from,false),
            Order=emitted?.Order??"",Levels=emitted==null?ReadHitLevels(source):new Dictionary<string,HitLevel>()};
        if(emitted!=null)
        {
            if(emitted.NativeSent||emitted.Source!=source||emitted.Enemy!=enemy||!sentPrimary.TryGetValue(emitted.Request.Primary,out var original)||
                !OriginalEchoCaster(original)||!ReferenceEquals(original.OriginalScript,emitted.Script)||emitted.Request.Type!=values[3]&&values[3]!="True")
                throw new InvalidOperationException("原回声执行器与获准目标、类型不一致。");
            emitted.NativeSent=true;
        }
        else sentPrimary[mark.Id]=new RemoteHit{Scope=scope,Fight=fight,Epoch=fight.TempVarsMap,Source=source,Enemy=enemy,OriginalParent=source.fatherObject,OriginalScript=source.MirrorSc as ScriptExecutor,
            Id=mark.Id,Room=m.RoomId,Members=m.Generation,Round=mark.Round,Target=stamp,TargetProven=stamp.Length!=0,Definition=definition,Values=values.ToArray(),Levels=mark.Levels};
        return mark;
    }
    private static bool OriginalEchoCaster(RemoteHit hit)=>hit.OriginalParent!=null&&hit.OriginalScript!=null&&
        ReferenceEquals(hit.Source.fatherObject,hit.OriginalParent)&&ReferenceEquals(hit.Source.MirrorSc,hit.OriginalScript)&&ReferenceEquals(hit.OriginalScript.Self,hit.Source);
    private bool AdmitRemoteHit(HitEnvelope wire,string target,string from,string definition,string[] values)
    {
        var m=network.CurrentMembership;
        if(!m.Connected||!m.IsHost||m.RoomId!=wire.Room||m.Generation!=wire.Membership||!m.Members.Contains(from)||values?.Length!=4||
            values[1]!=definition||values[2]!=from||battleCards.Current is not ScopeRef scope||!familiarFights.TryGetValue(scope,out var battle)||!CurrentBattle(battle)||
            !battle.Original.statuses.TryGetValue(from,out var source)||source.fatherObject is not OtherPlayer||
            !battle.Original.statuses.TryGetValue(target,out var enemy)||enemy.fatherObject is not Enemy)return false;
        string hostTarget=controllers.FamiliarHitTarget(scope,enemy);
        bool targetProven=wire.Target.Length!=0&&wire.Target==hostTarget;
        if(wire.Order.Length!=0&&!targetProven)return false;
        if(wire.Order.Length!=0&&(!remoteEchoes.TryGetValue(wire.Order,out var expected)||expected.Terminal||
            expected.Native.Length!=0||!InOriginalHit(expected.Offer)||expected.Offer.Source!=source||expected.Offer.Enemy!=enemy||
            values[3]!=expected.Permit.Type&&values[3]!="True"))return false;
        if(!admittedHitNonces.Add((scope,wire.Id)))return false;
        routedHits.Add(wire.Id,new RemoteHit{Scope=scope,Fight=battle.Original,Epoch=battle.Original.TempVarsMap,Source=source,Enemy=enemy,
            Id=wire.Id,Room=m.RoomId,Members=m.Generation,Round=wire.Round,Target=wire.Target,TargetProven=targetProven,Definition=definition,Values=values.ToArray(),Levels=wire.Levels,Order=wire.Order});
        if(wire.Order.Length!=0)remoteEchoes[wire.Order].Native=wire.Id;
        return true;
    }
    private RemoteHit? OpenRemoteHit(HitEnvelope wire,string target,string from,string definition,string[] args)
    {
        if(!routedHits.TryGetValue(wire.Id,out var source)||source.OriginalUsed||source.Room!=network.CurrentMembership.RoomId||
            source.Members!=network.CurrentMembership.Generation||!scopes.IsLive(source.Scope)||!ReferenceEquals(FightManager.Instance,source.Fight)||
            !ReferenceEquals(source.Fight.TempVarsMap,source.Epoch)||!source.Fight.statuses.TryGetValue(from,out var actor)||!ReferenceEquals(actor,source.Source)||
            !source.Fight.statuses.TryGetValue(target,out var enemy)||enemy.fatherObject is not Enemy||enemy.CurHp<=0||
            source.Definition!=definition||!source.Values.SequenceEqual(args))return null;
        source.TargetProven=source.TargetProven&&ReferenceEquals(enemy,source.Enemy)&&source.Target==controllers.FamiliarHitTarget(source.Scope,enemy);
        if(source.Order.Length!=0&&(!source.TargetProven||!remoteEchoes.TryGetValue(source.Order,out var expected)||expected.Terminal||expected.Native!=wire.Id||
            !InOriginalHit(expected.Offer)))return null;
        // A genuine native hit may consume the original first-hit opportunity even when its target can no longer receive a managed effect.
        source.Enemy=enemy;
        routedHits.Remove(wire.Id);return source;
    }
}
