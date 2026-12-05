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
        public int HealPercentPerStack {get;}
        public string? AtMaximumBuff {get;}
        public int AtMaximumAmount {get;}
        public CareerFieldEffects(string? roundBuff=null,string? overflowFrom=null,string? overflowTo=null,string? protectedBy=null)
        {RoundBuff=roundBuff;OverflowFrom=overflowFrom;OverflowTo=overflowTo;ProtectedBy=protectedBy;}
        /// <summary>Heal each original living body at a verified team turn. At the maximum field level an optional buff follows that heal.</summary>
        public CareerFieldEffects(int healPercentPerStack,string? atMaximumBuff=null,int atMaximumAmount=0)
        {HealPercentPerStack=healPercentPerStack;AtMaximumBuff=atMaximumBuff;AtMaximumAmount=atMaximumAmount;}
    }
    /// <summary>Fields provided directly by a module can be selected by battle opening rules without registering a playable career.</summary>
    public interface IAmbientFieldApi
    {
        Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Revision> RegisterAmbientField(string field,string version,int maximum,CareerFieldEffects effects);
        Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Revision> UpdateAmbientField(string field,string version,int maximum,CareerFieldEffects effects,Aura.Core.Api.Operations.Revision expected);
        Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Unit> WithdrawAmbientField(string field,Aura.Core.Api.Operations.Revision expected);
    }
    public sealed partial class CareerFieldDefinition
    {
        public CareerFieldEffects? Effects {get;private set;}
        public CareerFieldDefinition WithEffects(CareerFieldEffects effects)=>
            new CareerFieldDefinition(Field,Career,Version,Maximum,Cards,Skills){Effects=effects};
    }
}
