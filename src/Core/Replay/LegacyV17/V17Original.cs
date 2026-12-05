using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;

namespace Aura.Core.Replay.LegacyV17;

internal static class V17Original
{
    internal static ReplayDocumentHeaderCoreV17 CheckHeader(ReplayDocumentEnvelopeV17 e,string recordId,string expected)
    {
        var h=e?.Document?.Header;
        if(h==null||string.IsNullOrWhiteSpace(h.RecordId)||string.IsNullOrWhiteSpace(h.BattleSessionId)||h.RecordId!=recordId||
            h.DocumentVersion!=17||h.PackageVersion!=17||h.MinimumReadableDocumentVersion!=17||
            h.TimebaseTicksPerSecond!=ReplayProtocolV17.TimebaseTicksPerSecond||h.PerspectiveKind!="Player"||string.IsNullOrWhiteSpace(h.PerspectivePlayerId)||
            h.PresentationAbi!=ReplayProtocolV17.PresentationAbi||!V17Package.Digest(h.TruthRoot)||!V17Package.Digest(h.PresentationRoot)||
            new[]{h.RecordId,h.AdventureId,h.BattleSessionId,h.PerspectivePlayerId,h.LevelId,h.BattleTitle,h.GameBuildProvenance,
                h.StartedUtc,h.EndedUtc,h.Result,h.RecorderBuild}.Any(value=>(value?.Length??0)>ReplayLimitsV17.MaximumTextLength)||
            !V17Package.Digest(expected)||!Same(expected,e!.DeclaredDocumentRoot)||!Same(expected,ReplayCanonicalJsonV17.DocumentRoot(h)))
            throw new InvalidDataException("旧文档的格式、原视角或文档头摘要无效。");
        return h;
    }
    internal static string Title(ReplayDocumentHeaderCoreV17 h)=>!string.IsNullOrWhiteSpace(h.BattleTitle)?h.BattleTitle:
        !string.IsNullOrWhiteSpace(h.LevelId)?h.LevelId:h.BattleSessionId;
    internal static void RequireOwner(ReplayDocumentEnvelopeV17 e,string player,string root)
    {
        if(e.Document.Header.PerspectivePlayerId!=player)throw new UnauthorizedAccessException("该旧回放属于另一个固定视角。");
        if(!Same(root,e.DeclaredDocumentRoot))throw new InvalidDataException("旧回放已换成另一份已发布原件，请重新选择。");
    }
    internal static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal static void ReadAssets(ReplayDocumentV17 doc,Func<ReplayAssetV17,byte[]> load)
    {
        if(doc.Assets==null||doc.Assets.Count>ReplayLimitsV17.MaximumAssets)throw new InvalidDataException("原回放附件数量超限。");
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;
        foreach(var asset in doc.Assets)
        {
            V17ReadCancellation.Check();
            if(asset==null||ReplayAssetContractV17.Validate(asset,false).Length!=0||!known.Add(asset.Sha256)||
                checked(total+=asset.ByteLength)>ReplayLimitsV17.MaximumAssetBytes)throw new InvalidDataException("原回放的附件大小、身份或格式无效。");
        }
        foreach(var asset in doc.Assets)
        {
            V17ReadCancellation.Check();
            asset.Payload=load(asset);
            string problem=ReplayAssetContractV17.Validate(asset,true);
            if(problem.Length!=0)throw new InvalidDataException("原回放附件不可用 "+asset.Sha256+" "+problem);
        }
    }
    internal static ReplayDocumentV17 Verify(ReplayDocumentEnvelopeV17 e)
    {
        var result=ReplayDocumentValidatorV17.Validate(e);
        if(!result.IsValid)throw new InvalidDataException("V17 原文档未通过校验 "+result.Message);
        return e.Document;
    }
}
