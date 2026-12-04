using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Hosting
{
    public sealed class BattleOpening
    {
        public string LevelId { get; }
        public ScopeRef Adventure { get; }
        internal BattleOpening(string levelId, ScopeRef adventure) { LevelId = levelId; Adventure = adventure; }
    }

    /// <summary>Adds a tag to the Core battle descriptor before its first snapshot is published.</summary>
    public readonly struct BattleAnnotation
    {
        public string Tag { get; }
        public BattleAnnotation(string tag) => Tag = tag;
    }

    public static class CoreLifecyclePoints
    {
        public static readonly TransformPoint<BattleOpening, BattleAnnotation> BeforeBattleOpen =
            new TransformPoint<BattleOpening, BattleAnnotation>("Hosting.BeforeBattleOpen");
        public static readonly AppendPoint<ScopeChange> AfterOpen = new AppendPoint<ScopeChange>("Hosting.AfterOpen");
        public static readonly AppendPoint<ScopeChange> AfterClose = new AppendPoint<ScopeChange>("Hosting.AfterClose");
    }
}
