#nullable enable
using System.Collections.Generic;

namespace Aura.Core
{
    // The host hides rows in Getlines after loading mods. Direct lookups and its prototype
    // cache deliberately keep them. Check the same entitlement before handing out either.
    internal static class HostContentAccess
    {
        // Native CSV references can use a star inside an ID, e.g. careercard_*27.
        internal static string SkillId(string? reference)=>(reference??"").Trim().Replace("*","");

        internal static bool Allows(DlcContent? dlc,string id,IReadOnlyDictionary<string,string>? row=null)
        {
            if(dlc==null||string.IsNullOrWhiteSpace(id)||dlc.IsBlocked(id))return false;
            if(row==null)return true;
            if(row.TryGetValue("Id",out var actual)&&actual!=id&&dlc.IsBlocked(actual))return false;
            if(row.TryGetValue("PackBelong",out var pack)&&dlc.IsBlocked(pack))return false;
            return !(row.TryGetValue("Skill1",out var first)&&dlc.IsBlocked(first)||
                     row.TryGetValue("Skill2",out var second)&&dlc.IsBlocked(second));
        }

        internal static Dictionary<string,string>? AllowedRow(this GameConfigManager? game,DataType type,string id)
        {
            if(game==null||string.IsNullOrWhiteSpace(id))return null;
            var row=game.GetOne(type,id);
            return row!=null&&Allows(game.Dlc,id,row)?row:null;
        }

        internal static List<Dictionary<string,string>> AllowedRows(this GameConfigManager game,DataType type)
        {
            var rows=game.GetTable(type).Getlines();
            var dlc=game.Dlc;
            rows.RemoveAll(row=>!row.TryGetValue("Id",out var id)||!Allows(dlc,id,row));
            return rows;
        }
    }
}
