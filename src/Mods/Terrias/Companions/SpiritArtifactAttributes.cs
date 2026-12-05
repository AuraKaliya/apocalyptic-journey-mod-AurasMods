using Aura.Core.Api.Companions;

namespace Terrias.Companions;

internal sealed partial class SpiritArtifactWishes
{
    internal static string SetLabel(string id)=>id.Substring(id.LastIndexOf('/')+1) switch
    {
        "gladiator.triumph"=>"角斗士 · 连续攻击","golden-troupe.variation"=>"黄金剧团 · 意图变化",
        "marechaussee.hunt"=>"逐影猎人 · 受击","ocean-clam.foam"=>"海染砗磲 · 海沫",
        "long-night.oath"=>"长夜之誓 · 待机","tenacity.guard"=>"千岩牢固 · 守护",
        "husk.shield-cycle"=>"华馆梦醒 · 护盾冷却","viridescent.alternation"=>"翠绿之影 · 交替",_=>id
    };
    private static EquipmentBattlePlan Attributes()=>new EquipmentBattlePlan(new[]{
        new EquipmentAttributeBinding("life",EquipmentAttribute.Health),
        new EquipmentAttributeBinding("magic",EquipmentAttribute.OriginMagic),
        new EquipmentAttributeBinding("spirit",EquipmentAttribute.OriginSpirit),
        new EquipmentAttributeBinding("luck",EquipmentAttribute.OriginLuck),
        new EquipmentAttributeBinding("perception",EquipmentAttribute.OriginPerception),
        new EquipmentAttributeBinding("speed",EquipmentAttribute.Initiative),
        new EquipmentAttributeBinding("max-magic",EquipmentAttribute.IntentEnergy),
        new EquipmentAttributeBinding("extraordinary",EquipmentAttribute.OpeningStatus,"buff_extraordinary")
    },new[]{
        new EquipmentSetAttribute("terrias.artifact.set.shimenawas-reminiscence","shimenawa.magic",2,2,EquipmentAttribute.OriginMagic),
        new EquipmentSetAttribute("terrias.artifact.set.emblem-of-severed-fate","emblem.max-magic",2,1,EquipmentAttribute.IntentEnergy),
        new EquipmentSetAttribute("terrias.artifact.set.gilded-dreams","gilded.origins",2,1,EquipmentAttribute.AllOrigins),
        new EquipmentSetAttribute("terrias.artifact.set.tenacity-of-the-millelith","tenacity.life",2,10,EquipmentAttribute.Health),
        new EquipmentSetAttribute("terrias.artifact.set.husk-of-opulent-dreams","husk.armor",2,3,EquipmentAttribute.Armor),
        new EquipmentSetAttribute("terrias.artifact.set.viridescent-venerer","viridescent.speed",2,5,EquipmentAttribute.Initiative)
    }).WithIntentEffects();
}
