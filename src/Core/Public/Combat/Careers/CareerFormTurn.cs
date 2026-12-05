using System.Collections.Generic;

namespace Aura.Core.Api.Combat.Careers;

public sealed class CareerFormOption
{
    public string Id{get;} public string Name{get;} public string Portrait{get;}
    internal CareerFormOption(string id,string name,string portrait){Id=id;Name=name;Portrait=portrait;}
}

/// <summary>A form card is personal to the physical card, combatant and battle that generated it. A lost form source does not change the original role.</summary>
public interface ICareerFormTurn:ICareerBoardTurn
{
    IReadOnlyList<CareerFormOption> AvailableForms();
    void GiveFormCard(string template,string form);
    bool HasFormCard(string template);
    void EnterFormCard(string template,string carrier);
    void ReleaseForm(string carrier);
}
