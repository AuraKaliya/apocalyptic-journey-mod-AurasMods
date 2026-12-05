using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aura.Core.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed class WalletNativeFile
    {
        internal readonly JObject Data;
        internal readonly string Fingerprint;
        internal readonly string Plaintext;
        internal WalletNativeFile(JObject data,string fingerprint,string plaintext){Data=data;Fingerprint=fingerprint;Plaintext=plaintext;}
    }
    internal static class WalletNative
    {
        internal static bool Digest(string? value)=>value!=null&&value.Length==64&&System.Linq.Enumerable.All(value,Uri.IsHexDigit);
        internal static string SaveId(SaveInfo save)=>WalletOrder.Hash(new[]{save.Name,save.CreatedTime});
        internal static SaveInfo? CurrentSave()=>Mirror.NetworkServer.active?GameSaveManager.GetNowSave():null;
        internal static WalletNativeFile ReadAdventure(SaveInfo save)
        {
            if(save==null||string.IsNullOrWhiteSpace(save.CreatedTime)||!Name(save.Name))throw new InvalidDataException("Original adventure identity is unavailable.");
            var result=ReadFile(AtomicFileStore.Resolve(SaveInfo.SavePath,save.Name+".sav"));
            if((string?)result.Data["Name"]!=save.Name||(string?)result.Data["CreatedTime"]!=save.CreatedTime)throw new InvalidDataException("Native adventure file has another identity.");
            if(!ValidRoleRows(result.Data["roleTable"]))throw new InvalidDataException("The native adventure lacks the original role and card collections.");
            var loaded=SaveInfo.Load(save.Name);
            if(loaded==null||loaded.Name!=save.Name||loaded.CreatedTime!=save.CreatedTime||!ModeChoiceUI.CheckSave(loaded)||
                AtomicFileStore.Fingerprint(AtomicFileStore.Resolve(SaveInfo.SavePath,save.Name+".sav"))!=result.Fingerprint)
                throw new InvalidDataException("The original adventure failed the game's native save validation or changed during verification.");
            return result;
        }
        private static bool ValidRoleRows(JToken? table)
        {
            if(table is not JObject rows||rows.Count==0)return false;
            foreach(var item in rows.Properties())
                if(item.Value is not JObject role||(string?)role["Id"]!=item.Name||role["cardList"] is not JArray||role["UnCardList"] is not JArray)return false;
            return true;
        }
        private static bool Name(string? value)=>!string.IsNullOrWhiteSpace(value)&&Path.GetFileName(value)==value;
        internal static WalletNativeFile ReadProfile(GameRuntimeData current)
        {
            if(current==null||string.IsNullOrWhiteSpace(current.PlayerId))throw new InvalidDataException("The original local game profile is unavailable.");
            var result=ReadFile(AtomicFileStore.Resolve(Globals.SavePath,"SaveData.sav"));
            if((string?)result.Data["PlayerId"]!=current.PlayerId)throw new InvalidDataException("The loaded profile and its saved identity differ.");
            if(result.Data["md5"]?.Type!=JTokenType.String)throw new InvalidDataException("The native personal profile has no integrity seal.");
            string stored=(string)result.Data["md5"]!;
            // GameRuntimeData.SaveDataCheck hashes its original serialization after replacing just md5 with Invalid.
            // Preserve every native float, string and line ending, without invoking setters on another GameRuntimeData instance.
            var marker=new Regex("(\"md5\"\\s*:\\s*)\""+Regex.Escape(stored)+"\"",RegexOptions.CultureInvariant);
            if(marker.Matches(result.Plaintext).Count!=1||GameRuntimeData.Md5(marker.Replace(result.Plaintext,"$1\"Invalid\"",1))!=stored)
                throw new InvalidDataException("The original personal profile failed its native integrity seal.");
            return result;
        }
        private static WalletNativeFile ReadFile(string path)
        {
            byte[] bytes=File.ReadAllBytes(path);string content;
            if(GameRuntimeData.isEncrypted)
            {
                using var aes=Aes.Create();aes.Key=Encoding.UTF8.GetBytes(GameRuntimeData.key);aes.IV=Encoding.UTF8.GetBytes(GameRuntimeData.iv);
                using var stream=new MemoryStream(bytes);using var crypt=new CryptoStream(stream,aes.CreateDecryptor(),CryptoStreamMode.Read);using var reader=new StreamReader(crypt);
                content=reader.ReadToEnd();
            }
            else content=AtomicFileStore.ReadUtf8(bytes);
            using var input=new JsonTextReader(new StringReader(content)){DateParseHandling=DateParseHandling.None};
            return new WalletNativeFile(JObject.Load(input,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}),AtomicFileStore.Digest(bytes),content);
        }
        internal static RoleTable? HostRole(string actor)
        {
            if(RoleTable.Instance?.Id==actor)return RoleTable.Instance;
            return GameServer.Instance?.RoleTables!=null&&GameServer.Instance.RoleTables.TryGetValue(actor,out var role)&&role?.Id==actor?role:null;
        }
        internal static int MoneyAfter(int before,int requestedGain,int multiplier)
        {
            if(before<0||(long)before+requestedGain<0)throw new InvalidDataException("The native wallet cannot accept this signed change.");
            if(requestedGain<0)return before+requestedGain;
            long requested=Math.Min(int.MaxValue,(long)before+requestedGain);
            return (int)Math.Max(0,Math.Min(2147483646L,before+(requested-before)*multiplier/100));
        }
        internal static string RoleStamp(WalletOrder order,int primary)=>"gold/"+order.Terms()+"/"+primary.ToString(CultureInfo.InvariantCulture);
        internal static string RoleReservation(WalletOrder order)=>"role-reserved/"+order.Terms();
        internal static string TruthReservation(WalletOrder order)=>"truth-reserved/"+order.Terms()+"/"+order.GoldSeal;
        internal static bool TryGold(string? stamp,WalletOrder order,out int primary)
        {
            primary=0;var parts=stamp?.Split('/');
            return parts?.Length==3&&int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out primary)&&primary>=0&&primary<=2147483646&&stamp==RoleStamp(order,primary);
        }
        internal static string TruthStamp(WalletOrder order,int before,int after)=>WalletOrder.Hash(new[]{"truth",order.Terms(),order.GoldSeal,order.Profile,
            before.ToString(CultureInfo.InvariantCulture),after.ToString(CultureInfo.InvariantCulture)});
        internal static string? Marker(JToken? obj,string field)
        {
            if(obj is not JObject map)throw new InvalidDataException("Missing original native wallet marker map.");
            if(!map.TryGetValue(field,StringComparison.Ordinal,out var value))return null;
            return value.Type==JTokenType.String?(string?)value:throw new InvalidDataException("Malformed native wallet marker.");
        }
        internal static string? RoleMarker(WalletNativeFile disk,WalletOrder order)
        {
            var role=disk.Data["roleTable"]?[order.Actor];
            if(role==null||(string?)role["Id"]!=order.Actor)throw new InvalidDataException("The saved adventure does not contain the original actor.");
            return Marker(role["SpecialVarMap"],order.Field);
        }
        internal static string? WorldMarker(WalletNativeFile disk,WalletOrder order)=>Marker(disk.Data["GameVars"],order.Field);
        internal static void WriteAdventure(SaveInfo save)=>NativeAdventureSave.Write(save);
        internal static int ProfileTruth(WalletNativeFile disk)
        {
            JToken? value=disk.Data.GetValue("truth",StringComparison.Ordinal)??disk.Data.GetValue("Truth",StringComparison.Ordinal);
            if(value?.Type!=JTokenType.Integer)throw new InvalidDataException("Missing saved truth wallet.");
            return checked((int)value);
        }
    }
}
