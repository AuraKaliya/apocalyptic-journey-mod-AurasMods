using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    public enum CaptureFileState { Reserved, Owned, Released, AwaitingWorld, Consumed }
    public sealed class CompanionCollectionDefinition
    {
        public string LocalId { get; }
        public int Capacity { get; }
        public int CarryCapacity {get;}
        public CompanionCollectionDefinition(string localId,int capacity):this(localId,capacity,0){}
        public CompanionCollectionDefinition(string localId,int capacity,int carryCapacity){LocalId=localId;Capacity=capacity;CarryCapacity=carryCapacity;}
    }
    public sealed class CompanionCollectionRegistration
    {
        public string Collection { get; }
        public int Capacity { get; }
        public int CarryCapacity {get;}
        internal CompanionCollectionRegistration(string id,int capacity,int carryCapacity){Collection=id;Capacity=capacity;CarryCapacity=carryCapacity;}
    }
    public sealed class CapturedIndividual
    {
        public string Id { get; }
        public string Definition { get; }
        public string OriginalCapture { get; }
        /// <summary>The owner file and authoritative target retirement have both been confirmed.</summary>
        public bool IsSettled { get; }
        public Revision Revision { get; }
        public IReadOnlyDictionary<string,int> Training { get; }
        public IReadOnlyDictionary<string,string> Equipment { get; }
        public CapturedForm? OriginalForm {get;}
        public int? OriginalCarrySlot {get;}
        internal CapturedIndividual(string id,string definition,string capture,long revision,IDictionary<string,int> training,IDictionary<string,string> equipment,bool isSettled=true,CapturedForm? form=null,int? slot=null)
        {
            Id=id;Definition=definition;OriginalCapture=capture;Revision=new Revision(revision);IsSettled=isSettled;
            Training=new ReadOnlyDictionary<string,int>(new Dictionary<string,int>(training,StringComparer.Ordinal));
            Equipment=new ReadOnlyDictionary<string,string>(new Dictionary<string,string>(equipment,StringComparer.Ordinal));
            OriginalForm=form;OriginalCarrySlot=slot;
        }
    }
    public sealed class CompanionCollectionSnapshot
    {
        public string Collection { get; }
        public OwnerRef Owner { get; }
        public Revision Revision { get; }
        public int Capacity { get; }
        public int ReservedSlots { get; }
        public IReadOnlyList<CapturedIndividual> Individuals { get; }
        internal CompanionCollectionSnapshot(string collection,OwnerRef owner,long revision,int capacity,int reserved,IEnumerable<CapturedIndividual> individuals)
        {Collection=collection;Owner=owner;Revision=new Revision(revision);Capacity=capacity;ReservedSlots=reserved;Individuals=Array.AsReadOnly(individuals.ToArray());}
    }
    public sealed class CaptureFileEvidence
    {
        public string Capture { get; }
        public string Collection { get; }
        public string TargetGeneration { get; }
        public string Individual { get; }
        public OwnerRef Owner { get; }
        public CaptureFileState State { get; }
        public Revision FileRevision { get; }
        internal CaptureFileEvidence(string capture,string collection,string target,string individual,OwnerRef owner,CaptureFileState state,long revision)
        {Capture=capture;Collection=collection;TargetGeneration=target;Individual=individual;Owner=owner;State=state;FileRevision=new Revision(revision);}
    }
    public interface ICompanionCollectionApi
    {
        Result<CompanionCollectionRegistration> RegisterCollection(CompanionCollectionDefinition definition);
        Result<Unit> WithdrawCollection(CompanionCollectionRegistration registration);
        Result<CompanionCollectionSnapshot> GetCollection(string qualifiedCollection);
        Result<CapturedIndividual> GetIndividual(string collection,string individualId);
        Result<CaptureFileEvidence> GetCaptureEvidence(string collection,string capture);
    }
}
