using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    // Null delegates to the native loader, empty reads menu files, a mode ID narrows one native deletion.
    [ThreadStatic] private static string? menuReadMode;
    internal const string WorldIdentity="AuraMode.RunIdentity", WorldSimulation="Witch:world-simulation";
    private ModeChoiceUI? ordinaryMenu;
    private bool selectingOrdinary;
    private string? creatingSlot;
    internal static bool ConfirmedWorld=>GameSaveManager.GetNowSave() is {} save&&save.modeType=="Normal"&&
        save.GameVars?.TryGetValue(WorldIdentity,out var id)==true&&id==WorldSimulation&&Identify(save) is {Certain:true,Custom:false};
    private string? replacementStamp;
    private readonly Dictionary<string,string?> nativeMenuStamps=new(StringComparer.Ordinal);
    private static bool IsMenuNative(string id)=>AdventureModeService.Bases.Contains(id)||id=="Story";
    private void AttachSaveFilter()
    {
        patches.Patch(AccessTools.Method(typeof(ModeChoiceUI),"CreateNewSave"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(ConfirmNativeReplacement)));
        patches.Patch(AccessTools.Method(typeof(ModeChoiceUI),"ReturnGame"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(VerifyNativeContinue)));
        patches.Patch(AccessTools.Method(typeof(ModeChoiceUI),"DeleteExistingSavesForMode"),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginDelete)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndDelete)));
        patches.Patch(AccessTools.Method(typeof(ModeChoiceUI),"RefreshBeforeSaveCache"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginMenuRefresh)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndMenuRefresh)));
        patches.Patch(AccessTools.Method(typeof(ModeChoiceUI),"TryGetCachedSave"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginMenuRead)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndMenuRead)));
        patches.Patch(AccessTools.Method(typeof(GameSaveManager),"LoadAll"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(ReadMenuFiles)),postfix:new HarmonyMethod(typeof(NativeModes),nameof(DeletionCandidates)));
    }
    private static bool ConfirmNativeReplacement(ModeChoiceUI __instance,string __0)
    {
        var h=current;if(h==null||!IsMenuNative(__0))return true;
        if(!__instance.isActiveAndEnabled||!__instance.canClick||h.IsRemote)return false;
        var saves=SavedModes(__0);
        if(saves.Count==0)return true;
        if(saves.Count!=1||!saves[0].Valid){h.ExplainStart("本模式有重复、损坏或归属待核实的存档，已保留原件。");return false;}
        var original=saves[0].Stamp;
        if(h.replacementStamp!=null)return h.replacementStamp==original;
        var choices=h.World.MenuChoices;if(choices==null||choices.HasPendingInput)return false;
        var prompt=choices.Request(h.SaveDialog("NativeReplace."+__0,__0,saves[0].Save,true),selection=>
        {
            if(selection!="Replace")return Api.Operations.Result<Api.Operations.Unit>.Success(Api.Operations.Unit.Value);
            var live=SavedModes(__0);
            if(!ReferenceEquals(current,h)||__instance==null||!__instance.isActiveAndEnabled||!__instance.canClick||h.IsRemote||
                live.Count!=1||!live[0].Valid||live[0].Stamp!=original)
                return Api.Operations.Result<Api.Operations.Unit>.Failure(Api.Operations.CoreErrorCode.StaleRevision,"原存档或窗口已经改变。");
            h.replacementStamp=original;try{__instance.CreateNewSave(__0);}finally{h.replacementStamp=null;}
            return Api.Operations.Result<Api.Operations.Unit>.Success(Api.Operations.Unit.Value);
        });
        if(prompt.IsSuccess)
        {
            var lease=((Aura.Core.Api.Presentation.IChoiceViewLifetime)choices).TrackChoice(prompt.Value);
            if(lease.IsSuccess){h.modePrompt?.Dispose();h.modePrompt=lease.Value;h.promptOwner=__instance;}
            else choices.Cancel(prompt.Value);
        }
        return false;
    }
    private static bool VerifyNativeContinue(ModeChoiceUI __instance,string __0)
    {
        var host=current;if(host==null||!IsMenuNative(__0))return true;
        if(!__instance.isActiveAndEnabled||!__instance.canClick||host.IsRemote)return false;
        var live=SavedModes(__0);
        if(live.Count==1&&live[0].Valid&&host.nativeMenuStamps.TryGetValue(__0,out var original)&&live[0].Stamp==original)
        {ModeChoiceUI.beforeSave[__0]=live[0].Save;return true;}
        host.ExplainStart("存档已经改变或有多份候选，请重新打开模式选择。");return false;
    }
    internal static bool OwnsMenuSlot(string id,IReadOnlyList<ModePlan> plans)=>IsMenuNative(id)||plans.Any(p=>p.ModeId==id);
    // A single refresh has two consumers (native list and mode ownership).
    // Keep failed reads and name mismatches so the second pass cannot lose
    // an ambiguous save. Replacement/deletion never uses this snapshot.
    private sealed class RefreshReads
    {
        internal readonly Dictionary<string,SaveInfo?> Files=new(StringComparer.Ordinal);
        internal readonly string? Mode=menuReadMode;
        internal readonly RefreshReads? Previous=refresh;
    }
    [ThreadStatic] private static RefreshReads? refresh;
    private static void BeginMenuRefresh(out RefreshReads __state)
    {__state=refresh=new RefreshReads();menuReadMode="";}
    private static void EndMenuRefresh(RefreshReads __state)
    {if(__state!=null){menuReadMode=__state.Mode;refresh=__state.Previous;}}
    private static void BeginMenuRead(string __0,out string? __state)
    {__state=menuReadMode;menuReadMode=OwnsMenuSlot(__0,RegisteredModes())?"":null;}
    private static void EndMenuRead(string? __state)=>menuReadMode=__state;
    private static bool ReadMenuFiles(ref List<SaveInfo> __result)
    {
        if(menuReadMode==null)return true;
        var saves=new List<SaveInfo>();
        if(Directory.Exists(SaveInfo.SavePath))foreach(var path in Directory.EnumerateFiles(SaveInfo.SavePath,"*.sav"))
        {
            var name=Path.GetFileNameWithoutExtension(path);
            var save=ReadPhysical(name);
            if(refresh!=null&&menuReadMode=="")refresh.Files[name]=save;
            if(save!=null&&save.Name==name)saves.Add(save);
        }
        __result=saves;return false;
    }
    private static SaveInfo? ReadPhysical(string name)
    {
        try{return SaveInfo.Load(name);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException or System.Security.Cryptography.CryptographicException or FormatException or ArgumentException){return null;}
    }
    private static bool OriginalName(string? name,string prefix)
    {
        if(name==null||name.Length<=prefix.Length||!name.StartsWith(prefix,StringComparison.Ordinal))return false;
        for(int i=prefix.Length;i<name.Length;i++)if(name[i]<'0'||name[i]>'9')return false;
        return true;
    }
    private static void BeginDelete(string __0,out string? __state)
    {
        __state=menuReadMode;
        var host=current;
        menuReadMode=host!=null&&OwnsMenuSlot(__0,RegisteredModes())?__0:null;
        if(menuReadMode==null||host==null||host.creatingSlot!=__0)return;
        host.creatingSlot=null;
        var created=GameEntryUI.selectedSave;
        if(host.IsRemote||created==null||!ReferenceEquals(created,GameSaveManager.GetNowSave())||!OriginalName(created.Name,__0))return;
        // The game assigns a random five-digit filename before deleting the old slot. Keep the new identity distinct even on a collision.
        if(!File.Exists(Path.Combine(SaveInfo.SavePath,created.Name+".sav")))return;
        long suffix=DateTime.UtcNow.Ticks;
        do{created.Name=__0+(suffix++).ToString(System.Globalization.CultureInfo.InvariantCulture);}
        while(File.Exists(Path.Combine(SaveInfo.SavePath,created.Name+".sav")));
    }
    private static void EndDelete(string? __state)=>menuReadMode=__state;
    // Each call to the game's Saves getter deserializes new objects. Filter the list the native delete actually consumes.
    private static void DeletionCandidates(ref List<SaveInfo> __result)
    {
        var h=current;var mode=menuReadMode;if(h==null||string.IsNullOrEmpty(mode))return;
        var safe=new List<SaveInfo>();
        foreach(var save in __result)
        {
            var identity=Identify(save);
            if(!identity.FitsSlot(mode)||!ModeChoiceUI.CheckSave(save))continue;
            if(h.replacementStamp==null||Stamp(save)!=h.replacementStamp)continue;
            if(mode.StartsWith("AuraMode.",StringComparison.Ordinal))save.modeType=mode;
            safe.Add(save);
        }
        __result=safe;
    }
    private static IReadOnlyList<ModePlan> RegisteredModes()=>current?.World.SaveIdentityPlans()??Array.Empty<ModePlan>();
    internal readonly struct SaveIdentityResult
    {
        internal readonly string Mode;
        internal readonly bool Certain,Custom;
        internal SaveIdentityResult(string mode,bool certain,bool custom){Mode=mode;Certain=certain;Custom=custom;}
        internal string? CustomMode=>Certain&&Custom?Mode:null;
        internal bool External=>!Custom&&(!Certain||!IsMenuNative(Mode));
        internal bool FitsSlot(string id)=>Certain&&Mode==id&&Custom!=IsMenuNative(id);
        internal static SaveIdentityResult FromMode(string id)=>new(id,true,QualifiedMode(id));
    }
    private static bool QualifiedMode(string? id)
    {
        const string prefix="AuraMode.";
        if(id==null||!id.StartsWith(prefix,StringComparison.Ordinal))return false;
        int split=id.LastIndexOf('.');
        return split>prefix.Length&&AdventureModeService.Id(id.Substring(split+1));
    }
    internal static string RecordedModeTitle(SaveInfo save)
    {
        var identity=Identify(save);
        return identity.Certain?DisplayMode(identity.Mode):"未识别模式";
    }
    private static SaveIdentityResult Identify(SaveInfo save)=>Identify(save,RegisteredModes());
    private static SaveIdentityResult Identify(SaveInfo save,IReadOnlyList<ModePlan> plans)=>
        Identify(save.Name,save.modeType,save.GameVars,plans);
    internal static SaveIdentityResult Identify(string? name,string? rawMode,IReadOnlyDictionary<string,string>? vars,IReadOnlyList<ModePlan> plans)
    {
        string raw=rawMode??"";
        if(vars==null)return new SaveIdentityResult(raw,false,false);
        bool hasMarker=vars.TryGetValue(AdventureModeService.Marker,out var mark);
        string? candidate=null;
        ModePlan? declared=null;
        bool verified=true,registered=false;
        void Claim(string id,bool evidence)
        {
            candidate??=id;
            verified=verified&&candidate==id&&evidence;
        }
        for(int i=0;i<plans.Count;i++)
        {
            var plan=plans[i];
            if(plan.ModeId==mark)declared=plan;
            if(plan.ModeId==raw)registered=true;
            if(plan.Spec.LegacySave is {} single)
            {
                bool file=OriginalName(name,single.NamePrefix);
                bool marker=vars.TryGetValue(single.Marker,out var value);
                if(file||marker)Claim(plan.ModeId,(raw==plan.Spec.BaseMode||raw==plan.ModeId)&&file&&value=="1");
            }
            if(plan.Expedition?.Legacy is {} legacy&&(raw==legacy.HistoricalMode||OriginalName(name,legacy.HistoricalMode)||
                vars.ContainsKey(legacy.Prefix+"Mode")||vars.ContainsKey(legacy.Prefix+"RunId")))
                Claim(plan.ModeId,(raw==plan.Spec.BaseMode||raw==plan.ModeId||raw==legacy.HistoricalMode)&&LegacyFieldsMatch(vars,legacy));
        }
        bool hasOrigin=vars.TryGetValue(WorldIdentity,out var origin);
        if(hasMarker)
        {
            bool matches=(declared!=null||QualifiedMode(mark))&&(raw==mark||(declared==null?IsMenuNative(raw):raw==declared.Spec.BaseMode)||raw==declared?.Expedition?.Legacy?.HistoricalMode);
            return new SaveIdentityResult(mark??"",matches&&!hasOrigin&&(candidate==null||candidate==mark&&verified),true);
        }
        if(candidate!=null)return new SaveIdentityResult(candidate,verified&&!hasOrigin,true);
        if(raw=="Normal"&&hasOrigin)return new SaveIdentityResult(raw,origin==WorldSimulation,false);
        return new SaveIdentityResult(raw,!IsMenuNative(raw)||OriginalName(name,raw),registered);
    }
    private static string? Stamp(SaveInfo save)
    {
        if(string.IsNullOrWhiteSpace(save.Name)||Path.GetFileName(save.Name)!=save.Name||string.IsNullOrEmpty(save.CreatedTime))return null;
        var path=Path.Combine(SaveInfo.SavePath,save.Name+".sav");
        try{return save.Name+"/"+save.CreatedTime+"/"+AtomicFileStore.Digest(File.ReadAllBytes(path));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return null;}
    }
    private sealed class MenuSave
    {
        internal readonly SaveInfo Save;
        internal readonly string? Stamp;
        internal readonly bool Valid;
        internal MenuSave(SaveInfo save,string? stamp,bool valid){Save=save;Stamp=stamp;Valid=valid;}
    }
    private static List<MenuSave> SavedModes(string id)=>ScanMenuSlots(new[]{id},RegisteredModes())[id];
    internal static bool ClaimsUncertainSlot(string id,string name,string? decoded,string? raw,bool worldIdentity,ModePlan? plan,IReadOnlyDictionary<string,string>? vars=null)
    {
        if(OriginalName(name,id))return true;
        if(IsMenuNative(id))return id=="Normal"&&worldIdentity;
        return decoded==id||raw==id||plan?.Spec.LegacySave is {} old&&(OriginalName(name,old.NamePrefix)||vars?.ContainsKey(old.Marker)==true)||
            plan?.Expedition?.Legacy is {} expedition&&(OriginalName(name,expedition.HistoricalMode)||raw==expedition.HistoricalMode||
                vars?.ContainsKey(expedition.Prefix+"Mode")==true||vars?.ContainsKey(expedition.Prefix+"RunId")==true);
    }
    private static Dictionary<string,List<MenuSave>> ScanMenuSlots(IEnumerable<string> ids,IReadOnlyList<ModePlan> plans,RefreshReads? reads=null)
    {
        var slots=ids.Distinct(StringComparer.Ordinal).ToDictionary(id=>id,_=>new List<MenuSave>(),StringComparer.Ordinal);
        if(!Directory.Exists(SaveInfo.SavePath))return slots;
        foreach(string path in Directory.EnumerateFiles(SaveInfo.SavePath,"*.sav"))
        {
            var name=Path.GetFileNameWithoutExtension(path);
            var save=reads!=null&&reads.Files.TryGetValue(name,out var initial)?initial:ReadPhysical(name);
            bool certain=false;
            string? mode=null;
            if(save!=null){var identity=Identify(save,plans);mode=identity.Mode;certain=identity.FitsSlot(mode);}
            if(certain&&mode!=null)
            {
                if(slots.TryGetValue(mode,out var found))
                {
                    string? stamp=save!.Name==name?Stamp(save):null;
                    found.Add(new MenuSave(save,stamp,stamp!=null&&ModeChoiceUI.CheckSave(save)));
                }
                continue;
            }
            bool world=save?.GameVars?.TryGetValue(WorldIdentity,out var origin)==true&&origin==WorldSimulation;
            foreach(var slot in slots)
                if(ClaimsUncertainSlot(slot.Key,name,mode,save?.modeType,world,plans.FirstOrDefault(p=>p.ModeId==slot.Key),save?.GameVars))
                    slot.Value.Add(new MenuSave(save!,null,false));
        }
        return slots;
    }
}
