using Aura.Core.Api.Companions;

namespace Terrias.Companions;

internal sealed partial class SpiritArtifactWishes
{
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
    });
}
