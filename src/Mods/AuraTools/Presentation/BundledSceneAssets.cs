using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class BundledScenes
{
    private static readonly Dictionary<string,Scene> Assets=new(StringComparer.Ordinal)
    {
        ["Bundled.Skill.official.career_1.careercard_1"]=new Scene("神选",PresentationSlot.SkillScene,"Resources/Media/Scenes/AmiliaSelection-Still.png",
            "88d23cea1dd55aafdd7fbdce787f164534e283827fe14695115a76cf7830d585", 10, PresentationSubjects.CareerSkill("career_1","careercard_1",OriginalSkillCompletion.SelectedDeckCardEnteredHand))
            .WithFilm("Resources/Media/Scenes/AmiliaSelection","58c63dd3603d5cf30902c6fe1581f7e65299e96872ef5ad7c8511ecabdbfb363",
                "3be09cc1bcd9caf9fef332f65e45798718b650557264c122570be0d532b9e0c6"),
        ["Bundled.Skill.official.career_3.careercard_4"]=new Scene("王族律令",PresentationSlot.SkillScene,"Resources/Media/Scenes/Roles/_3/skill_cg.png",
            "ec4805b937ab9b6dd454fb650eaa47ffce08bd29aba4f205879e8da60e9a7806", 10, PresentationSubjects.CareerSkill("career_3","careercard_4",OriginalSkillCompletion.HandCardTransformed)),
        ["Bundled.Feast.default-template"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Default/feast_cg.png",
            "bc9e3b89a94da61ae4c9ac11f62ea7f32d83ba2c90143411506962ebf81e496c", -1000, "*"),
        ["Bundled.Feast.template.career_1"]=new Scene("阿米莉娅 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_1/feast_cg.png",
            "bc9e3b89a94da61ae4c9ac11f62ea7f32d83ba2c90143411506962ebf81e496c", 10, PresentationSubjects.Meal("career_1")),
        ["Bundled.Feast.template.career_2"]=new Scene("奈奈 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_2/feast_cg.png",
            "53e725a91932bb1e42c9f8bc17dcfd608778e93a272ade7e3926d4662cb52199", 10, PresentationSubjects.Meal("career_2"), PresentationSubjects.Meal("career_4")),
        ["Bundled.Feast.template.career_3"]=new Scene("阿黛拉 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_3/feast_cg.png",
            "7bc8935848a7bbb83d563d4913dcea425f02d3b04d3e07a22029f3323a24ef90", 10, PresentationSubjects.Meal("career_3")),
        ["Bundled.Feast.template.career_5"]=new Scene("卡洛琳 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_5/feast_cg.png",
            "61333a5947aabd2402ae8883a53c647ebc05c916387c251d76c27c61bc94dc05", 10, PresentationSubjects.Meal("career_5")),
        ["Bundled.Feast.template.career_6"]=new Scene("厄米娅 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_6/feast_cg.png",
            "03499e8f7a7327c4f961083c1d00caa667c48281aee8e57d7f6acdf8391884ef", 10, PresentationSubjects.Meal("career_6")),
        ["Bundled.Feast.template.career_7"]=new Scene("可可 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_7/feast_cg.png",
            "4f9cffd3f08bc998259c1d1a3fbfff17f37111e628a67bcad5cce00b071ce473", 10, PresentationSubjects.Meal("career_7")),
        ["Bundled.Feast.template.career_8"]=new Scene("薇薇安 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_8/feast_cg.png",
            "d4e2123e4765f14c6721e27b3c5a06d95c7d9dd190ea1af2b384b61b1f763dba", 10, PresentationSubjects.Meal("career_8")),
        ["Bundled.Feast.template.career_9"]=new Scene("失心躯壳 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_9/feast_cg.png",
            "5d7a92e1359280ab3013a82f3f102062bbc2f4d5a5703de8468c8bec91f050a3", 10, PresentationSubjects.Meal("career_9")),
        ["Bundled.Feast.template.agua"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/agua/feast_cg.png",
            "b8bf0f9d8256b9279a1506dcdbb91cceeda78cfdd57a329cbd2c9da1037e6995", 10, PresentationSubjects.Meal("Agua_agua_agua"), PresentationSubjects.Meal("agua")),
        ["Bundled.Feast.template.saya"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/saya/feast_cg.png",
            "9ccc29fb9917674a55b8401ef4a646faa49eb2144f2b09b6c6e3c96f98f3a7cb", 10, PresentationSubjects.Meal("Saya_careersample_saya"), PresentationSubjects.Meal("saya")),
        ["Bundled.Feast.template.pw_chiha.jk_chiha"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/pw_chiha_career_time_jk_chiha/feast_cg.png",
            "c4d5a846c1126123062ab257d00da3ddb2f9987639524ba571fc8bb3216d41fc", 10, PresentationSubjects.Meal("PW_Chiha_career_time_JK_Chiha"), PresentationSubjects.Meal("JK_Chiha"), PresentationSubjects.Meal("pw_chiha_career_time_jk_chiha")),
        ["Bundled.Feast.template.pw_chiha.mg_chiha"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/pw_chiha_career_time_mg_chiha/feast_cg.png",
            "c3b68e5881daf6bddd92110d52dafb7cfcf66be7590cf35f8708ed6facd76dc5", 10, PresentationSubjects.Meal("PW_Chiha_career_time_MG_Chiha"), PresentationSubjects.Meal("MG_Chiha"), PresentationSubjects.Meal("pw_chiha_career_time_mg_chiha")),
        ["Bundled.Feast.template.ronove"]=new Scene("默认美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/ronove/feast_cg.png",
            "959d4706baa5d269b9fd61cce261d7797da8c0615a6c3da732306812387e8a7e", 10, PresentationSubjects.Meal("RonoveEmberOfTheEnd_ronoveCareer_navva"), PresentationSubjects.Meal("navva")),
        ["Bundled.Feast.template.career_10"]=new Scene("权天使 可可 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_10/feast_cg.png",
            "f7c377bae56902945d9543f2d422f58d8a032fabaf197838cd333463334bc326", 10, PresentationSubjects.Meal("career_10")),
        ["Bundled.Feast.template.career_11"]=new Scene("启明天使 卡洛琳 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_11/feast_cg.png",
            "0b8a4a9de4c1d51d5b981f099ca68627293d454e72a7619cf4f0a65c1b350c29", 10, PresentationSubjects.Meal("career_11")),
        ["Bundled.Feast.template.career_12"]=new Scene("混沌天使 厄米娅 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_12/feast_cg.png",
            "5aecb9718d403b0998a86e432a1caddf043eb48f97466fd22fd6642e8a6e5e5d", 10, PresentationSubjects.Meal("career_12"), PresentationSubjects.Meal("career_13")),
        ["Bundled.Feast.template.career_14"]=new Scene("赛琳妮 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_14/feast_cg.png",
            "7f12054a686ea60226ce168af611846391b6c1e081fc89e51624193fa05edbbc", 10, PresentationSubjects.Meal("career_14")),
        ["Bundled.Feast.template.career_15"]=new Scene("境界旅人 露 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_15/feast_cg.png",
            "2d1975c9a6d3c935e9ff94a700544e6c76c35ef535c079f58ffbf0d878989274", 10, PresentationSubjects.Meal("career_15")),
        ["Bundled.Feast.template.career_16"]=new Scene("墨丝汀 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_16/feast_cg.png",
            "485262063d4e60acd71b52eb517e7fe60419e1c0796fae0de31a4f2bcd56bfb5", 10, PresentationSubjects.Meal("career_16")),
        ["Bundled.Feast.template.career_17"]=new Scene("闪耀偶像 阿米莉娅 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_17/feast_cg.png",
            "f6971f9160d39626d9ff43008f1f0cc38fcd43de149ceb80a5e817d530d27f7e", 10, PresentationSubjects.Meal("career_17")),
        ["Bundled.Feast.template.career_18"]=new Scene("极限突破 厄米娅 - 美餐",PresentationSlot.MealScene,"Resources/Media/Scenes/Feast/Roles/career_18/feast_cg.png",
            "523bf167fe4cb6f8ad0ffe05a24a10de3b13584cb7bc7807ec24d2dfaba1b67e", 10, PresentationSubjects.Meal("career_18")),
    };
}
