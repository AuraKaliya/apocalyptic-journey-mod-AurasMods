namespace Terrias.Presentation
{
    // Shared by Terrias' declaration and the editor. Positions are taken from Artwork.js.
    public static class CanopySheet
    {
        public const int GroundRow=555;
        public const string Title="灼热天幕";
        public const string Description="每轮开始时，存活单位\n获得 {n} 层灼烧。\n溢出转为等量焚身。烬衣抵挡两者。";
        public const string Color="#FFB569";
        public const int LightX=866,LightY=238,GlowAt=4,FlareAt=7,WhiteAt=9;
        public static int[] Marks()=>new[]{868,735,951,687,367,447,1405,286,1168};
    }

    public static class GardenSheet
    {
        public static (int X,int Y,int Size)[] Lilies()=>new[]{(274,654,102),(1312,693,98),(378,704,88),(1430,620,78),(823,683,118)};
        public const string Title="轮回花庭",Color="#8AE7CC";
        const string Healing="每轮开始时，所有存活单位\n恢复各自最大生命的 {percent}%。\n";
        public const string Description=Healing+"满层时额外获得 {bonus} 层重生。";
        public const string Maximum=Healing+"已满层，额外获得 {bonus} 层重生。";
    }

    public static class MoonSheet
    {
        public static (int X,int Y,int Size)[] Stones()=>new[]{(79,351,139),(1548,436,163),(105,479,94),(1364,746,163),(328,774,90)};
        public const string Title="月之领域",Color="#C6C1FF";
        public const string Description="感电、绽放和结晶保留原效果，\n并触发月感电、月绽放或月结晶。\n离开领域时暂停计数，再次进入时接续。";
        public const string Charged="月感电",Bloom="月绽放",Crystal="月结晶";
    }
}
