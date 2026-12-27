using System;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Terrias.Presentation;

[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.BuffCheck.json", WorkshopContent.CardBuffCheck)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Choose.json", WorkshopContent.CardChoose)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Discard.json", WorkshopContent.CardDiscard)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.DrawEnergy.json", WorkshopContent.CardDrawEnergy)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.DrawShield.json", WorkshopContent.CardDrawShield)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Enemy.json", WorkshopContent.CardEnemy)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Friend.json", WorkshopContent.CardFriend)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Group.json", WorkshopContent.CardGroup)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.HalfHealth.json", WorkshopContent.CardHalfHealth)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Hit.json", WorkshopContent.CardHit)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.ShieldStrike.json", WorkshopContent.CardShieldStrike)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Card.Triple.json", WorkshopContent.CardTriple)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Columbina.Bravo.json", WorkshopContent.EmojiColumbinaBravo)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Columbina.GoingUnder.json", WorkshopContent.EmojiColumbinaGoingUnder)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Columbina.Goodnight.json", WorkshopContent.EmojiColumbinaGoodnight)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Columbina.Hmm.json", WorkshopContent.EmojiColumbinaHmm)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Columbina.Hush.json", WorkshopContent.EmojiColumbinaHush)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Loneer.BlackStone.json", WorkshopContent.EmojiLoneerBlackStone)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Loneer.HoldTime.json", WorkshopContent.EmojiLoneerHoldTime)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Loneer.Listening.json", WorkshopContent.EmojiLoneerListening)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Loneer.Please.json", WorkshopContent.EmojiLoneerPlease)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Loneer.WhiteStone.json", WorkshopContent.EmojiLoneerWhiteStone)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Olimya.Appraise.json", WorkshopContent.EmojiOlimyaAppraise)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Olimya.Bankrupt.json", WorkshopContent.EmojiOlimyaBankrupt)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Olimya.Deal.json", WorkshopContent.EmojiOlimyaDeal)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Olimya.LastSlice.json", WorkshopContent.EmojiOlimyaLastSlice)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Olimya.Tip.json", WorkshopContent.EmojiOlimyaTip)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Wuna.Ember.json", WorkshopContent.EmojiWunaEmber)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Wuna.FiredUp.json", WorkshopContent.EmojiWunaFiredUp)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Wuna.OversizedCrown.json", WorkshopContent.EmojiWunaOversizedCrown)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Wuna.Promise.json", WorkshopContent.EmojiWunaPromise)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Workshop/Emoji.Wuna.Unscathed.json", WorkshopContent.EmojiWunaUnscathed)]

namespace Terrias.Presentation;

public sealed class WorkshopContent : ICoreModule
{
    internal const string CardBuffCheck="dedf0b17c050f122dbfb81641f16f6c7e7b7663f6fd5a541d6a4ac45833b1ae6";
    internal const string CardChoose="33419a2ce48af435315144eacbc96e535a0d0f91550a478e5373c3e8a95f135c";
    internal const string CardDiscard="338de4f465388937177fb2f64de3eb9d172ce5a15279d3ba60a6b6cdbbdccd0e";
    internal const string CardDrawEnergy="8b873201d7cba985c65999c8c71745671aa070e89e32d6fe30c44dfa6bff104b";
    internal const string CardDrawShield="e952bde88036da73941fa78947af43c34d558cc8bfef36d095ba7597fc09dafe";
    internal const string CardEnemy="9343c8ece6153d95523ff6a1f4bf21347e1c8dcb3e4d8474d7908c5871d6251c";
    internal const string CardFriend="c1f4ad5e2172b88772c63f55f8da0256d6d7455bab6380264f11319ea1ae0d3b";
    internal const string CardGroup="2a30c87fb42fd689c3f421396eee14f7dd395fc40210d62d70c61f991688e8a3";
    internal const string CardHalfHealth="50c1e0bcdb197cee01522a7c8c546569314dde75696bab632cd5d78a564d1bbc";
    internal const string CardHit="788e0bb9619a1201f9a87e3e59e719ff9fbb9ab4c31182a1fad72e6a3a33da1a";
    internal const string CardShieldStrike="c8179a50b308be26087ae61145a2d1896591a8bde1d87989c960fe08d5a8c33b";
    internal const string CardTriple="9a3689071d773c887d3e3de5a190b5f0aa83f736734084563ea0fe6ad9823299";
    internal const string EmojiColumbinaBravo="cb838539cdb4cde0081d2f98a91b59608734e4551119c724930e2e7802a2bdd3";
    internal const string EmojiColumbinaGoingUnder="557c46d6c731df56b129ac7d0822bf7569f8ac216de4e6bb870099c6cedcef8d";
    internal const string EmojiColumbinaGoodnight="d7cc367e46ec6c7b164ae3c574f91bcea29f1011c525b099558465be79add483";
    internal const string EmojiColumbinaHmm="7b2ce6db4ff39cc10664e41c294d69f043f2a63c58801ee292cce71e2ec2bdda";
    internal const string EmojiColumbinaHush="07b2c134ba13e9b97e6b8f5e9d8d19af53c3f6df59123c235204e6747eaafbbe";
    internal const string EmojiLoneerBlackStone="78ed9025392449c9bb87d41d1799b12276c0d7796b1ca5b1a1aae7c6a4524f69";
    internal const string EmojiLoneerHoldTime="b0407a952b268662d98224bd729b79380b969909eaaadb79fc660acce33d26f5";
    internal const string EmojiLoneerListening="2533a1efc08e0b235ce234a46a4b954d37c86b2b41b2c731a16f251c3ce38fe5";
    internal const string EmojiLoneerPlease="f61acb838069bef6723c454d805cd4eeb799f80f61eec9ad50169074207a256e";
    internal const string EmojiLoneerWhiteStone="3f3500a9a2d36124636342799de2638c07a5f61a89204612a6fb65aaa5bc780e";
    internal const string EmojiOlimyaAppraise="160d9b3e198dbe4b4b6455001d47c7d649f164feab775abf44be4c4bd5fd1ba1";
    internal const string EmojiOlimyaBankrupt="86136425b20b0fda8189ff960ea87cbd298f6e8fc3eb9a11a297157acc4f1681";
    internal const string EmojiOlimyaDeal="ad4e9df5529ae4da7253f8caea3c97287dce1667c5f915ab3766f0b3e0d614c3";
    internal const string EmojiOlimyaLastSlice="7a62ff194f2b6bb47d6c743e4df4d3a74497ca87d7be6c0bb4464cefd5a11493";
    internal const string EmojiOlimyaTip="51b1e52937af90065a355a9de35a71965f55c19dbf5bfd932a61fadcfa46f1a6";
    internal const string EmojiWunaEmber="e8f60b17ad0b118a18ed70893b8190ea7536ac31e611a3cac28a10571e9a826e";
    internal const string EmojiWunaFiredUp="c6a2eb6cc02f7c401193b73c90feeffa1294d0569888dab09a2be26053ae3bef";
    internal const string EmojiWunaOversizedCrown="bfd5bc2c4677d4d2509245f2d9bca382a881d5b4f9cbd6231a520462460ccc49";
    internal const string EmojiWunaPromise="fc1d2d977ca07c44949b743a06abcda156a451a13e51f384025d697fc1b41195";
    internal const string EmojiWunaUnscathed="903faaeb31875ccb3aeeb6b0f4301dcf025bdb37a251989e507adbb14fc8fcea";

    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();
        if (!resources.IsSuccess) return Result<Unit>.Failure(resources.Error);
        var examples=new (string Id,WorkKind Kind,string Digest)[]
        {
            ("Card.BuffCheck",WorkKind.Card,CardBuffCheck),
            ("Card.Choose",WorkKind.Card,CardChoose),
            ("Card.Discard",WorkKind.Card,CardDiscard),
            ("Card.DrawEnergy",WorkKind.Card,CardDrawEnergy),
            ("Card.DrawShield",WorkKind.Card,CardDrawShield),
            ("Card.Enemy",WorkKind.Card,CardEnemy),
            ("Card.Friend",WorkKind.Card,CardFriend),
            ("Card.Group",WorkKind.Card,CardGroup),
            ("Card.HalfHealth",WorkKind.Card,CardHalfHealth),
            ("Card.Hit",WorkKind.Card,CardHit),
            ("Card.ShieldStrike",WorkKind.Card,CardShieldStrike),
            ("Card.Triple",WorkKind.Card,CardTriple),
            ("Emoji.Columbina.Bravo",WorkKind.PixelEmoji,EmojiColumbinaBravo),
            ("Emoji.Columbina.GoingUnder",WorkKind.PixelEmoji,EmojiColumbinaGoingUnder),
            ("Emoji.Columbina.Goodnight",WorkKind.PixelEmoji,EmojiColumbinaGoodnight),
            ("Emoji.Columbina.Hmm",WorkKind.PixelEmoji,EmojiColumbinaHmm),
            ("Emoji.Columbina.Hush",WorkKind.PixelEmoji,EmojiColumbinaHush),
            ("Emoji.Loneer.BlackStone",WorkKind.PixelEmoji,EmojiLoneerBlackStone),
            ("Emoji.Loneer.HoldTime",WorkKind.PixelEmoji,EmojiLoneerHoldTime),
            ("Emoji.Loneer.Listening",WorkKind.PixelEmoji,EmojiLoneerListening),
            ("Emoji.Loneer.Please",WorkKind.PixelEmoji,EmojiLoneerPlease),
            ("Emoji.Loneer.WhiteStone",WorkKind.PixelEmoji,EmojiLoneerWhiteStone),
            ("Emoji.Olimya.Appraise",WorkKind.PixelEmoji,EmojiOlimyaAppraise),
            ("Emoji.Olimya.Bankrupt",WorkKind.PixelEmoji,EmojiOlimyaBankrupt),
            ("Emoji.Olimya.Deal",WorkKind.PixelEmoji,EmojiOlimyaDeal),
            ("Emoji.Olimya.LastSlice",WorkKind.PixelEmoji,EmojiOlimyaLastSlice),
            ("Emoji.Olimya.Tip",WorkKind.PixelEmoji,EmojiOlimyaTip),
            ("Emoji.Wuna.Ember",WorkKind.PixelEmoji,EmojiWunaEmber),
            ("Emoji.Wuna.FiredUp",WorkKind.PixelEmoji,EmojiWunaFiredUp),
            ("Emoji.Wuna.OversizedCrown",WorkKind.PixelEmoji,EmojiWunaOversizedCrown),
            ("Emoji.Wuna.Promise",WorkKind.PixelEmoji,EmojiWunaPromise),
            ("Emoji.Wuna.Unscathed",WorkKind.PixelEmoji,EmojiWunaUnscathed),
        };
        foreach (var item in examples)
        {
            var result=resources.Value.RegisterResource(WorkshopExamples.Describe(item.Id,item.Kind,new Version(1,0,0),item.Digest));
            if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
        }
        return Result<Unit>.Success(Unit.Value);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
