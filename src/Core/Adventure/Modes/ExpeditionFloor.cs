using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Witch;

namespace Aura.Core.Adventure.Modes
{
    // Only the published IDs, destination, map row and cursor belong to a floor. No RoleTable or profile enters this record.
    internal sealed class ExpeditionSlot
    {
        public Dictionary<string,string> Data=new Dictionary<string,string>(StringComparer.Ordinal);
        public int Cursor;
        [Newtonsoft.Json.JsonIgnore] internal string Map=>Data["Id"];
        [Newtonsoft.Json.JsonIgnore] internal string Destination=>Data["NodeId"];
        internal bool Valid()=>Cursor>=0&&Data!=null&&new[]{"Id","NodeId","Type","Note"}.All(Data.ContainsKey)&&
            Data["Id"].Length>0&&Data["NodeId"].Length>0&&(Data["Type"]=="Build"||Data["Type"]=="Fight");
    }
    internal sealed class ExpeditionFloor
    {
        public int Schema=1,Floor;
        public int Pressure=1,Evolution;
        public bool PressureSeeded;
        public ExpeditionEncounter? Visited;
        public string Save="",Mode="",Run="";
        public long Rules;
        public ExpeditionSlot Start=null!,Boss=null!,Rest=null!;
        public ExpeditionSlot[] Offers=Array.Empty<ExpeditionSlot>();
        internal bool Valid(string mode,string save)=>Schema==1&&Save==save&&Mode==mode&&!string.IsNullOrWhiteSpace(Run)&&
            Floor>0&&Rules>0&&Pressure>0&&Evolution>=0&&(Visited==null||Visited.Valid(Run,Floor))&&Start?.Valid()==true&&Start.Data["Type"]=="Fight"&&Boss?.Valid()==true&&Boss.Data["Type"]=="Fight"&&
            Rest?.Valid()==true&&Rest.Data["Type"]=="Build"&&Offers?.Length==8&&Offers.All(x=>x?.Valid()==true);

        internal static ExpeditionFloor Create(ModePlan plan,string save,string run,int floor,string seed)
        {
            var rules=plan.Expedition!;
            var tables=Singleton<GameConfigManager>.Instance;
            var maps=tables?.GetTable(DataType.Map)?.Getlines()??throw new InvalidOperationException("当前原生地图表未就绪。");
            var unlock=Singleton<GameRuntimeData>.Instance??throw new InvalidOperationException("当前玩家解锁清单未就绪。");
            var levels=tables!.GetTable(DataType.Level);
            string Field(Dictionary<string,string> row,string key)=>row.TryGetValue(key,out var value)?value:"";
            bool IsBoss(Dictionary<string,string> row)
            {
                if(Field(row,"Type")!="Fight")return false;
                string note=Field(row,"Note");if(note=="首领")return true;
                var level=levels?.GetOneById(Field(row,"NodeId"));if(level==null)return false;
                var marker=Field(level,"Note");return marker.IndexOf("boss",StringComparison.OrdinalIgnoreCase)>=0||marker.Contains("首领");
            }
            bool IsRest(Dictionary<string,string> row)=>Field(row,"Type")=="Build"&&(Field(row,"Id")=="28"||Field(row,"Note").Contains("休息")||
                Field(row,"NodeId").IndexOf("Breaks",StringComparison.OrdinalIgnoreCase)>=0);
            bool IsKind(Dictionary<string,string> row,string kind)=>kind switch
            {
                "Rest"=>IsRest(row),"Building"=>Field(row,"Type")=="Build"&&!IsRest(row),"Boss"=>IsBoss(row),
                "Elite"=>Field(row,"Type")=="Fight"&&!IsBoss(row)&&Field(row,"Note")=="精英",
                _=>Field(row,"Type")=="Fight"&&!IsBoss(row)&&(Field(row,"Note")=="普通"||Field(row,"Note")=="")
            };
            var usable=maps.Where(row=>row!=null&&Field(row,"Id").Length>0&&Field(row,"NodeId").Length>0&&
                !Field(row,"Id").StartsWith("*",StringComparison.Ordinal)&&!Field(row,"NodeId").StartsWith("*",StringComparison.Ordinal)&&
                Field(row,"Rarity")!="7"&&!unlock.IsLocked(row["Id"])&&
                (Field(row,"Type")=="Build"||Field(row,"Type")=="Fight"&&levels?.GetOneById(row["NodeId"])!=null)).
                OrderBy(row=>row["Id"],StringComparer.Ordinal).ThenBy(row=>row["NodeId"],StringComparer.Ordinal).ToArray();
            int salt=0;
            int Next()=>int.Parse(AtomicFileStore.Key(seed+"\n"+run+"\n"+floor.ToString(CultureInfo.InvariantCulture)+"\n"+(++salt).ToString(CultureInfo.InvariantCulture)).Substring(0,7),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            ExpeditionSlot Draw(string kind)
            {
                var all=usable.Where(row=>IsKind(row,kind)).ToArray();
                if(all.Length==0)throw new InvalidOperationException("当前已启用地图没有可进入的节点类别 "+kind+"。");
                var pool=all.Where(row=>!int.TryParse(Field(row,"Level"),out int tier)||tier<=Math.Min(4,(floor-1)/3)).ToArray();
                if(pool.Length==0)pool=all;
                var wanted=floor<rules.LateBossFloor?rules.EarlyBossEnemies:rules.LateBossEnemies;
                if(kind=="Boss"&&floor<rules.EndlessFloor&&wanted.Count!=0)
                {
                    var specialised=pool.Where(row=>levels?.GetOneById(row["NodeId"]) is var level&&level!=null&&
                        Field(level,"EnemyIds").Split(',').Any(id=>wanted.Contains(id.Trim(),StringComparer.OrdinalIgnoreCase))).ToArray();
                    if(specialised.Length>0)pool=specialised;
                }
                var picked=pool[kind=="Building"?(floor-1)%pool.Length:Next()%pool.Length];
                return new ExpeditionSlot{Data=new Dictionary<string,string>(picked,StringComparer.Ordinal),Cursor=Next()};
            }
            var kinds=new List<string>{"Rest","Building"};
            int elites=floor>=rules.EndlessFloor?2:floor>=rules.FirstEliteFloor?1:0;
            for(int i=0;i<elites;i++)kinds.Add("Elite");
            while(kinds.Count<8)kinds.Add("Monster");
            for(int i=kinds.Count-1;i>0;i--){int j=Next()%(i+1);(kinds[i],kinds[j])=(kinds[j],kinds[i]);}
            return new ExpeditionFloor{Save=save,Mode=plan.ModeId,Run=run,Rules=plan.Revision.Value,Floor=floor,
                Start=Draw("Monster"),Boss=Draw("Boss"),Rest=Draw("Rest"),Offers=kinds.Select(Draw).ToArray()};
        }
    }
}
