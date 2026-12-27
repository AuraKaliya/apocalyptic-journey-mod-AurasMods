using System;
using System.Collections.Generic;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Data.Save;

namespace Aura.Core.Adventure.Modes;

internal enum SaveCommand { New, Continue, Save }

internal sealed partial class AdventureModeService
{
    readonly Dictionary<(string provider,string local), (SessionAccess owner,AdventureSaveKind kind)> saveTypes=new();
    internal IAdventureSaveApi BindSaves(SessionAccess access,WorldCatalog worlds)=>new Saves(this,access,worlds);
    internal bool Indexed(ModePlan mode)=>saveTypes.TryGetValue((mode.Provider,mode.Spec.LocalId),out var entry)&&
        entry.owner.IsActive&&entry.kind==AdventureSaveKind.Adventure;
    internal AdventureRunStore RunFiles(ModePlan mode)
    {
        if(!Indexed(mode)||!host.HasLocalPlayer||!host.IsAuthority||host.LocalPlayer.Id!=GameRuntimeData.Instance?.PlayerId)
            throw new UnauthorizedAccessException("冒险存档需要当前房主身份。");
        return new AdventureRunStore(FinaleRoot,SaveInfo.SavePath,mode,host.LocalPlayer.Id);
    }

    sealed class Saves:IAdventureSaveApi
    {
        readonly AdventureModeService service;
        readonly SessionAccess access;
        readonly WorldCatalog worlds;
        internal Saves(AdventureModeService service,SessionAccess access,WorldCatalog worlds)
        {this.service=service;this.access=access;this.worlds=worlds;}
        public Result<Unit> RegisterSaveType(string localId,AdventureSaveKind kind,int schema)
        {
            var auth=access.CheckContentControl();
            if(!auth.IsSuccess)return auth;
            if(!Id(localId)||kind is not (AdventureSaveKind.Adventure or AdventureSaveKind.World))
                return No(CoreErrorCode.InvalidInput,"存档类型无效。");
            if(schema!=(kind==AdventureSaveKind.World?2:1))return No(CoreErrorCode.UnsupportedVersion,"不支持该存档格式。");
            var key=(access.Provider.Value,localId);
            if(service.saveTypes.TryGetValue(key,out var existing))
                return existing==(access,kind)?Ok():No(CoreErrorCode.Conflict,"已有模块负责此存档。");
            service.saveTypes.Add(key,(access,kind));
            access.OnClose(()=>service.saveTypes.Remove(key));
            return Ok();
        }
        public Result<AdventureSaveStatus> GetSaveStatus(string localId)
        {
            var view=GetSaveSummary(localId);
            return view.IsSuccess?Result<AdventureSaveStatus>.Success(view.Value.Status):Result<AdventureSaveStatus>.Failure(view.Error);
        }
        public Result<AdventureSaveSummary> GetSaveSummary(string localId)=>Inspect(localId,false);
        public Result<AdventureSaveSummary> RebuildIndex(string localId)=>Inspect(localId,true);
        Result<AdventureSaveSummary> Inspect(string id,bool rebuild)
        {
            var auth=rebuild?access.CheckControl():access.CheckRead(access.Runtime);
            if(!auth.IsSuccess)return Result<AdventureSaveSummary>.Failure(auth.Error);
            string provider=access.Provider.Value;
            if(!access.IsAuthority||!access.HasLocalPlayer||!service.saveTypes.TryGetValue((provider,id),out var entry)||entry.owner!=access)
                return Result<AdventureSaveSummary>.Failure(CoreErrorCode.NotAuthorized,"存档需要当前房主及已注册的提供者。");
            try
            {
                if(entry.kind==AdventureSaveKind.World)
                {
                    if(worlds.Owner==access&&worlds.Definition?.Id==id&&GameRuntimeData.Instance?.PlayerId==access.LocalPlayer.Id)
                        return Result<AdventureSaveSummary>.Success(worlds.Storage(access.LocalPlayer.Id).Inspect(rebuild));
                }
                else if(service.Lookup(NativeId(provider,id)) is {} plan)
                    return Result<AdventureSaveSummary>.Success(service.RunFiles(plan).Inspect(rebuild).Summary);
                return Result<AdventureSaveSummary>.Failure(CoreErrorCode.ScopeClosed,"玩法尚未注册或已卸载。");
            }
            catch(Exception e){return Failed<AdventureSaveSummary>(e);}
        }
        Result<T> Failed<T>(Exception error)
        {
            Diag.For(service.Log,"mode.save-unavailable")?.Write(("provider",access.Provider),("reason",error.GetBaseException()));
            return Result<T>.Failure(CoreErrorCode.SourceUnavailable,"存档暂时不可用，已保留原件。");
        }
        public Result<Unit> CreateSave(AdventureSaveSummary expected)=>Request(expected,SaveCommand.New);
        public Result<Unit> LoadSave(AdventureSaveSummary expected)=>Request(expected,SaveCommand.Continue);
        public Result<Unit> SaveProgress(AdventureSaveSummary expected)=>Request(expected,SaveCommand.Save);
        Result<Unit> Request(AdventureSaveSummary expected,SaveCommand command)
        {
            var auth=access.CheckControl();
            if(!auth.IsSuccess)return auth;
            if(expected==null)return No(CoreErrorCode.InvalidInput,"需要当前存档状态。");
            var live=GetSaveSummary(expected.LocalId);
            if(!live.IsSuccess)return Result<Unit>.Failure(live.Error);
            if(live.Value.Stamp!=expected.Stamp||live.Value.Status!=expected.Status)
                return No(CoreErrorCode.StaleRevision,"存档已经改变。");
            if(command==SaveCommand.Continue&&!live.Value.CanContinue)return No(CoreErrorCode.SourceUnavailable,"该存档无法继续。");
            try
            {
                if(expected.Kind==AdventureSaveKind.World&&worlds.RequestSave!=null)return worlds.RequestSave(expected,command);
                if(expected.Kind==AdventureSaveKind.Adventure&&service.native!=null)
                    return service.native.RequestSave(NativeId(access.Provider.Value,expected.LocalId),expected,command);
                return No(CoreErrorCode.ScopeClosed,"玩法入口已关闭。");
            }
            catch(Exception e){return Failed<Unit>(e);}
        }
    }
}
