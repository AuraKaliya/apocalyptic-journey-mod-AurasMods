using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCollectionService
    {
        private readonly ScopeCatalog scopes;
        private readonly OperationCoordinator operations;
        private readonly ISystemFileApi document;
        private readonly IOperationApi storageOperations;
        private readonly Dictionary<string,Definition> definitions=new Dictionary<string,Definition>(StringComparer.Ordinal);
        private readonly SessionAccess storage;private CompanionCollectionFile? file;private OwnerRef? player;private bool closed;
        private sealed class Definition
        {internal readonly CompanionCollectionRegistration Handle;internal int Capacity=>Handle.Capacity;internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();internal Definition(string id,int capacity,int carry)=>Handle=new CompanionCollectionRegistration(id,capacity,carry);}
        internal CompanionCollectionService(ScopeCatalog scopes,SystemFileStore files,OperationCoordinator operations,Action<string> log)
        {
            this.scopes=scopes;this.operations=operations;storage=new SessionAccess(scopes,"Core/Companions","Collection",log);
            document=files.Bind(storage);var schema=CompanionCollectionFile.Register(document);if(!schema.IsSuccess)throw new InvalidOperationException(schema.Error.Message);
            storageOperations=operations.Bind(storage);
        }
        internal ICompanionCollectionApi Bind(SessionAccess owner)=>new Api(this,owner);
        private Result<CompanionCollectionFile> Open(OwnerRef expected)
        {
            if(closed||!scopes.ProfileReady||!scopes.LocalPlayer.Equals(expected)||expected.Kind!=OwnerKind.Player)
                return Result<CompanionCollectionFile>.Failure(CoreErrorCode.NotAuthorized,"The active local player does not own this collection.");
            if(!player.Equals(expected)||file==null){player=expected;file=new CompanionCollectionFile(expected,document,storageOperations);}
            file.BirthInventory=BirthInventory;file.RestorePending=RestorePending;
            return Result<CompanionCollectionFile>.Success(file);
        }
        internal void RecoverProfile(){if(!closed)operations.RecoverAuthorized(storage);}
        internal void Close(){closed=true;storage.Close();file=null;definitions.Clear();}
        internal Result<CaptureFileEvidence> Reserve(OwnerRef owner,string collection,string capture,string target,string species,Revision revision)
        {
            var local=Open(owner);if(!local.IsSuccess)return Result<CaptureFileEvidence>.Failure(local.Error);
            if(!definitions.TryGetValue(collection,out var definition))return Result<CaptureFileEvidence>.Failure(CoreErrorCode.SourceUnavailable,"The collection provider is absent.");
            PrepareRoster?.Invoke(collection);
            return local.Value.Reserve(collection,definition.Capacity,capture,target,species,revision);
        }
        internal Result<CaptureFileEvidence> ApplyDecision(OwnerRef owner,string collection,string capture,string target,string species,bool passed)
        {
            var local=Open(owner);if(!local.IsSuccess)return Result<CaptureFileEvidence>.Failure(local.Error);
            return passed?local.Value.Confirm(collection,capture,target,species):local.Value.Release(collection,capture,target,species);
        }
        internal Func<string,string,string,Newtonsoft.Json.Linq.JObject?>? BirthInventory;
        internal Action<string,Newtonsoft.Json.Linq.JObject,long,string?>? RestorePending;
        internal Func<string,Result<Unit>>? PrepareRoster;
        internal Result<CompanionCollectionFile> RosterFile(OwnerRef who)=>Open(who);
        internal int Capacity(string collection)=>definitions.TryGetValue(collection,out var d)?d.Capacity:0;
        internal bool Declared(string collection)=>definitions.ContainsKey(collection);
        internal bool Holds(SessionAccess owner,CompanionCollectionRegistration handle)=>
            definitions.TryGetValue(handle.Collection,out var d)&&d.Handle==handle&&d.Holders.Contains(owner);
        internal Action<SessionAccess,CompanionCollectionRegistration>? Withdrawn;
        private void ReleaseHolder(SessionAccess owner,Definition item)
        {
            if(!item.Holders.Remove(owner))return;
            string id=item.Handle.Collection;
            if(item.Holders.Count==0&&definitions.TryGetValue(id,out var current)&&current==item)definitions.Remove(id);
            Withdrawn?.Invoke(owner,item.Handle);
        }
        internal int CarryCapacity(string collection)=>definitions.TryGetValue(collection,out var d)?d.Handle.CarryCapacity:0;
        internal Result<CaptureFileEvidence> PrepareIndividual(OwnerRef owner,string collection,string capture,string target,string species)
        {
            var local=Open(owner);return local.IsSuccess?local.Value.PrepareIndividual(collection,capture,target,species):Result<CaptureFileEvidence>.Failure(local.Error);
        }
        internal Result<CaptureFileEvidence> PrepareIndividual(OwnerRef owner,CaptureOrder row)
        {var f=Open(owner);return f.IsSuccess?f.Value.PrepareIndividual(row):Result<CaptureFileEvidence>.Failure(f.Error);}
        internal Result<CaptureFileEvidence> CompleteSettlement(OwnerRef owner,CaptureOrder row)
        {var f=Open(owner);return f.IsSuccess?f.Value.Settle(row):Result<CaptureFileEvidence>.Failure(f.Error);}
        internal Result<CaptureFileEvidence> CompleteSettlement(OwnerRef owner,string collection,string capture,string target,string species)
        {
            var local=Open(owner);return local.IsSuccess?local.Value.Settle(collection,capture,target,species):Result<CaptureFileEvidence>.Failure(local.Error);
        }
        internal Result<CaptureFileEvidence> SuspendSettlement(OwnerRef owner,string collection,string capture,string target,string species)
        {
            var local=Open(owner);return local.IsSuccess?local.Value.Suspend(collection,capture,target,species):Result<CaptureFileEvidence>.Failure(local.Error);
        }
        private sealed class Api:ICompanionCollectionApi
        {
            private readonly CompanionCollectionService service;private readonly SessionAccess actor;
            internal Api(CompanionCollectionService service,SessionAccess actor){this.service=service;this.actor=actor;}
            public Result<CompanionCollectionRegistration> RegisterCollection(CompanionCollectionDefinition definition)
            {
                var control=actor.CheckContentControl();if(!control.IsSuccess)return Result<CompanionCollectionRegistration>.Failure(control.Error);
                if(definition==null||string.IsNullOrWhiteSpace(definition.LocalId)||definition.LocalId.Length>100||definition.LocalId.IndexOfAny(new[]{'/','\\'})>=0||definition.LocalId.Any(char.IsControl)||definition.Capacity<0||
                    definition.CarryCapacity<0||definition.CarryCapacity>128||definition.CarryCapacity>definition.Capacity)
                    return Result<CompanionCollectionRegistration>.Failure(CoreErrorCode.InvalidInput,"A named collection and a nonnegative capacity are required.");
                var id=actor.Provider.Value+"/"+definition.LocalId;
                if(service.definitions.TryGetValue(id,out var prior)&&(prior.Capacity!=definition.Capacity||prior.Handle.CarryCapacity!=definition.CarryCapacity))return Result<CompanionCollectionRegistration>.Failure(CoreErrorCode.Conflict,"The capacity differs from the active declaration.");
                if(prior==null){prior=new Definition(id,definition.Capacity,definition.CarryCapacity);service.definitions.Add(id,prior);}
                if(prior.Holders.Add(actor))actor.OnClose(()=>service.ReleaseHolder(actor,prior));
                return Result<CompanionCollectionRegistration>.Success(prior.Handle);
            }
            public Result<Unit> WithdrawCollection(CompanionCollectionRegistration registration)
            {
                var check=actor.CheckControl();if(!check.IsSuccess)return check;
                if(registration==null||!service.definitions.TryGetValue(registration.Collection,out var item)||!ReferenceEquals(item.Handle,registration)||!item.Holders.Contains(actor))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Only an active holder can withdraw its registration.");
                service.ReleaseHolder(actor,item);return Result<Unit>.Success(Unit.Value);
            }
            public Result<CompanionCollectionSnapshot> GetCollection(string id)
            {
                var health=actor.CheckRead(actor.Runtime);if(!health.IsSuccess)return Result<CompanionCollectionSnapshot>.Failure(health.Error);
                var local=service.Open(actor.LocalPlayer);if(!local.IsSuccess)return Result<CompanionCollectionSnapshot>.Failure(local.Error);
                service.PrepareRoster?.Invoke(id);
                return local.Value.Read(id,service.definitions.TryGetValue(id,out var spec)?spec.Capacity:0);
            }
            public Result<CapturedIndividual> GetIndividual(string collection,string individualId)
            {
                var result=GetCollection(collection);if(!result.IsSuccess)return Result<CapturedIndividual>.Failure(result.Error);
                var found=result.Value.Individuals.SingleOrDefault(i=>i.Id==individualId);return found==null?Result<CapturedIndividual>.Failure(CoreErrorCode.SourceUnavailable,"Unknown individual."):Result<CapturedIndividual>.Success(found);
            }
            public Result<CaptureFileEvidence> GetCaptureEvidence(string collection,string capture)
            {
                var health=actor.CheckRead(actor.Runtime);if(!health.IsSuccess)return Result<CaptureFileEvidence>.Failure(health.Error);
                var local=service.Open(actor.LocalPlayer);return local.IsSuccess?local.Value.Evidence(collection,capture):Result<CaptureFileEvidence>.Failure(local.Error);
            }
        }
    }
}
