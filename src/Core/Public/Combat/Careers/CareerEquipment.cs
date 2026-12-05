using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>An original owned blessing may raise specific native adventure origin caps once for that physical instance.</summary>
    public sealed class EquipmentOriginGrant
    {
        public string Definition {get;}
        public int Primary {get;}
        public int Secondary {get;}
        public int Other {get;}
        public EquipmentOriginGrant(string definition,int primary,int secondary,int other=0)
        {Definition=definition;Primary=primary;Secondary=secondary;Other=other;}
    }
    public sealed partial class CareerRule
    {
        public IReadOnlyList<EquipmentOriginGrant> AcquisitionGrants {get;private set;}=System.Array.Empty<EquipmentOriginGrant>();
        public CareerRule WithEquipment(IEnumerable<string> ids,params EquipmentOriginGrant[] grants)
        {
            var copy=(CareerRule)MemberwiseClone();
            copy.Equipment=Freeze(ids);
            copy.AcquisitionGrants=System.Array.AsReadOnly(grants.ToArray());
            return copy;
        }
    }
    public sealed partial class CareerFieldDefinition
    {
        public IReadOnlyList<CareerFieldTrigger> OpeningRelics {get;private set;}=System.Array.Empty<CareerFieldTrigger>();
        public CareerFieldDefinition WithOpeningRelics(params CareerFieldTrigger[] relics)
        {var copy=(CareerFieldDefinition)MemberwiseClone();copy.OpeningRelics=System.Array.AsReadOnly(relics.ToArray());return copy;}
    }
}
