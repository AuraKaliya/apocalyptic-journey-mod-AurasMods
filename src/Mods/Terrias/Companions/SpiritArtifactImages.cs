using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal sealed partial class SpiritArtifactWishes
{
    private static Result<IReadOnlyList<PublishedResourceRef>> RegisterImages(IResourceApi assets,ProviderId provider,Version version)
    {
        var ids=new List<PublishedResourceRef>();
        foreach(var (name,path,hash) in new[]{
            ("Artifact.gladiators-finale.flower","Resources/Companions/Art/gladiators-finale.flower.png","2f5085505a7f774f5f443ec9b88edc3c31aa3c94ba2ec398e8daaa6d6f479ce5"),
            ("Artifact.gladiators-finale.plume","Resources/Companions/Art/gladiators-finale.plume.png","e507d7d23d3a9130ba9ec84e2dfcd6308a2a474fc52a1821ee65e335f5ad0b7b"),
            ("Artifact.gladiators-finale.sands","Resources/Companions/Art/gladiators-finale.sands.png","e6264ce4d42bead9110b3cbe6f57304084195001a2c84c98b18eaede8a1ff116"),
            ("Artifact.gladiators-finale.goblet","Resources/Companions/Art/gladiators-finale.goblet.png","58bc05e7af993ec0d132d21826260129ee1a1b21900648d43f372a07255de0ad"),
            ("Artifact.gladiators-finale.circlet","Resources/Companions/Art/gladiators-finale.circlet.png","e341163f0589d11d59293f358f5fffde68afdd5c797b1d544803a0bede796fa2"),
            ("Artifact.shimenawas-reminiscence.flower","Resources/Companions/Art/shimenawas-reminiscence.flower.png","cc6f6f52a886125b6228889c330f5318c8fe450cd4f3b7020fdebffc2eef7caa"),
            ("Artifact.shimenawas-reminiscence.plume","Resources/Companions/Art/shimenawas-reminiscence.plume.png","ee7f1d309c70dd3d3e677b8a7aff782adbce300073bf42f9cc327e9406e318c5"),
            ("Artifact.shimenawas-reminiscence.sands","Resources/Companions/Art/shimenawas-reminiscence.sands.png","eae3a812c45f38239cd2e137838d143cd3bbe110b889092fcc8f4a631bd71a6f"),
            ("Artifact.shimenawas-reminiscence.goblet","Resources/Companions/Art/shimenawas-reminiscence.goblet.png","01b813b4fd0fff95790b514455fd25657469892d95716c9ce870d30e95f49e22"),
            ("Artifact.shimenawas-reminiscence.circlet","Resources/Companions/Art/shimenawas-reminiscence.circlet.png","441e545dbc5bbd5489aec4118082600db0a05b45cdc0a50b521a3075d551ec45"),
            ("Artifact.golden-troupe.flower","Resources/Companions/Art/golden-troupe.flower.png","de7c5da7bd33a2789403167a593d66b854fac1b2dcc521476a08cbeb39b9c6cd"),
            ("Artifact.golden-troupe.plume","Resources/Companions/Art/golden-troupe.plume.png","a34180602fd007c67ff8534697e0b361852dc74f49ce27051cb8a78ee9782a2a"),
            ("Artifact.golden-troupe.sands","Resources/Companions/Art/golden-troupe.sands.png","34da0720b549e40e9a34872b03bb4933bfbba3c989d8d622def80b49d045ef89"),
            ("Artifact.golden-troupe.goblet","Resources/Companions/Art/golden-troupe.goblet.png","de7dfd66d2beb11041e213d93846ec12a6573af564bb1a52edef3635161de77f"),
            ("Artifact.golden-troupe.circlet","Resources/Companions/Art/golden-troupe.circlet.png","90c003df54573e3720cff8c7e2d69a5f5bc779691b4aad65a09c7b945eecbe8a"),
            ("Artifact.marechaussee-hunter.flower","Resources/Companions/Art/marechaussee-hunter.flower.png","2d6c9f1bbe6c36b8744d00d36b1a00143bc33c1c80720192e6a677bc7f39ef7f"),
            ("Artifact.marechaussee-hunter.plume","Resources/Companions/Art/marechaussee-hunter.plume.png","4074f2ce1ad84e77d7d6d46370558ee58a9c246a4474bae2fd5c1bbc825ec664"),
            ("Artifact.marechaussee-hunter.sands","Resources/Companions/Art/marechaussee-hunter.sands.png","8cb1961dac684c1135728ceff7c37d31e5eac42764df47c191705e5c75290cbc"),
            ("Artifact.marechaussee-hunter.goblet","Resources/Companions/Art/marechaussee-hunter.goblet.png","ad6096b6db97b24a7fd3041a937e780e99441ad795d9e1fd37ee57f42f52904b"),
            ("Artifact.marechaussee-hunter.circlet","Resources/Companions/Art/marechaussee-hunter.circlet.png","2ed0556d1be11444d9185f9f0643f44161e733f4642145e5852fb6e994f16ebc"),
            ("Artifact.emblem-of-severed-fate.flower","Resources/Companions/Art/emblem-of-severed-fate.flower.png","d71cce8078e683ccb05dc9e868ab0cc9cd216fdafb095b2f10dfe49968ff42b7"),
            ("Artifact.emblem-of-severed-fate.plume","Resources/Companions/Art/emblem-of-severed-fate.plume.png","759b7f880de8e6c3c7c29ebbd0a45bb9d390ddcd893c33ad5e3244e460a1bfd8"),
            ("Artifact.emblem-of-severed-fate.sands","Resources/Companions/Art/emblem-of-severed-fate.sands.png","89a676f07c7bf37ce62b4c9577769dc3501217355b4f1798705ec08a3a8eaa68"),
            ("Artifact.emblem-of-severed-fate.goblet","Resources/Companions/Art/emblem-of-severed-fate.goblet.png","0b072df4eb20aa6dc612e65cba62c426d89881f99275ffca9316e224f3ab3eba"),
            ("Artifact.emblem-of-severed-fate.circlet","Resources/Companions/Art/emblem-of-severed-fate.circlet.png","c36cea0de81f9b54c677938aea4e437dbeb2f723a53920fc3a2897c948a877ac"),
            ("Artifact.gilded-dreams.flower","Resources/Companions/Art/gilded-dreams.flower.png","d2acc393d2ee5df086079bcb36d46579de81748bdec5521933efc7132561b2d5"),
            ("Artifact.gilded-dreams.plume","Resources/Companions/Art/gilded-dreams.plume.png","45ab6c71555f3c7628c0b6d09f66f2ab97c7a69ec8e3cbe5c9cd34d036ec4cc9"),
            ("Artifact.gilded-dreams.sands","Resources/Companions/Art/gilded-dreams.sands.png","e04f9324f3757cb7a66f60905f8bb105b886079f6f9e6025a7c78b0f52441cfb"),
            ("Artifact.gilded-dreams.goblet","Resources/Companions/Art/gilded-dreams.goblet.png","5c73765ea1d688e3c647a106230d88fb49f49c174525e52be9001775ec2b2e91"),
            ("Artifact.gilded-dreams.circlet","Resources/Companions/Art/gilded-dreams.circlet.png","1ae6b33eb191c3734ab3d46912831f9980c14d47457c55f7be40e63ded57e280"),
            ("Artifact.ocean-hued-clam.flower","Resources/Companions/Art/ocean-hued-clam.flower.png","01eaf95f62bedff5fcf56a7137ae714583b727292ef917b94bec0abee0ec9cb8"),
            ("Artifact.ocean-hued-clam.plume","Resources/Companions/Art/ocean-hued-clam.plume.png","3b764b31ad54e96b3513fbc66e1018a3367b0691485f04854b850900a013a6b4"),
            ("Artifact.ocean-hued-clam.sands","Resources/Companions/Art/ocean-hued-clam.sands.png","3accd4c19059f5c9411a33a2da9865e1d94370da92e1ac9acdf94f63814ad4b0"),
            ("Artifact.ocean-hued-clam.goblet","Resources/Companions/Art/ocean-hued-clam.goblet.png","fcdefdfbc85f17a29206cbbb309658950af81de6eea31d8ea2cc858dbfaa3593"),
            ("Artifact.ocean-hued-clam.circlet","Resources/Companions/Art/ocean-hued-clam.circlet.png","65f893dfe7a37a68976d36a0d0142979f55643ed0e1f8d0642e73d9631553fab"),
            ("Artifact.long-nights-oath.flower","Resources/Companions/Art/long-nights-oath.flower.png","703b51122b002af3e653de317de40be71874d7111c59953d3ba76e1345b72c81"),
            ("Artifact.long-nights-oath.plume","Resources/Companions/Art/long-nights-oath.plume.png","8606c361a1b8fd80ad9a56f9f118d29d87f048cf18e2c8a3854316180633e642"),
            ("Artifact.long-nights-oath.sands","Resources/Companions/Art/long-nights-oath.sands.png","909ad51a9e5313c675f15499726e376b3b53004bce4e064d5d12b32b2673f925"),
            ("Artifact.long-nights-oath.goblet","Resources/Companions/Art/long-nights-oath.goblet.png","d3da57aaa6e3a3d10b9b78458ac050f4fc5651ce84d80a23a361f64c97f33c01"),
            ("Artifact.long-nights-oath.circlet","Resources/Companions/Art/long-nights-oath.circlet.png","16e3e597cf20b96a2ec2ec3333e17c2fc255d3d3758c76f7f3146744edaba631"),
            ("Artifact.tenacity-of-the-millelith.flower","Resources/Companions/Art/tenacity-of-the-millelith.flower.png","60719806fbbd2cb5d090cedd8981f42216b1cef6ad71301d513b70a01ac1e97f"),
            ("Artifact.tenacity-of-the-millelith.plume","Resources/Companions/Art/tenacity-of-the-millelith.plume.png","a0937adca75db4f9425bc307a162b1c525971fe8b0d59795e52bdfe0bf758460"),
            ("Artifact.tenacity-of-the-millelith.sands","Resources/Companions/Art/tenacity-of-the-millelith.sands.png","4ba85991753143af576d5d1af67fc362956ffedd06ac8876969ed29639d3032a"),
            ("Artifact.tenacity-of-the-millelith.goblet","Resources/Companions/Art/tenacity-of-the-millelith.goblet.png","3305a9b605fc5d972536f0a237284f7e84e319ae9648cda0b5cdda3cb372e974"),
            ("Artifact.tenacity-of-the-millelith.circlet","Resources/Companions/Art/tenacity-of-the-millelith.circlet.png","1bce03a540ef52ad13b1d2856593fc54d5e7aa832dacbe8155e9e532c70fd71f"),
            ("Artifact.husk-of-opulent-dreams.flower","Resources/Companions/Art/husk-of-opulent-dreams.flower.png","475fda88f894715bde590b9116f66c4195b074d9c72de055f55eae41f06b60cb"),
            ("Artifact.husk-of-opulent-dreams.plume","Resources/Companions/Art/husk-of-opulent-dreams.plume.png","e365f5e7d1f66bef1d4b4e377e08beb37e8fdde7d9aae571ece873ddf081cc1d"),
            ("Artifact.husk-of-opulent-dreams.sands","Resources/Companions/Art/husk-of-opulent-dreams.sands.png","acf97e3937c1cc6ef3e7963aaefa82c01a9c12ebba0ac2726bd06029c50855b2"),
            ("Artifact.husk-of-opulent-dreams.goblet","Resources/Companions/Art/husk-of-opulent-dreams.goblet.png","860b172913002e12600a2042fc1c7a6312a5ae78ae4598449a288f29fdaf13bc"),
            ("Artifact.husk-of-opulent-dreams.circlet","Resources/Companions/Art/husk-of-opulent-dreams.circlet.png","7163b94380174f4206dcf4eca5b7c116e589d929676de29bd3c95083ef0780e9"),
            ("Artifact.deepwood-memories.flower","Resources/Companions/Art/deepwood-memories.flower.png","401ac3ad94f4ef9aac2970ea59fa1450b56695858f421c464bab28ed93b68239"),
            ("Artifact.deepwood-memories.plume","Resources/Companions/Art/deepwood-memories.plume.png","4830d4083d7611e9c65a012bfa20dfc9fb61e3dd71123b0bf944a626191e98de"),
            ("Artifact.deepwood-memories.sands","Resources/Companions/Art/deepwood-memories.sands.png","f8fe31de98285021c365a53ac3b3077fe0beeee0ff60fe67820444f15106da6d"),
            ("Artifact.deepwood-memories.goblet","Resources/Companions/Art/deepwood-memories.goblet.png","1817dd2bac54721a6b50c6b9fb728bcc05180b5ca6405999e96ed23d13f65894"),
            ("Artifact.deepwood-memories.circlet","Resources/Companions/Art/deepwood-memories.circlet.png","5fa7b608109adbd458488a3a15c024eb40e1f882ad7a884dfe81245af53e6bc1"),
            ("Artifact.viridescent-venerer.flower","Resources/Companions/Art/viridescent-venerer.flower.png","6a0530da6b50bdc06708fe3390019b45362040a46cf438bc225efb06d1874afb"),
            ("Artifact.viridescent-venerer.plume","Resources/Companions/Art/viridescent-venerer.plume.png","ada0b904e84190398ce2fa7d814c6bc7669ca5b62101bb9606b9ceb4cf948e85"),
            ("Artifact.viridescent-venerer.sands","Resources/Companions/Art/viridescent-venerer.sands.png","17a6fb1e2d9ec1fd1145da191c4e7a3d76b22c699b5fee6ff4ebb11c68b493e5"),
            ("Artifact.viridescent-venerer.goblet","Resources/Companions/Art/viridescent-venerer.goblet.png","8a681e44dca9e467d6a3555e27d297ba42be79c80da7e100c5d5905537c8e6ff"),
            ("Artifact.viridescent-venerer.circlet","Resources/Companions/Art/viridescent-venerer.circlet.png","505f351c223208a8fab179889068c7d62aee57443048bafab8a1e0d0e17fd517")
        })
        {
            var r=assets.RegisterResource(new ResourceDescriptor(name,ResourceKind.Image,version,path,hash,ResourceSyncPolicy.SyncFromHost));
            if(!r.IsSuccess)return Result<IReadOnlyList<PublishedResourceRef>>.Failure(r.Error);
            ids.Add(new PublishedResourceRef(new ResourceId(provider,name),version,hash));
        }
        return Result<IReadOnlyList<PublishedResourceRef>>.Success(ids.AsReadOnly());
    }
}
