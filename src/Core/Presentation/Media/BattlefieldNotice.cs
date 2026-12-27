using Aura.Core.Combat.Careers;

namespace Aura.Core.Presentation.Media;

// Separate, bounded hand-offs to the HUD and the scenery. A skin swap cannot regenerate a gameplay cue.
internal struct BattlefieldNotice
{
    private string? session;
    private long activation,revision;
    private float deadline;
    private FieldCue waiting;
    internal void RecordScenery(FieldCursor source,FieldCue cue,float now)=>
        Record(source,cue&(FieldCue.Enter|FieldCue.Increase|FieldCue.Applied|FieldCue.Healing|FieldCue.Bonus),now);

    internal void Record(FieldCursor source,FieldCue cue,float now)
    {
        if(session!=source.Session||activation!=source.Activation||now>=deadline)waiting=FieldCue.None;
        else if(revision!=source.Revision)waiting&=FieldCue.Enter;
        session=source.Session;activation=source.Activation;revision=source.Revision;
        if(cue==FieldCue.None)return;
        if((cue&FieldBadgeSchedule.Reactions)!=0)waiting&=~(FieldCue.Enter|FieldBadgeSchedule.Reactions);
        if(waiting==FieldCue.None)deadline=now+1.5f;
        waiting|=cue;
    }
    internal FieldCue Take(FieldCursor source,long current,float now)
    {
        if(session==null||session!=source.Session||activation!=source.Activation||revision!=current||
            revision!=source.Revision||now>=deadline)return FieldCue.None;
        var result=waiting;waiting=FieldCue.None;return result;
    }
}

// Only the badge queues reaction names. The landscape never receives these timed notices.
internal struct FieldBadgeSchedule
{
    internal const FieldCue Reactions=FieldCue.Charged|FieldCue.Bloom|FieldCue.Crystal;
    private FieldCue first,second,third,current;
    private float next;
    internal bool Due(float now)=>first!=FieldCue.None&&now>=next;

    private void Queue(FieldCue reaction,float now)
    {
        if((current==reaction&&now<next)||first==reaction||second==reaction||third==reaction)return;
        if(first==FieldCue.None)first=reaction;
        else if(second==FieldCue.None)second=reaction;
        else third=reaction;
    }

    internal FieldCue Dispatch(FieldCue cue,float now)
    {
        if((cue&FieldCue.Enter)!=0){this=default;next=now+.7f;}
        if((cue&FieldCue.Charged)!=0)Queue(FieldCue.Charged,now);
        if((cue&FieldCue.Bloom)!=0)Queue(FieldCue.Bloom,now);
        if((cue&FieldCue.Crystal)!=0)Queue(FieldCue.Crystal,now);
        cue&=~Reactions;
        if(!Due(now))return cue;
        current=first;first=second;second=third;third=FieldCue.None;next=now+.7f;
        return cue|current;
    }
}
