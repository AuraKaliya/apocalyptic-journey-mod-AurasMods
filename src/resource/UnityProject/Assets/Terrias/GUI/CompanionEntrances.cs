using Aura.Core.Api.Presentation;

namespace Terrias.Companions
{
    public static class CompanionEntrances
    {
        public const string Warehouse="精灵仓库",Cottage="使魔小屋";
        // Scene units from the witch's centre and the gate's centre, respectively.
        public static readonly HouseEntrance Keeper=new HouseEntrance(HouseAnchor.Shore,"SpiritKeeper.png",6,24,80,-892,-156,-112,158);
        public static readonly HouseEntrance House=new HouseEntrance(HouseAnchor.Gate,"FamiliarCottage.png",4,4,280,-231,-231,149,124);
    }
}
