#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    public enum ModeSection { Opening,Map,Node,Shop,Event,BattleReward,Ending }
    public enum ModeBehavior { Inherit,Modify,Replace }
    public enum StartSlot { Career,Familiar,Deck,Relics }
    public sealed class ModeSectionSpec
    {
        public ModeSection Section {get;}
        public ModeBehavior Behavior {get;}
        public string? Handler {get;}
        public string? ResultOwner {get;}
        public string? Compensation {get;}
        public ModeSectionSpec(ModeSection section,ModeBehavior behavior,string? handler=null,string? resultOwner=null,string? compensation=null)
        {Section=section;Behavior=behavior;Handler=handler;ResultOwner=resultOwner;Compensation=compensation;}
    }
    public sealed class StartOption
    {
        public string Id {get;}
        public IReadOnlyList<string> Definitions {get;}
        public int Weight {get;}
        public StartOption(string id,IEnumerable<string> definitions,int weight=1)
        {Id=id;Definitions=Array.AsReadOnly((definitions??Array.Empty<string>()).ToArray());Weight=weight;}
    }
    public sealed class StartField
    {
        public StartSlot Slot {get;}
        public bool PlayerMayChoose {get;}
        public bool Required {get;}
        public string? DefaultOption {get;}
        public bool DrawIfUnselected {get;}
        public ModeBehavior Behavior {get;}
        public IReadOnlyList<StartOption> Options {get;}
        public StartField(StartSlot slot,IEnumerable<StartOption> options,bool playerMayChoose=true,bool required=true,string? defaultOption=null,
            bool drawIfUnselected=false,ModeBehavior behavior=ModeBehavior.Replace)
        {Slot=slot;PlayerMayChoose=playerMayChoose;Required=required;DefaultOption=defaultOption;DrawIfUnselected=drawIfUnselected;Behavior=behavior;
         Options=Array.AsReadOnly((options??Array.Empty<StartOption>()).ToArray());}
    }
    public sealed class LegacyModeSave
    {
        public string NamePrefix {get;}
        public string Marker {get;}
        public LegacyModeSave(string namePrefix,string marker){NamePrefix=namePrefix;Marker=marker;}
    }
    public sealed partial class ModeSpec
    {
        public string LocalId {get;}
        public string Title {get;}
        public string BaseMode {get;}
        public IReadOnlyList<ModeSectionSpec> Sections {get;}
        public IReadOnlyList<StartField> StartFields {get;}
        public ModeRoute? Route {get;}
        public LegacyModeSave? LegacySave {get;private set;}
        public ModeSpec WithLegacySave(LegacyModeSave legacy){var copy=(ModeSpec)MemberwiseClone();copy.LegacySave=legacy;return copy;}
        /// <summary>Explicit opt-ins for provider-owned map controls. Empty leaves optional extensions hidden.</summary>
        public IReadOnlyList<string> MapFeatures {get;private set;}=Array.Empty<string>();
        public string EvacuationIcon {get;private set;}="";
        public ModeSpec WithMapControls(IEnumerable<string> features,string evacuationIcon="")
        {
            var copy=(ModeSpec)MemberwiseClone();
            copy.MapFeatures=Array.AsReadOnly(features.Distinct(StringComparer.Ordinal).OrderBy(f=>f,StringComparer.Ordinal).ToArray());
            copy.EvacuationIcon=evacuationIcon??"";
            return copy;
        }
        public int MenuOrder {get;private set;}=100;
        public GuiText? MenuTitle {get;private set;}
        public GuiText? MenuDescription {get;private set;}
        public ModeSpec WithMenuText(GuiText title,GuiText description)
        {var copy=(ModeSpec)MemberwiseClone();copy.MenuTitle=title;copy.MenuDescription=description;return copy;}
        public ModeSpec WithMenuOrder(int order)
        {var copy=(ModeSpec)MemberwiseClone();copy.MenuOrder=order;return copy;}
        public OpeningPreparation? Preparation { get; private set; }
        public ModeSpec WithPreparation(OpeningPreparation rules)
        {var copy=(ModeSpec)MemberwiseClone();copy.Preparation=rules;return copy;}
        public ModeSpec(string localId,string title,string baseMode,IEnumerable<ModeSectionSpec> sections,IEnumerable<StartField>? startFields=null)
            : this(localId,title,baseMode,sections,startFields,null) { }
        public ModeSpec(string localId,string title,string baseMode,IEnumerable<ModeSectionSpec> sections,IEnumerable<StartField>? startFields,ModeRoute? route)
        {LocalId=localId;Title=title;BaseMode=baseMode;Sections=Array.AsReadOnly((sections??Array.Empty<ModeSectionSpec>()).ToArray());
         StartFields=Array.AsReadOnly((startFields??Array.Empty<StartField>()).ToArray());Route=route;}

        [RegistrationConstructor]
        private ModeSpec(string localId,string title,string baseMode,IEnumerable<ModeSectionSpec> sections,
            IEnumerable<StartField>? startFields,ModeRoute? route,OpeningPreparation? preparation,ModeBattleRules? battleRules,
            ModeExpedition? expedition,int? menuOrder=null,LegacyModeSave? legacySave=null,IEnumerable<string>? mapFeatures=null,string? evacuationIcon=null,
            GuiText? menuTitle=null,GuiText? menuDescription=null) : this(localId,title,baseMode,sections,startFields,route)
        {Preparation=preparation;BattleRules=battleRules;Expedition=expedition;MenuOrder=menuOrder??100;LegacySave=legacySave;
         MenuTitle=menuTitle;MenuDescription=menuDescription;
         MapFeatures=Array.AsReadOnly((mapFeatures??Array.Empty<string>()).ToArray());EvacuationIcon=evacuationIcon??"";}
    }
    public sealed partial class ModePlan
    {
        public string ModeId {get;}
        public string Provider {get;}
        public ModeSpec Spec {get;}
        public Revision Revision {get;}
        /// <summary>The original host or another MOD owns preparation and departure for this unregistered mode.</summary>
        public bool IsExternal {get;}
        internal ModePlan(string id,string provider,ModeSpec spec,Revision revision,bool external=false)
        {ModeId=id;Provider=provider;Spec=spec;Revision=revision;IsExternal=external;}
        public ModeSectionSpec Section(ModeSection section)=>Spec.Sections.FirstOrDefault(s=>s.Section==section)??new ModeSectionSpec(section,ModeBehavior.Inherit);
    }
    public sealed class StartOptionSnapshot
    {
        public ScopeRef Scope {get;}
        public OwnerRef Player {get;}
        public ModePlan Mode {get;}
        public Revision Revision {get;}
        public IReadOnlyDictionary<StartSlot,string> Selected {get;}
        public bool Locked {get;}
        internal StartOptionSnapshot(ScopeRef scope,OwnerRef owner,ModePlan mode,Revision version,IDictionary<StartSlot,string> selected,bool locked)
        {Scope=scope;Player=owner;Mode=mode;Revision=version;Selected=new System.Collections.ObjectModel.ReadOnlyDictionary<StartSlot,string>(new Dictionary<StartSlot,string>(selected));Locked=locked;}
    }
    public sealed class StartResult
    {
        public string ModeId {get;}
        public OwnerRef Player {get;}
        public bool ReusedSave {get;}
        public string Career {get;}
        public string? Familiar {get;}
        public IReadOnlyList<string> Cards {get;}
        public IReadOnlyList<string> Relics {get;}
        public string ActionId {get;}
        internal StartResult(string mode,OwnerRef owner,bool reused,string career,string? familiar,IEnumerable<string> cards,IEnumerable<string> relics,string actionId)
        {ModeId=mode;Player=owner;ReusedSave=reused;Career=career;Familiar=familiar;Cards=Array.AsReadOnly(cards.ToArray());Relics=Array.AsReadOnly(relics.ToArray());ActionId=actionId;}
    }
    public sealed class ModeDispatch
    {
        public ModePlan Mode {get;}
        public ModeSection Section {get;}
        public string Method {get;}
        public string? NodeType {get;}
        public string? NodeId {get;}
        internal ModeDispatch(ModePlan mode,ModeSection section,string method,string? nodeType,string? id)
        {Mode=mode;Section=section;Method=method;NodeType=nodeType;NodeId=id;}
    }
    public sealed class ModeDecision
    {
        public bool CallBase {get;}
        public string? NodeType {get;}
        public string? NodeId {get;}
        public bool? Terminal {get;}
        public ModeDecision(bool callBase=true,string? nodeType=null,string? nodeId=null,bool? terminal=null)
        {CallBase=callBase;NodeType=nodeType;NodeId=nodeId;Terminal=terminal;}
    }
    public sealed class StartChanges
    {
        public IReadOnlyDictionary<StartSlot,string> Choices {get;}
        public StartChanges(IDictionary<StartSlot,string> choices)
        {Choices=new System.Collections.ObjectModel.ReadOnlyDictionary<StartSlot,string>(new Dictionary<StartSlot,string>(choices??new Dictionary<StartSlot,string>()));}
    }
    public static class AdventureModePoints
    {
        internal sealed class Declaration
        {
            public string Provider {get;}
            public ModeSpec Spec {get;}
            public Declaration(string provider,ModeSpec spec){Provider=provider;Spec=spec;}
        }
        internal static readonly ListPoint<Declaration> Catalog=new ListPoint<Declaration>("Adventure.Modes");
        internal static readonly TransformPoint<ModeDispatch,ModeDecision> Dispatch=new TransformPoint<ModeDispatch,ModeDecision>("Adventure.ModeDispatch");
        public static readonly TransformPoint<StartOptionSnapshot,StartChanges> Prepare=new TransformPoint<StartOptionSnapshot,StartChanges>("Adventure.StartInput");
        public static readonly AppendPoint<StartResult> Started=new AppendPoint<StartResult>("Adventure.Started");
        internal static RegistrationPoint[] All=>new RegistrationPoint[]{Catalog,Dispatch,Prepare,Started,ModeEncounterPoints.Act};
    }
    public interface IAdventureModeApi
    {
        Result<RegistrationHandle> RegisterMode(ScopeRef scope,ModeSpec spec);
        Result<RegistrationHandle> UpdateMode(RegistrationHandle handle,Revision expected,ModeSpec spec);
        Result<Unit> UnregisterMode(RegistrationHandle handle,Revision expected);
        Result<RegistrationHandle> RegisterModeHandler(ScopeRef scope,string id,string semanticVersion,Func<ModeDispatch,Result<ModeDecision>> handler);
        Result<IReadOnlyList<ModePlan>> ListModes(ScopeRef scope);
        Result<ModePlan> GetModePlan(ScopeRef scope);
        Result<StartOptionSnapshot> GetStartOptions(ScopeRef scope,OwnerRef player);
        Result<StepId> SetStartChoice(IStagingContext stage,OwnerRef player,Revision expected,StartSlot slot,string option);
        Result<NetworkTicket> RequestStartChoice(ScopeRef scope,Revision expected,StartSlot slot,string option,string intentId);
        Result<StartResult> GetStartResult(ScopeRef scope,OwnerRef player);
    }
}
