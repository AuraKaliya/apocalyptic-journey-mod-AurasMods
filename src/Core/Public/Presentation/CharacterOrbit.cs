using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

public sealed class CharacterOrbitLayer
{
    public string Material {get;}
    public IReadOnlyDictionary<string,float> Floats {get;}
    public IReadOnlyDictionary<string,string> Colors {get;}
    public CharacterOrbitLayer(string material,IDictionary<string,float> floats,IDictionary<string,string> colors)
    {
        Material=material;
        Floats=new ReadOnlyDictionary<string,float>(new SortedDictionary<string,float>(floats,StringComparer.Ordinal));
        Colors=new ReadOnlyDictionary<string,string>(new SortedDictionary<string,string>(colors,StringComparer.Ordinal));
    }
}

/// <summary>Three depth-sorted ribbons follow the active character sprite. Layers are back core, front core, back detail and front detail.</summary>
public sealed class CharacterOrbitDefinition
{
    public string LocalId {get;}
    public string Career {get;}
    public string PersonalSetting {get;}
    public int Priority {get;}
    public PublishedResourceRef Bundle {get;}
    public PublishedResourceRef Mask {get;}
    public PublishedResourceRef Noise {get;}
    public string Shader {get;}
    public IReadOnlyList<string> Bindings {get;}
    public IReadOnlyList<CharacterOrbitLayer> Layers {get;}
    public CharacterOrbitDefinition(string localId,string career,string personalSetting,int priority,PublishedResourceRef bundle,
        PublishedResourceRef mask,PublishedResourceRef noise,string shader,
        string mainTexture,string noiseTexture,string time,string intensity,string depth,string coreMode,IEnumerable<CharacterOrbitLayer> layers)
    {
        LocalId=localId;Career=career;PersonalSetting=personalSetting;Priority=priority;Bundle=bundle;Mask=mask;Noise=noise;
        Shader=shader;Bindings=Array.AsReadOnly(new[]{mainTexture,noiseTexture,time,intensity,depth,coreMode});
        Layers=Array.AsReadOnly(layers.ToArray());
    }
}

/// <summary>Available on the presentation service. Equivalent holders share a registration. Updates and withdrawals require its current revision.</summary>
public interface ICharacterOrbitApi
{
    Result<Revision> RegisterCharacterOrbit(CharacterOrbitDefinition definition,Revision? expected=null);
    Result<Unit> WithdrawCharacterOrbit(string localId,Revision expected);
}
