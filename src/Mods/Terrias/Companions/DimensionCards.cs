using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using System.Collections.Generic;

namespace Terrias.Companions;

internal static class DimensionCards
{
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var data=session.GetService<IContentApi>();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        var battle=session.GetService<ICompanionBattleApi>();if(!battle.IsSuccess)return Result<Unit>.Failure(battle.Error);
        foreach(var row in new[]{(ContentKind.Blessing,"spirit_partner"),(ContentKind.Card,"heart_change"),(ContentKind.Buff,"heart_change_control"),
                    (ContentKind.Card,"spirit_ball"),(ContentKind.Card,"spirit_card_template"),(ContentKind.Card,"spirit_withdraw"),(ContentKind.Card,"witch_projection"),(ContentKind.Card,"projection_role_template"),
                    (ContentKind.Card,"projection_basic_action"),(ContentKind.BattlePartner,"projection_body")})
        {
            var entry=data.Value.RegisterContent(new ContentDefinition("Dimensions."+row.Item2,row.Item1,packageRow:new NativeTableRow("terrias",row.Item2)));
            if(entry.IsSuccess)continue;
            var table=data.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
            if(entry.Error.Code==CoreErrorCode.SourceUnavailable&&table.IsSuccess&&table.Value.Rows.Count==0)break;
            return Result<Unit>.Failure(entry.Error);
        }
        const string prefix="Terrias_terrias_";
        const string blessing=prefix+"spirit_partner";
        if(data.Value is not IAdventureContentApi inventory)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"缺少冒险内容登记。");
        var history=inventory.RegisterAdventureContent(new[]{
            "Terrias_FieldNotes_Survey","Terrias_SpiritBall_Ball","Terrias_SpiritArts_Heart",
            "Terrias_SpiritArts_Mimic","Terrias_SpiritArts_Summon","Terrias_SpiritArts_Recall"
        },new[]{blessing});
        if(!history.IsSuccess)return history;
        var heart=new CompanionCardEffect("Terrias_terrias_heart_change",CompanionCardEffectKind.ControlTarget,
            actions:1,targetPolicy:CompanionTargetPolicy.Reselect).WithControlWindow(2,"Terrias_terrias_heart_change_control");
        var registered=battle.Value.RegisterCardEffect(heart);
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var capture=session.GetService<ICompanionCaptureApi>();if(!capture.IsSuccess)return Result<Unit>.Failure(capture.Error);
        var ball=capture.Value.RegisterPolicy(new CapturePolicy("DimensionSpiritBall","Terrias/Spirits","*",1000,8000,
            requiredCard:"Terrias_terrias_spirit_ball").WithTerminalProfiles(DimensionCaptureProfiles.Forms));
        if(!ball.IsSuccess)return Result<Unit>.Failure(ball.Error);
        const string spirit="Terrias/SpiritForm";
        var names=new Dictionary<string,string>{{"Name","精灵·{name}"},{"Name_zh-Hant","精靈·{name}"},{"Name_en","Spirit: {name}"},{"Name_ja","精霊・{name}"},
            {"Description","召唤一只{name}。"},{"Description_zh-Hant","召喚一隻{name}。"},{"Description_en","Summon {name}."},{"Description_ja","{name}を一体召喚する。"}};
        var deployment=battle.Value.RegisterCardEffect(CompanionCardEffect.EntryCard(prefix+"spirit_card_template",prefix+"spirit_withdraw",spirit,presentation:names).WithOpeningBlessing(blessing));
        if(!deployment.IsSuccess)return Result<Unit>.Failure(deployment.Error);
        var withdrawal=battle.Value.RegisterCardEffect(CompanionCardEffect.RecallCard(prefix+"spirit_withdraw",prefix+"spirit_card_template",spirit));
        if(!withdrawal.IsSuccess)return Result<Unit>.Failure(withdrawal.Error);
        var grant=battle.Value.RegisterCardEffect(CompanionCardEffect.GrantRoleCard(prefix+"witch_projection",prefix+"projection_role_template")
            .WithRoleTitles("投影：{role}","投影：{role}","Projection: {role}","投影：{role}"));
        if(!grant.IsSuccess)return Result<Unit>.Failure(grant.Error);
        var actor=battle.Value.RegisterCardEffect(CompanionCardEffect.ProjectRole(prefix+"projection_role_template",prefix+"projection_body",prefix+"projection_basic_action"));
        return actor.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(actor.Error);
    }
}
