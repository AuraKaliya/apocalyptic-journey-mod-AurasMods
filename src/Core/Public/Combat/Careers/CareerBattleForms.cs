using System;

namespace Aura.Core.Api.Combat.Careers;

public sealed partial class CareerRule
{
    /// <summary>Bind the chooser, the physical career template and its battle-only carrier.
    /// Seats use these declarations with the same two-stage issue and activation as local players.</summary>
    public CareerRule WithBattleForms(string source,string template,string carrier)
    {
        if(string.IsNullOrWhiteSpace(source)||string.IsNullOrWhiteSpace(template)||
            string.IsNullOrWhiteSpace(carrier)||source==template)
            throw new ArgumentException("A form requires a chooser, a distinct physical template and a carrier.");
        var copy=(CareerRule)MemberwiseClone();
        copy.FormSource=source;
        copy.FormTemplate=template;
        copy.FormCarrier=carrier;
        return copy;
    }
    public string? FormSource { get; private set; }
    public string? FormTemplate { get; private set; }
    public string? FormCarrier { get; private set; }
    public bool ShouldSerializeFormSource()=>FormSource!=null;
    public bool ShouldSerializeFormTemplate()=>FormTemplate!=null;
    public bool ShouldSerializeFormCarrier()=>FormCarrier!=null;
}
