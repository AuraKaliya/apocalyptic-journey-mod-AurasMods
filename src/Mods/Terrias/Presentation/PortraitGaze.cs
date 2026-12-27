using System;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

// Eye whites follow the face independently of the offsets applied to the irises.
internal sealed class PortraitGaze : IPortraitGaze
{
    public string LeftEyeDrawable { get; }
    public string RightEyeDrawable { get; }
    internal PortraitGaze(string left, string right)
    {
        LeftEyeDrawable = left;
        RightEyeDrawable = right;
    }
    private float x, y, attention;

    public (float X, float Y) Evaluate(bool tracking, float offsetX, float offsetY, float idleX, float idleY, float deltaSeconds)
    {
        float dt = Math.Clamp(deltaSeconds, 0, .1f);
        if (tracking)
        {
            float u = 2.14f * offsetX, v = 1.95f * offsetY;
            float length = Math.Max(1f, (float)Math.Sqrt(u*u + v*v));
            float follow = 1f - (float)Math.Exp(-dt / .072);
            x += (u / length - x) * follow;
            y += (v / length - y) * follow;
        }
        attention += ((tracking ? 1f : 0f) - attention) * (1f - (float)Math.Exp(-dt / (tracking ? .11 : .31)));
        if (!tracking && attention < .001f) attention = x = y = 0;
        return (idleX + (x - idleX) * attention, idleY + (y - idleY) * attention);
    }
}
