using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Difficulties;

/// <summary>On the first original enemy at the selected native map interval, use the host's map die to choose one of the three effects.</summary>
public sealed class BoundaryDifficulty
{
    public string LocalId {get;}
    public string Version {get;}
    public string NativeDifficulty {get;}
    public int EveryLevels {get;}
    public string CardTag {get;}
    public int Cards {get;}
    public int EnemyHealthPercent {get;}
    public BoundaryDifficulty(string localId,string version,string nativeDifficulty,int everyLevels,string cardTag,int cards,
        int enemyHealthPercent)
    {
        LocalId=localId;Version=version;NativeDifficulty=nativeDifficulty;EveryLevels=everyLevels;CardTag=cardTag;Cards=cards;
        EnemyHealthPercent=enemyHealthPercent;
    }
}

public interface IBoundaryDifficultyApi
{
    Result<Revision> RegisterBoundary(BoundaryDifficulty declaration);
    Result<Revision> UpdateBoundary(BoundaryDifficulty declaration,Revision expected);
    Result<Unit> WithdrawBoundary(string localId,Revision expected);
}
