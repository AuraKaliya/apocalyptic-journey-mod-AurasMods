using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Operations;
using Aura.Core.Inventory;
using Data.Save;
using Network.Command;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Adventure.SharedInventory
{
    internal interface ISharedFoodHost
    {
        string Player { get; }
        string HostSave { get; }
        int RestWindow { get; }
        IReadOnlyList<StockItem> ReadStock();
        Result<Unit> Remove(StockItem item,string recipient);
        MealVitals ReadVitals();
        string? ReadMark(string key);
        void Apply(StockItem item,string receiver);
        void Mark(string key,string receipt);
    }
    internal interface INativeMealCheckpoint
    {
        Result<Unit> Checkpoint(string key,MealProof proof);
    }
    internal sealed class NativeSharedFood:ISharedFoodHost,INativeMealCheckpoint
    {
        public string Player=>RoleTable.Instance?.Id??"";
        public string HostSave
        {
            get
            {
                if(MapManager.Instance?.ModeMapManager==null)return "";
                var save=GameSaveManager.GetNowSave();return save==null||string.IsNullOrEmpty(save.Name)||string.IsNullOrEmpty(save.CreatedTime)?"":InventoryJournal.Key(save.Name,save.CreatedTime);
            }
        }
        public int RestWindow
        {
            get {var rest=GameApp.Instance?.breakObj;return rest!=null&&rest.activeInHierarchy?rest.GetInstanceID():0;}
        }
        public IReadOnlyList<StockItem> ReadStock()
        {
            if(PlayerManager.Instance==null)return Array.Empty<StockItem>();
            return PlayerManager.Instance.ShareFood.Where(f=>f!=null&&f.data!=null&&!string.IsNullOrWhiteSpace(f.InstanceID)).Select(f=>{
                var data=f.data;if(!data.TryGetValue("Id",out var id)||!data.TryGetValue("Hp",out var hp)||!int.TryParse(hp,out var amount)||
                    !data.TryGetValue("HPPercent",out var max)||!int.TryParse(max,out var maximum))throw new FormatException("Unrecognised shared food "+f.InstanceID);
                string label=data.Localize("Name");if(string.IsNullOrWhiteSpace(label))label=data.TryGetValue("Name",out var original)&&!string.IsNullOrWhiteSpace(original)?original:id;
                return new StockItem{Id=f.InstanceID,Definition=id,Name=label,Hp=amount,Max=maximum};
            }).ToArray();
        }
        public Result<Unit> Remove(StockItem item,string recipient)
        {
            var table=PlayerManager.Instance?.ShareFood;
            if(table==null||!Mirror.NetworkServer.active||GameServer.Instance?.LobbyInfo?.AddedPlayers==null||
                !GameServer.Instance.LobbyInfo.AddedPlayers.Any(m=>m.Id==recipient&&m.Connection?.identity!=null))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The native host or meal recipient left the room.");
            var config=table.SingleOrDefault(f=>f!=null&&f.InstanceID==item.Id);
            if(config==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"食物已被取用。");
            var cmd=new RpcEatFood(config,recipient);cmd.CmdExecute();
            if(cmd.isEat||GameServer.Instance.LobbyInfo.AddedPlayers.Any(m=>m.Connection?.identity?.GetComponent<PlayerManager>()?.ShareFood.Any(f=>f.InstanceID==item.Id)==true))
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"Native shared food removal is not confirmed for all members.");
            return Result<Unit>.Success(Unit.Value);
        }
        public MealVitals ReadVitals()=>new MealVitals(RoleTable.Instance.San,RoleTable.Instance.MaxSan,RoleTable.Instance.isDead);
        public string? ReadMark(string key)=>RoleTable.Instance.SpecialVarMap.TryGetValue(key,out var mark)?mark:null;
        public void Mark(string key,string receipt)=>RoleTable.Instance.SpecialVarMap[key]=receipt;
        public Result<Unit> Checkpoint(string key,MealProof proof)
        {
            var save=GameSaveManager.GetNowSave();
            if(!Mirror.NetworkServer.active||save?.roleTable==null||GameServer.Instance?.RoleTables==null||
                !GameServer.Instance.RoleTables.TryGetValue(proof.Player,out var serverRole)||serverRole.Id!=proof.Player||proof.After==null)
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"The beneficiary's authoritative save is unavailable.");
            var role=RoleTable.Instance?.Id==proof.Player?RoleTable.Instance:serverRole;string mark=SharedLedger.Json(proof);
            if(role.SpecialVarMap.TryGetValue(key,out var original)&&original!=mark)return Result<Unit>.Failure(CoreErrorCode.Conflict,"Another native receipt is recorded under this meal identity.");
            if(original==null&&(role.San!=proof.After.Health||role.MaxSan!=proof.After.Maximum||role.isDead!=proof.After.Dead))
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"The host's native beneficiary state has not confirmed the acknowledged meal.");
            // The game's normal property RPC synchronizes San and MaxSan. Save the same role object,
            // with this receipt attached, without applying the health setters a second time.
            role.SpecialVarMap[key]=mark;GameSaveManager.UpdateRoles(role);save.Save();return Result<Unit>.Success(Unit.Value);
        }
        public void Apply(StockItem item,string receiver)
        {
            if(RoleTable.Instance?.Id!=receiver||PlayerManager.Instance?.PlayerId!=receiver)throw new InvalidOperationException("Local role does not own this meal.");
            // These are the exact two fields consumed by the 25641160 RpcExecute. Never rewrite the global food table.
            var config=new DataConfig();config.data=new Dictionary<string,string>{{"Id",item.Definition},{"Hp",item.Hp.ToString(System.Globalization.CultureInfo.InvariantCulture)},
                {"HPPercent",item.Max.ToString(System.Globalization.CultureInfo.InvariantCulture)}};config.Vars["InstanceID"]=item.Id;
            new RpcEatFood(config,receiver).RpcExecute();
        }
    }
}
