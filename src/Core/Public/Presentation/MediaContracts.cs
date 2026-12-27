using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation
{
    public enum PresentationSlot { RoleSkin, CardArtwork, CardFrame, BattleMusic, CardSound, Voice, SkillScene, CardScene, MealScene, RouteStory, ModeCover, ModeHighlight, BattlefieldBackdrop, MapNodeArtwork, BlessingIcon, BuffIcon, EnemyDictionaryIcon, CardMaterial, GuiEntryIcon, LowHealthScene }
    /// <summary>Declaration-level multiplayer sync policy on a presentation asset or definition.</summary>
    public enum PresentationSyncPolicy { Inherit, Local, Shareable }
    /// <summary>Slot-level sync configuration policy controlled by Core defaults and AuraTools field overrides.</summary>
    public enum PresentationSlotSyncPolicy { Local, Shareable, FollowDeclaration }
    public enum BattlefieldMotif { None, Embers, Petals, Stars }
    /// <summary>A light on the distant layer. Thresholds follow the authoritative stack count.</summary>
    public sealed class BattlefieldGlow
    {
        public int X {get;}
        public int Y {get;}
        public int Start {get;}
        public int Flare {get;}
        public int Peak {get;}
        public BattlefieldGlow(int x,int y,int start,int flare,int peak)
        {X=x;Y=y;Start=start;Flare=flare;Peak=peak;}
    }
    /// <summary>Localized captions for the three field reactions in the shared element program.</summary>
    public sealed class BattlefieldReactions
    {
        public GuiText Charged {get;}
        public GuiText Bloom {get;}
        public GuiText Crystal {get;}
        public BattlefieldReactions(GuiText charged,GuiText bloom,GuiText crystal)
        {Charged=charged;Bloom=bloom;Crystal=crystal;}
    }
    /// <summary>Fixed status for the shared rule, independent of personal scenery and optional geometry.</summary>
    public sealed class BattlefieldStatus
    {
        public PublishedResourceRef Emblem {get;}
        public GuiText Title {get;}
        /// <summary>Up to three lines. {n}, {percent}, {bonus} use the active rule's stacks, heal percentage and cap bonus.</summary>
        public GuiText Description {get;}
        public GuiText? MaximumDescription {get;}
        public string Color {get;}
        public BattlefieldReactions? Reactions {get;}
        public BattlefieldStatus(PublishedResourceRef emblem,GuiText title,GuiText description,string color,GuiText? maximumDescription=null,BattlefieldReactions? reactions=null)
        {Emblem=emblem;Title=title;Description=description;Color=color;MaximumDescription=maximumDescription;Reactions=reactions;}
    }
    /// <summary>Anchor on the standing plane or along a foreground edge in design pixels.</summary>
    public sealed class BattlefieldDetail
    {
        public int X {get;}
        public int Y {get;}
        public int Size {get;}
        public BattlefieldDetail(int x,int y,int size){X=x;Y=y;Size=size;}
    }

    /// <summary>One private scenery sheet. Coordinates use the 1600 x 900 design surface.</summary>
    public sealed class BattlefieldLayers
    {
        public PublishedResourceRef Atlas {get;}
        public int GroundRow {get;}
        public BattlefieldGlow? Glow {get;}
        public bool ReflectiveFloor {get;}
        public IReadOnlyList<int> MarkCenters {get;}
        public IReadOnlyList<BattlefieldDetail> Details {get;private set;}=Array.Empty<BattlefieldDetail>();
        /// <summary>Petal fields open their water flowers in order. Star fields suspend the foreground fragments.</summary>
        public static BattlefieldLayers Water(PublishedResourceRef atlas,int groundRow,IEnumerable<BattlefieldDetail> anchors)
        {
            var details=anchors?.ToArray()??throw new ArgumentNullException(nameof(anchors));
            if(details.Length==0)throw new ArgumentException("Water scenes need at least one detail.",nameof(anchors));
            return new BattlefieldLayers(atlas,groundRow,Array.Empty<int>(),reflectiveFloor:true)
                {Details=Array.AsReadOnly(details)};
        }
        public BattlefieldLayers(PublishedResourceRef atlas,int groundRow,IEnumerable<int> markCenters,
            BattlefieldGlow? glow=null,bool reflectiveFloor=false)
        {
            Atlas=atlas;GroundRow=groundRow;Glow=glow;ReflectiveFloor=reflectiveFloor;
            MarkCenters=Array.AsReadOnly(markCenters.ToArray());
        }
    }
    /// <summary>Optional colors, geometry and particle limit attached to an individual published battlefield image.</summary>
    public sealed class BattlefieldAtmosphere
    {
        public BattlefieldMotif Motif {get;}
        public string PrimaryColor {get;}
        public string AccentColor {get;}
        public int ParticleCount {get;}
        public BattlefieldLayers? Layers {get;private set;}
        public BattlefieldStatus? Status {get;private set;}
        public BattlefieldAtmosphere WithStatus(BattlefieldStatus status)=>
            new BattlefieldAtmosphere(Motif,PrimaryColor,AccentColor,ParticleCount){Layers=Layers,Status=status??throw new ArgumentNullException(nameof(status))};
        public BattlefieldAtmosphere WithLayers(BattlefieldLayers layers)=>
            new BattlefieldAtmosphere(Motif,PrimaryColor,AccentColor,ParticleCount){Status=Status,Layers=layers??throw new ArgumentNullException(nameof(layers))};
        public BattlefieldAtmosphere(BattlefieldMotif motif,string primaryColor,string accentColor,int particleCount)
        {Motif=motif;PrimaryColor=primaryColor;AccentColor=accentColor;ParticleCount=particleCount;}
    }
    public enum PresentationAudience { Personal, Unified }
    public enum StoryRelease { Immediate, AfterAudienceFinishes }
    public enum PresentationStatus { Checking, Loading, Playing, Completed, Skipped, Interrupted }
    public enum PresentationStepStatus { Waiting, Submitted, Cancelled, Failed }
    public enum PresentationSource { Player, Provider, Native, Unavailable }
    public static class PresentationAssets
    {
        private const string ScoreAddress="game:music/";
        /// <summary>Recognize a canonical reference without accessing the host or loading a clip.</summary>
        public static bool TryNativeMusic(string? value,out string list,out int index)
        {
            list="";index=-1;
            if(value==null||!value.StartsWith(ScoreAddress,StringComparison.Ordinal))return false;
            int split=value.IndexOf('/',ScoreAddress.Length);
            if(split<=ScoreAddress.Length||!int.TryParse(value.Substring(split+1),NumberStyles.None,CultureInfo.InvariantCulture,out int track))return false;
            string name=value.Substring(ScoreAddress.Length,split-ScoreAddress.Length);
            try { if(NativeMusic(name,track)!=value||name!=name.Trim()||System.IO.Path.HasExtension(name))return false; }
            catch(ArgumentException) { return false; }
            list=name;index=track;return true;
        }
        public static string NativeMusic(string list,int index)
        {
            if(string.IsNullOrWhiteSpace(list)||list.Length>120||list.Any(c=>char.IsControl(c)||c=='/'||c=='\\'||c==':')||list=="."||list==".."||index<0)
                throw new ArgumentException("A native music list name and positive or zero track index are required.");
            return ScoreAddress+list+"/"+index.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>A provider-owned visual or audio option. Subject "*" matches all subjects in this slot.</summary>
    public sealed class PresentationDefinition
    {
        public string LocalId {get;}
        public string Title {get;}
        public PresentationSlot Slot {get;}
        public string Subject {get;}
        public string Resource {get;}
        public bool IsDefault {get;}
        public int Priority {get;}
        public double Seconds {get;}
        public bool OrderedFallbacks {get;private set;}
        /// <summary>Only the local career detail may use this costume's poster or model.</summary>
        public bool CareerPortraitOnly {get;private set;}
        public RoleSkinArtwork? LocalArtwork {get;private set;}
        internal bool LocalCostume=>CareerPortraitOnly||LocalArtwork!=null;
        /// <summary>Use separate local images and optional motion tracks alongside a named career portrait.</summary>
        public PresentationDefinition WithLocalRoleArtwork(RoleSkinArtwork artwork)
        {
            var copy=(PresentationDefinition)MemberwiseClone();
            copy.LocalArtwork=artwork??throw new ArgumentNullException(nameof(artwork));
            copy.SyncPolicy=PresentationSyncPolicy.Local;
            return copy;
        }
        /// <summary>Bind a RoleSkin to the matching named career portrait. Resource must be its poster.</summary>
        public PresentationDefinition ForCareerPortraitOnly()
        {
            var copy=(PresentationDefinition)MemberwiseClone();
            copy.CareerPortraitOnly=true;
            copy.SyncPolicy=PresentationSyncPolicy.Local;
            return copy;
        }
        /// <summary>Optional reduced-motion take of this skill. Both takes use the same still fallback.</summary>
        public string? ReducedMotionResource {get;private set;}
        public PresentationDefinition WithReducedMotion(string resource)
        {
            var copy=(PresentationDefinition)MemberwiseClone();
            copy.ReducedMotionResource=resource??throw new ArgumentNullException(nameof(resource));
            return copy;
        }
        public IReadOnlyList<string> AlternativeResources {get;private set;}=Array.Empty<string>();
        public BattlefieldAtmosphere? Atmosphere {get;private set;}
        public CardFrameTheme? CardFrame {get;private set;}
        public CardMaterialStyle? CardMaterial {get;private set;}
        public IReadOnlyList<string> FollowingFrames {get;private set;}=Array.Empty<string>();
        public double FrameSeconds {get;private set;}
        public IReadOnlyList<RoleAnimationTrack> RoleAnimations {get;private set;}=Array.Empty<RoleAnimationTrack>();
        public PresentationSyncPolicy SyncPolicy {get;private set;}
        public PresentationDefinition(string localId,string title,PresentationSlot slot,string subject,string resource,
            bool isDefault=false,int priority=0,double seconds=3)
        {LocalId=localId;Title=title;Slot=slot;Subject=subject;Resource=resource;IsDefault=isDefault;Priority=priority;Seconds=seconds;}
        /// <summary>Equally eligible released takes for the same selection. A personal occurrence freezes one take and falls back to the others if unavailable.</summary>
        public PresentationDefinition WithAlternatives(params string[] alternatives)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,AlternativeResources=Array.AsReadOnly((alternatives??Array.Empty<string>()).ToArray()),Atmosphere=Atmosphere,FollowingFrames=FollowingFrames,FrameSeconds=FrameSeconds,CardFrame=CardFrame,CardMaterial=CardMaterial,RoleAnimations=RoleAnimations,SyncPolicy=SyncPolicy};
        /// <summary>Use the primary first. Subsequent resources are recovery steps, never independent choices.</summary>
        public PresentationDefinition WithFallbacks(params string[] fallbacks)
        {
            var copy=WithAlternatives(fallbacks);
            copy.OrderedFallbacks=true;
            return copy;
        }
        public PresentationDefinition WithAtmosphere(BattlefieldAtmosphere atmosphere)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=atmosphere,FollowingFrames=FollowingFrames,FrameSeconds=FrameSeconds,CardFrame=CardFrame,CardMaterial=CardMaterial,RoleAnimations=RoleAnimations,SyncPolicy=SyncPolicy};
        /// <summary>The original Resource is frame zero. Following frames are ordered image addresses, including intentional repetitions. An incomplete sequence falls back as a unit.</summary>
        public PresentationDefinition WithIconFrames(double frameSeconds,params string[] followingFrames)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=Atmosphere,FrameSeconds=frameSeconds,FollowingFrames=Array.AsReadOnly((followingFrames??Array.Empty<string>()).ToArray()),CardFrame=CardFrame,CardMaterial=CardMaterial,RoleAnimations=RoleAnimations,SyncPolicy=SyncPolicy};
        public PresentationDefinition WithRoleAnimations(params RoleAnimationTrack[] tracks)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=Atmosphere,FrameSeconds=FrameSeconds,FollowingFrames=FollowingFrames,RoleAnimations=Array.AsReadOnly((tracks??Array.Empty<RoleAnimationTrack>()).ToArray()),CardFrame=CardFrame,CardMaterial=CardMaterial,SyncPolicy=SyncPolicy};
        public PresentationDefinition WithCardFrame(CardFrameTheme theme)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=Atmosphere,FrameSeconds=FrameSeconds,FollowingFrames=FollowingFrames,CardFrame=theme,CardMaterial=CardMaterial,RoleAnimations=RoleAnimations,SyncPolicy=SyncPolicy};
        public PresentationDefinition WithCardMaterial(CardMaterialStyle style)=>new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=Atmosphere,FrameSeconds=FrameSeconds,FollowingFrames=FollowingFrames,CardFrame=CardFrame,CardMaterial=style,RoleAnimations=RoleAnimations,SyncPolicy=SyncPolicy};
        /// <summary>Declare whether this presentation may be shared with other players in a room or stays local.</summary>
        public PresentationDefinition WithSyncPolicy(PresentationSyncPolicy policy)
        {
            if(!Enum.IsDefined(typeof(PresentationSyncPolicy),policy))
                throw new ArgumentException("Invalid presentation sync policy.",nameof(policy));
            return new PresentationDefinition(LocalId,Title,Slot,Subject,Resource,IsDefault,Priority,Seconds)
            {
                LocalArtwork=LocalArtwork,CareerPortraitOnly=CareerPortraitOnly,ReducedMotionResource=ReducedMotionResource,OrderedFallbacks=OrderedFallbacks,AlternativeResources=AlternativeResources,Atmosphere=Atmosphere,
                FrameSeconds=FrameSeconds,FollowingFrames=FollowingFrames,CardFrame=CardFrame,CardMaterial=CardMaterial,
                RoleAnimations=RoleAnimations,SyncPolicy=policy
            };
        }
    }
    public enum OriginalSkillCompletion { SelectedDeckCardEnteredHand, HandCardTransformed }
    public static class PresentationSubjects
    {
        private const string Prefix="role-event/";
        public static string Selection(string career)=>Prefix+career+"/selection";
        public static string LowHealth(string career)=>Prefix+career+"/low-health";
        public static string Victory(string career)=>Prefix+career+"/victory";
        public static string SkillVoice(string skill)=>Prefix+"skill/"+skill;
        /// <summary>Personal career skill scene confirmed by the original physical hand change.</summary>
        public static string CareerSkill(string career,string skill,OriginalSkillCompletion completed)
            =>"role-skill/"+career+"/"+skill+"/"+completed;
        private const string MealPrefix="role-meal/";
        public static string Meal(string career)=>MealPrefix+career;
        private const string LowHealthScenePrefix="role-low-health/";
        public static string LowHealthScene(string career)=>LowHealthScenePrefix+career;
        internal static string? CareerFor(PresentationSlot slot,string subject)=>slot switch
        {
            PresentationSlot.RoleSkin=>subject,
            PresentationSlot.MealScene when subject.StartsWith(MealPrefix,StringComparison.Ordinal)=>subject.Substring(MealPrefix.Length),
            PresentationSlot.LowHealthScene=>subject.StartsWith(LowHealthScenePrefix,StringComparison.Ordinal)?subject.Substring(LowHealthScenePrefix.Length):subject,
            _=>null
        };
        internal static bool TryVoiceEvent(string subject,string? language,out string career,out string suffix)
        {
            career=suffix="";
            if(!subject.StartsWith(Prefix,StringComparison.Ordinal))return false;
            var end=subject.LastIndexOf('/');
            if(end<=Prefix.Length)return false;
            var id=subject.Substring(Prefix.Length,end-Prefix.Length);
            var label=subject==Selection(id)?new GUI.GuiText("选中","選取","Selection","選択"):
                subject==LowHealth(id)?new GUI.GuiText("低血量","低血量","Low health","低HP"):
                subject==Victory(id)?new GUI.GuiText("胜利","勝利","Victory","勝利"):null;
            if(label==null||id=="skill")return false;
            career=id;suffix=" · "+label.Resolve(language);
            return true;
        }
        internal static bool LocalVocal(string subject)=>subject.StartsWith(Prefix,StringComparison.Ordinal);
    }
    public sealed class PresentationOption
    {
        public string Id {get;}
        public string Title {get;}
        public string Resource {get;}
        public string? Version {get;}
        public string? Sha256 {get;}
        public bool Available {get;}
        public string Reason {get;}
        public PresentationSyncPolicy SyncPolicy {get;}
        public bool HasPaper {get;}
        public bool CareerPortraitOnly {get;}
        public bool HasLivePortrait {get;}
        public RoleSkinArtwork? LocalArtwork {get;}
        internal string? DeclarationRevision {get;}
        internal Revision? PortraitRevision {get;}
        /// <summary>Revalidate a previously previewed option, including changes that keep the same still.</summary>
        public bool MatchesSource(PresentationOption? previous) =>
            Available && previous!=null && Id==previous.Id && Resource==previous.Resource &&
            Version==previous.Version && Sha256==previous.Sha256 && FilmRevision==previous.FilmRevision &&
            CareerPortraitOnly==previous.CareerPortraitOnly && Nullable.Equals(PortraitRevision,previous.PortraitRevision) &&
            DeclarationRevision==previous.DeclarationRevision;
        public IReadOnlyList<RoleAnimationTrack> Tracks {get;}
        /// <summary>Validated image of this skill option for its detail pane. It is not a selectable take.</summary>
        public PublishedResourceRef? PreviewStill {get;}
        /// <summary>Stable across motion preferences, invalidated if the declaration or any of its sources changes.</summary>
        public string? FilmRevision {get;}
        internal PresentationOption(string id,string title,string resource,string? version,string? hash,bool available,string why,PresentationSyncPolicy syncPolicy=PresentationSyncPolicy.Inherit,bool hasPaper=false,IReadOnlyList<RoleAnimationTrack>? tracks=null,PublishedResourceRef? previewStill=null,string? filmRevision=null,bool careerPortraitOnly=false,bool hasLivePortrait=false,Revision? portraitRevision=null,RoleSkinArtwork? localArtwork=null,string? declarationRevision=null)
        {
            PortraitRevision=portraitRevision;CareerPortraitOnly=careerPortraitOnly;HasLivePortrait=hasLivePortrait;
            LocalArtwork=localArtwork;DeclarationRevision=declarationRevision;
            FilmRevision=filmRevision;PreviewStill=previewStill;HasPaper=hasPaper;Tracks=tracks??Array.Empty<RoleAnimationTrack>();
            Id=id;Title=title;Resource=resource;Version=version;Sha256=hash;Available=available;Reason=why;SyncPolicy=syncPolicy;
        }
    }
    public sealed class PresentationChoices
    {
        public string Subject {get;}
        public string? Selection {get;}
        public string? Effective {get;}
        public PresentationSource Source {get;}
        public string Setting {get;}
        public Revision Revision {get;}
        internal ScopeRef Scope {get;}
        internal PresentationSlot Slot {get;}
        internal string Player {get;}
        internal long? DefaultRevision {get;}
        public IReadOnlyList<PresentationOption> Options {get;}
        public string Reason {get;}
        public string? LastObserved {get;}
        public bool Inherited {get;}
        public string MatchedSubject {get;}
        public PresentationSlotSyncPolicy SyncPolicy {get;}
        public string? SyncSetting {get;}
        internal PresentationChoices(ScopeRef scope,PresentationSlot slot,string player,string subject,string? selection,string? effective,PresentationSource source,string setting,Revision revision,
            IEnumerable<PresentationOption> options,string why,string? lastObserved,bool inherited,long? defaultRevision,PresentationSlotSyncPolicy syncPolicy=PresentationSlotSyncPolicy.Local,string? syncSetting=null,string? matchedSubject=null)
        {MatchedSubject=matchedSubject??subject;Scope=scope;Slot=slot;Player=player;Subject=subject;Selection=selection;Effective=effective;Source=source;Setting=setting;Revision=revision;Options=Array.AsReadOnly(options.ToArray());Reason=why;LastObserved=lastObserved;Inherited=inherited;DefaultRevision=defaultRevision;SyncPolicy=syncPolicy;SyncSetting=syncSetting;}
    }
    /// <summary>Operation and step identify one completed gameplay signal. A unified request freezes its ordered declared choices before asking the room.</summary>
    public sealed class PresentationRequest
    {
        public ScopeRef Scope {get;}
        public PresentationSlot Slot {get;}
        public string Subject {get;}
        public string Operation {get;}
        public string Step {get;}
        public PresentationAudience Audience {get;}
        public IReadOnlyList<string> Candidates {get;}
        public StoryRelease Release {get;}
        public string? NativeResource {get;}
        public bool Preview {get;}
        public PresentationRequest(ScopeRef scope,PresentationSlot slot,string subject,string operation,string step,
            PresentationAudience audience=PresentationAudience.Personal,IEnumerable<string>? candidates=null,StoryRelease release=StoryRelease.Immediate,string? nativeResource=null,bool preview=false)
        {Scope=scope;Slot=slot;Subject=subject;Operation=operation;Step=step;Audience=audience;Candidates=Array.AsReadOnly(candidates?.ToArray()??Array.Empty<string>());Release=release;NativeResource=nativeResource;Preview=preview;}
    }
    public sealed class PresentationReceipt
    {
        public string Id {get;}
        public string Operation {get;}
        public string Step {get;}
        public PresentationSlot Slot {get;}
        public string Subject {get;}
        public PresentationAudience Audience {get;}
        public PresentationStatus Status {get;}
        public string? Option {get;}
        public string? Resource {get;}
        public string? Version {get;}
        public string? Sha256 {get;}
        /// <summary>UTC at the local verified first sample or frame. A viewer that skipped playback has no start time.</summary>
        public DateTime? LocalStartedUtc {get;}
        /// <summary>UTC at the coordinator's story release, or the local release time for a personal playback.</summary>
        public DateTime? ReleasedUtc {get;}
        public bool StoryReleased {get;}
        public string Reason {get;}
        internal PresentationReceipt(string id,string operation,string step,PresentationSlot slot,string subject,PresentationAudience audience,
            PresentationStatus status,string? option,string? resource,string? version,string? hash,DateTime? started,DateTime? releasedUtc,bool released,string reason)
        {Id=id;Operation=operation;Step=step;Slot=slot;Subject=subject;Audience=audience;Status=status;Option=option;Resource=resource;Version=version;Sha256=hash;LocalStartedUtc=started;ReleasedUtc=releasedUtc;StoryReleased=released;Reason=reason;}
    }
    public sealed class PresentationContinuation
    {
        public string Id {get;}
        public PresentationStepStatus Status {get;}
        public OperationId? Operation {get;}
        public string Reason {get;}
        internal PresentationContinuation(string id,PresentationStepStatus status,OperationId? operation,string reason)
        {Id=id;Status=status;Operation=operation;Reason=reason;}
    }
    public interface IRegisteredPresentationSubjects
    {
        Result<IReadOnlyDictionary<string,string>> ListSubjects(ScopeRef scope,PresentationSlot slot,string? language=null);
    }
    /// <summary>Effective switch and multiplayer sync policy state for a presentation slot.</summary>
    public sealed class PresentationSyncState
    {
        public PresentationSlot Slot {get;}
        public string Setting {get;}
        public PresentationSlotSyncPolicy EffectivePolicy {get;}
        public bool Enabled {get;}
        public bool AllowOverriding {get;}
        internal PresentationSyncState(PresentationSlot slot,string setting,PresentationSlotSyncPolicy policy,bool enabled,bool allowOverriding)
        {Slot=slot;Setting=setting;EffectivePolicy=policy;Enabled=enabled;AllowOverriding=allowOverriding;}
    }
    public interface IPresentationSyncApi
    {
        Result<PresentationSyncState> GetSyncState(ScopeRef scope,PresentationSlot slot);
        Result<bool> CanShare(ScopeRef scope,PresentationSlot slot,string? optionId=null);
    }
    /// <summary>Authorizes the providing mode's real story page to wait for the room's published RouteStory candidates.</summary>
    public interface IRouteStoryPresentation
    {
        Result<Unit> RegisterRouteStory(string modeLocalId,string nativeEvent);
    }
    public interface IPresentationApi
    {
        Result<string> RegisterPresentation(PresentationDefinition definition);
        Result<Unit> UpdatePresentation(string qualifiedId,PresentationDefinition replacement);
        Result<Unit> WithdrawPresentation(string qualifiedId);
        Result<PresentationChoices> GetPresentationChoices(ScopeRef scope,PresentationSlot slot,string subject,string? nativeResource=null);
        Result<StepId> SetPreference(IStagingContext transaction,PresentationChoices original,string? option);
        Result<PresentationReceipt> RequestPresentation(PresentationRequest request);
        /// <summary>Schedule the signal in the caller's named post-gameplay child operation. Cancellation emits no presentation.</summary>
        Result<StepId> StagePresentation(IStagingContext child,PresentationRequest request);
        /// <summary>Receives initial, changed and terminal playback states. A declared story continuation can observe StoryReleased.</summary>
        Result<IDisposable> ObservePlayback(string playbackId,Action<PresentationReceipt> listener);
        /// <summary>Bind the request owner's registered local story action to the release condition.
        /// Its payload is frozen immediately. The original scope and local participant must still be valid when the action is submitted.</summary>
        Result<PresentationContinuation> ContinueStoryWith<TPayload>(string playbackId,ActionRequest<TPayload> action);
        Result<PresentationContinuation> GetStoryContinuation(string continuationId);
        Result<PresentationReceipt> StopPresentation(string playbackId);
        Result<PresentationReceipt> GetPlayback(string playbackId);
        Result<IReadOnlyList<PresentationReceipt>> GetRecent(ScopeRef scope);
        /// <summary>Initial and changed playbacks visible to this local participant within the original scope.</summary>
        Result<IDisposable> ObserveRecent(ScopeRef scope,Action<IReadOnlyList<PresentationReceipt>> listener);
    }
}
