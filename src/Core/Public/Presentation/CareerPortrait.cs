using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

public enum PortraitMode { Image, Live2D }

/// <summary>One instance per model. Offsets use the configured gaze area or the whole canvas, positive right and up.</summary>
public interface IPortraitGaze
{
    string LeftEyeDrawable { get; }
    string RightEyeDrawable { get; }
    (float X, float Y) Evaluate(bool tracking, float offsetX, float offsetY, float idleX, float idleY, float deltaSeconds);
}

/// <summary>Only the career detail in GameEntryUI. A null skin denotes the career provider's original costume.
/// Other providers can declare their own qualified RoleSkin option.
/// Model is a published model3.json with its runtime files as direct, versioned dependencies.</summary>
public sealed class CareerPortraitDefinition
{
    public string Career { get; }
    public string? Skin { get; }
    public PortraitMode Mode { get; }
    public PublishedResourceRef Model { get; }
    public PublishedResourceRef Poster { get; }
    public PublishedResourceRef? Layout { get; }
    public Func<IPortraitGaze>? CreateGaze { get; }

    public CareerPortraitDefinition(string career, string? skin = null, PortraitMode mode = PortraitMode.Image,
        PublishedResourceRef model = default, PublishedResourceRef poster = default,
        PublishedResourceRef? layout = null, Func<IPortraitGaze>? createGaze = null)
    {
        Career = career;
        Skin = skin;
        Mode = mode;
        Model = model;
        Poster = poster;
        Layout = layout;
        CreateGaze = createGaze;
    }
}

/// <summary>Available on IPresentationApi. Skin is a qualified RoleSkin option ID. Without a matching rule Core uses Image.</summary>
public interface ICareerPortraitApi
{
    Result<Revision> RegisterCareerPortrait(CareerPortraitDefinition definition, Revision? expected = null);
    Result<Unit> WithdrawCareerPortrait(string career, string? skin, Revision expected);
}
