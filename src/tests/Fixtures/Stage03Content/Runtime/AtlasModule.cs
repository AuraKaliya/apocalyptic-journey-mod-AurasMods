#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Stage03Reference
{
    public sealed class AtlasModule : ICoreModule
    {
        private string? evidenceKey;
        public Result<Unit> Activate(ICoreSession session)
        {
            var resources=session.GetService<IResourceApi>();
            var content=session.GetService<IContentApi>();
            if (!resources.IsSuccess) return Result<Unit>.Failure(resources.Error);
            if (!content.IsSuccess) return Result<Unit>.Failure(content.Error);
            var release=new Version(1,0,0);
            var skin=new ResourceDescriptor("SampleSkin",ResourceKind.Skin,release,"Resources/Atlas/Skin.png",Digest("atlas.skin"),
                ResourceSyncPolicy.SyncFromHost);
            var tone=new ResourceDescriptor("SampleTone",ResourceKind.Audio,release,"Resources/Atlas/Tone.wav",Digest("atlas.tone"),
                ResourceSyncPolicy.SyncFromAllMembers);
            var result=resources.Value.RegisterResource(skin);
            if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
            result=resources.Value.RegisterResource(tone);
            if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
            var ownSkin=new PublishedResourceRef(new ResourceId(session.Provider,"SampleSkin"),release,skin.Sha256);
            var fields=new Dictionary<string,string> { ["Name_en"]="Atlas brush",["Description_en"]="Ink from " + session.Provider.Value + "." };
            var definition=new ContentDefinition("Brush",ContentKind.Card,fields,new NativeTableRow("Atlas","Brush"),new[]{ownSkin});
            result=content.Value.RegisterContent(definition);
            if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
            evidenceKey="Aura.Stage03." + session.Provider.Value + ".Session";
            AppDomain.CurrentDomain.SetData(evidenceKey,session);
            return Result<Unit>.Success(Unit.Value);
        }
        public void Deactivate(ModuleStopReason reason)
        { if (evidenceKey != null) AppDomain.CurrentDomain.SetData(evidenceKey,null); }
        private static string Digest(string name)
        {
            using var input=typeof(AtlasModule).Assembly.GetManifestResourceStream(name)!;
            using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
    }
}
