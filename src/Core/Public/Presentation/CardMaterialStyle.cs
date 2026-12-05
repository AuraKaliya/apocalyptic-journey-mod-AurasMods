using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

public enum CardMaterialLayer { Frame, Background }

public sealed class CardMaterialParameter
{
    public string Property {get;}
    public string Title {get;}
    public float Minimum {get;}
    public float Maximum {get;}
    public float Step {get;}
    public CardMaterialParameter(string property,string title,float minimum,float maximum,float step)
    {Property=property;Title=title;Minimum=minimum;Maximum=maximum;Step=step;}
}

/// <summary>The primary resource is the effect texture. The two named materials must belong to its exact published bundle dependency.</summary>
public sealed class CardMaterialStyle
{
    public PublishedResourceRef Bundle {get;}
    public CardMaterialLayer Layer {get;}
    public string UiMaterial {get;}
    public string MeshMaterial {get;}
    public string TextureProperty {get;}
    public string UiPass {get;}
    public string MeshPass {get;}
    public string PipelineTag {get;}
    public IReadOnlyDictionary<string,float> Numbers {get;}
    public IReadOnlyDictionary<string,string> Colors {get;}
    public IReadOnlyList<CardMaterialParameter> Parameters {get;}
    public CardVisualMapping? Suggested {get;}
    public CardMaterialStyle(PublishedResourceRef bundle,CardMaterialLayer layer,string uiMaterial,string meshMaterial,string textureProperty,
        IEnumerable<KeyValuePair<string,float>> numbers,IEnumerable<KeyValuePair<string,string>> colors,IEnumerable<CardMaterialParameter>? parameters=null,CardVisualMapping? suggested=null,
        string uiPass="",string meshPass="",string pipelineTag="")
    {
        Bundle=bundle;Layer=layer;UiMaterial=uiMaterial;MeshMaterial=meshMaterial;TextureProperty=textureProperty;Suggested=suggested;
        UiPass=uiPass;MeshPass=meshPass;PipelineTag=pipelineTag;
        Numbers=new ReadOnlyDictionary<string,float>(numbers.OrderBy(k=>k.Key,StringComparer.Ordinal).ToDictionary(k=>k.Key,k=>k.Value,StringComparer.Ordinal));
        Colors=new ReadOnlyDictionary<string,string>(colors.OrderBy(k=>k.Key,StringComparer.Ordinal).ToDictionary(k=>k.Key,k=>k.Value,StringComparer.Ordinal));
        Parameters=Array.AsReadOnly((parameters??Array.Empty<CardMaterialParameter>()).ToArray());
    }
}

public sealed class CardMaterialValues
{
    public ScopeRef Scope {get;}
    public string Player {get;}
    public string Subject {get;}
    public string Presentation {get;}
    public string DeclarationVersion {get;}
    public Revision Revision {get;}
    public IReadOnlyList<CardMaterialParameter> Parameters {get;}
    public IReadOnlyDictionary<string,float> Values {get;}
    internal CardMaterialValues(ScopeRef scope,string player,string subject,string presentation,string version,Revision revision,
        IReadOnlyList<CardMaterialParameter> parameters,IDictionary<string,float> values)
    {Scope=scope;Player=player;Subject=subject;Presentation=presentation;DeclarationVersion=version;Revision=revision;Parameters=parameters;
        Values=new ReadOnlyDictionary<string,float>(new Dictionary<string,float>(values,StringComparer.Ordinal));}
}

/// <summary>Personal effect tuning for the selected subject. A null value removes that subject's override.</summary>
public interface ICardMaterialApi
{
    Result<CardMaterialValues> GetCardMaterialValues(ScopeRef scope,string subject,string presentation);
    Result<StepId> StageCardMaterialValue(IStagingContext transaction,CardMaterialValues original,string property,float? value);
}
