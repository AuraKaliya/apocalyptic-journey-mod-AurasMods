namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>Native rules of the active field. Each real player-turn entry applies its stack count to all living units.
    /// At the native upper bound, an accepted positive input can convert its excess on the same unit.</summary>
    public sealed class CareerFieldEffects
    {
        public string? RoundBuff {get;}
        public string? OverflowFrom {get;}
        public string? OverflowTo {get;}
        public string? ProtectedBy {get;}
        public CareerFieldEffects(string? roundBuff=null,string? overflowFrom=null,string? overflowTo=null,string? protectedBy=null)
        {RoundBuff=roundBuff;OverflowFrom=overflowFrom;OverflowTo=overflowTo;ProtectedBy=protectedBy;}
    }
    public sealed partial class CareerFieldDefinition
    {
        public CareerFieldEffects? Effects {get;private set;}
        public CareerFieldDefinition WithEffects(CareerFieldEffects effects)=>
            new CareerFieldDefinition(Field,Career,Version,Maximum,Cards,Skills){Effects=effects};
    }
}
