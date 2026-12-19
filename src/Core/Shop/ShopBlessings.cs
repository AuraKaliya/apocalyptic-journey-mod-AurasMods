using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Shop;

// Only the request actually issued for this order may use the host's blessing picker.
// The request lifetime covers queuing, suspension and dismissal, including recovery from the map.
internal static class ShopBlessings
{
    private static readonly ConditionalWeakTable<ChoiceRequest,ShopBundle[]> Offers=new();
    internal static ChoiceRequest Request(string operation,ScopeRef adventure,ShopBundle[] bundles)
    {
        var request=new ChoiceRequest("Shop/"+operation,adventure,"选择商店祝福",
            bundles.Select(o=>new ChoiceOption(o.Id,o.Title)),canCancel:true,allowReselect:true,allowInspection:false);
        Offers.Add(request,bundles);
        return request;
    }
    internal static bool TryGet(ChoiceRequest request,out ShopBundle[] bundles)=>Offers.TryGetValue(request,out bundles!);
}
