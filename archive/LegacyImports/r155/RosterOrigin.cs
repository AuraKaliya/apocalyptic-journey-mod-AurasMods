using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal string? RosterStorageRoot;
    private sealed class RosterOrigin
    {
        internal string Profile="",Account="",Path="",Archive="";
        internal byte[] Bytes=Array.Empty<byte>();
        internal RosterOrigin[] Aliases=Array.Empty<RosterOrigin>();
    }
    private static byte[]? ReadRosterBytes(string path,int limit)
    {
        try
        {
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length<=0||input.Length>limit)throw new InvalidDataException("旧收藏文件为空或超过支持大小 "+Path.GetFileName(path));
            using var buffer=new MemoryStream((int)input.Length);input.CopyTo(buffer);return buffer.ToArray();
        }
        catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
    }
    private static bool OriginalNumericId(string id)=>ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out var number)&&
        number.ToString(CultureInfo.InvariantCulture)==id;
    private static byte[] OpenClaim(string path,string identity,string person,byte[] envelope)
    {
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(envelope),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        if((int?)doc["schema"]!=1||(string?)doc["account"]!=identity||(string?)doc["profile"]!=person)
            throw new InvalidDataException("原收藏已绑定其他玩家，或领取凭据无法解析 "+Path.GetFileName(path));
        byte[] bytes=Convert.FromBase64String((string)doc["original"]!);
        if(AtomicFileStore.Digest(bytes)!=(string?)doc["digest"])throw new InvalidDataException("旧收藏留存原件的摘要不一致。");
        return bytes;
    }
    private RosterOrigin? FindRosterOrigin(RosterSource entry,string modRoot,string person,string nativeAccount)
    {
        if(!OriginalNumericId(person))throw new InvalidDataException("非原生数字玩家身份无法自动认领旧精灵档。");
        var local=PlayerManager.Instance;
        string? account=local!=null&&local.isLocalPlayer?local.PlayerId:nativeAccount;
        // GameRuntimeData.Init generates an unsigned decimal ID. The original also wrote under the local Steam/network ID.
        var candidates=new[]{person,account}.Where(v=>v!=null&&OriginalNumericId(v)).Distinct(StringComparer.Ordinal);
        var game=Directory.GetParent(modRoot)?.Parent??throw new InvalidDataException("找不到原游戏安装目录。");
        var found=new List<RosterOrigin>();
        foreach(string? key in candidates)
        {
            string identity=key!;
            var r=entry.Declaration;
            string path=AtomicFileStore.Resolve(game.FullName,"ModsData/AuraShared/Data/Owners/"+entry.Owner.Provider.Value+"/"+r.LegacyDirectory+"/"+identity+".json");
            string archive=AtomicFileStore.Resolve(RosterStorageRoot??throw new InvalidDataException("个人档存储未绑定。"),
                "Companions/RosterOrigins/"+Hash(entry.Owner.Provider.Value,r.LegacyDirectory,identity)+".json");
            byte[]? claim=ReadRosterBytes(archive,96*1024*1024);
            byte[]? bytes=claim!=null?OpenClaim(archive,identity,person,claim):ReadRosterBytes(path,64*1024*1024);
            if(bytes!=null)found.Add(new RosterOrigin{Account=identity,Profile=person,Path=path,Archive=archive,Bytes=bytes});
        }
        if(found.Count>1&&found.Select(x=>AtomicFileStore.Digest(x.Bytes)).Distinct(StringComparer.Ordinal).Count()!=1)
            throw new InvalidDataException("本机运行身份和联机身份各有不同旧收藏，须核对原件。");
        var first=found.FirstOrDefault();if(first!=null)first.Aliases=found.Skip(1).ToArray();return first;
    }

    // Claim before committing the personal file. A crash leaves the same player and exact bytes eligible to resume.
    private static void SealRosterOrigin(RosterOrigin original)
    {
        string path=original.Archive;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var lease=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        byte[]? previous=ReadRosterBytes(path,96*1024*1024);
        string digest=AtomicFileStore.Digest(original.Bytes);
        if(previous!=null)
        {
            if(AtomicFileStore.Digest(OpenClaim(path,original.Account,original.Profile,previous))!=digest)
                throw new InvalidDataException("旧收藏已经用另一发行原件登记。");
            return;
        }
        byte[]? live=ReadRosterBytes(original.Path,64*1024*1024);
        if(live==null||AtomicFileStore.Digest(live)!=digest)throw new InvalidDataException("旧收藏在迁入前发生变化。");
        var claim=new JObject{["schema"]=1,["account"]=original.Account,["profile"]=original.Profile,["digest"]=digest,["original"]=Convert.ToBase64String(original.Bytes)};
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(claim.ToString(Formatting.None)));
    }
}
