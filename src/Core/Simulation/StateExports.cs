using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Simulation;
using Aura.Core.Records;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Simulation;

internal sealed partial class SimulationService
{
    private sealed partial class Api
    {
        private Result<string> WriteState(string kind,JObject state)
        {
            var now=DateTime.UtcNow;
            var envelope=new JObject {["format"]="Aura.State",["version"]=1,["kind"]=kind,
                ["utc"]=now.ToString("O",CultureInfo.InvariantCulture),["game"]=typeof(RoleTable).Assembly.GetName().Version?.ToString(),
                ["core"]=typeof(SimulationService).Assembly.GetName().Version?.ToString(),["state"]=state};
            byte[] data=AtomicFileStore.Utf8(envelope.ToString(Formatting.Indented));
            if(data.Length>MaxSampleBytes)return Result<string>.Failure(CoreErrorCode.InvalidInput,"导出内容超过单份样本容量。");
            string folder=AtomicFileStore.Resolve(service.exportRoot!,AtomicFileStore.Key(access.LocalPlayer.Id).Substring(0,16));
            string file=kind+"-"+now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".json";
            string path=AtomicFileStore.Resolve(folder,file);
            if(File.Exists(path))return Result<string>.Failure(CoreErrorCode.Conflict,"同名文件已存在，请重新导出。");
            AtomicFileStore.Write(path,data);
            return Result<string>.Success(path);
        }
        public Result<string> ExportBattleState(BattleSnapshot snapshot)=>WithSamples(()=>
            Owns(snapshot)?WriteState("Battle",RecordedSimulation.Save(snapshot)):
                Result<string>.Failure(CoreErrorCode.NotAuthorized,"只能导出本人的有效战斗快照。"),true);

        public Result<string> ExportAdventureState(ScopeRef adventure)=>WithSamples(()=>
        {
            if(adventure.Kind!=ScopeKind.Adventure||!service.scopes.IsLive(adventure))
                return Result<string>.Failure(CoreErrorCode.ScopeClosed,"当前冒险已结束。");
            var role=RoleTable.Instance;
            var map=MapManager.Instance;
            if(role==null||!role.IsStarted||role.Id!=access.LocalPlayer.Id||map?.ModeMapManager==null||
                FightManager.Instance?.IsFake==true||FightUI.IsReset)
                return Result<string>.Failure(CoreErrorCode.SourceUnavailable,"请回到本人的冒险地图再导出。");
            // Explicit gameplay fields only. Never serialize a full save, other players or session data.
            JObject Asset(DataConfig item)=>new JObject{["definition"]=item.data["Id"],["instance"]=item.InstanceID,["parameters"]=JObject.FromObject(item.Vars)};
            JArray Items(IEnumerable<DataConfig> source)=>new JArray(source.Where(x=>x!=null).Select(Asset));
            var state=new JObject{
                ["level"]=map.Level,["mode"]=map.ModeMapManager.GetType().Name,["career"]=role.Career==null?null:Asset(role.Career),
                ["health"]=role.San,["maxHealth"]=role.MaxSan,["gold"]=(int)role.Money,["attributes"]=JObject.FromObject(role.VarsMap),
                ["deck"]=Items(role.cardList),["reserve"]=Items(role.UnCardList),["relics"]=Items(role.relicList),
                ["storedRelics"]=Items(role.WithoutArmedRelicList),["blessings"]=Items(role.blessingConfigs),
                ["enchantments"]=new JObject(role.enchasedDict.Where(pair=>pair.Value!=null).Select(pair=>new JProperty(pair.Key,Asset(pair.Value))))
            };
            if(!service.scopes.IsLive(adventure)||!ReferenceEquals(role,RoleTable.Instance)||role.Id!=access.LocalPlayer.Id)
                return Result<string>.Failure(CoreErrorCode.ScopeClosed,"导出时玩家或冒险已切换。");
            return WriteState("Adventure",state);
        },true);
    }
}
