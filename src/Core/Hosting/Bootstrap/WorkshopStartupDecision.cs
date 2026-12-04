using System;

namespace Aura.Core.Hosting.Bootstrap
{
    internal enum WorkshopReleaseState { Unavailable, Current, DownloadToVerify, UpdateAvailable }
    internal enum WorkshopDecisionState { Idle, Checking, Current, Unavailable, Offered, Updating, RestartRequired, UsingInstalled }

    // This is the decision used by the startup window. Steam supplies evidence; only an explicit choice starts installation.
    internal sealed class WorkshopStartupDecision
    {
        internal WorkshopDecisionState State { get; private set; }
        internal int QueryRound { get; private set; }
        internal bool CanCheck=>State!=WorkshopDecisionState.Updating && State!=WorkshopDecisionState.RestartRequired && State!=WorkshopDecisionState.UsingInstalled;
        internal bool CanContinue=>State==WorkshopDecisionState.Current || State==WorkshopDecisionState.Offered || State==WorkshopDecisionState.Unavailable;
        internal int BeginCheck()
        {
            if(!CanCheck)return 0;
            State=WorkshopDecisionState.Checking;return ++QueryRound;
        }
        internal void FinishCheck(int queryRound,bool anyUpdates,bool complete)
        {
            if(State!=WorkshopDecisionState.Checking || QueryRound!=queryRound)return;
            State=anyUpdates?WorkshopDecisionState.Offered:complete?WorkshopDecisionState.Current:WorkshopDecisionState.Unavailable;
        }
        internal bool BeginUpdate()
        {
            if(State!=WorkshopDecisionState.Offered)return false;
            State=WorkshopDecisionState.Updating;return true;
        }
        internal void FinishUpdate(bool installed,bool oldContentRead,bool allAlreadyCurrent=false)
        {
            if(State!=WorkshopDecisionState.Updating)return;
            State=installed?(oldContentRead?WorkshopDecisionState.RestartRequired:WorkshopDecisionState.Current):
                allAlreadyCurrent?WorkshopDecisionState.Current:WorkshopDecisionState.Unavailable;
        }
        internal bool ContinueInstalled()
        {
            if(!CanContinue)return false;
            State=WorkshopDecisionState.UsingInstalled;return true;
        }
        internal bool ContinueVerified(Func<bool>? activate)
        {
            if(State!=WorkshopDecisionState.RestartRequired || activate==null || !activate())return false;
            State=WorkshopDecisionState.UsingInstalled;return true;
        }
        internal static WorkshopReleaseState Compare(bool verifiedForAppAndItem,bool hasCache,bool steamNeedsUpdate,uint remoteStamp,uint localStamp,
            string installedDigest,string? cacheDigest,Version installedVersion,Version? cacheVersion)
        {
            if(!verifiedForAppAndItem || remoteStamp==0)return WorkshopReleaseState.Unavailable;
            if(!hasCache || steamNeedsUpdate || remoteStamp>localStamp)return WorkshopReleaseState.DownloadToVerify;
            if(cacheDigest==null || cacheVersion==null)return WorkshopReleaseState.Unavailable;
            if(cacheVersion<installedVersion)return WorkshopReleaseState.Current;
            return cacheDigest==installedDigest?WorkshopReleaseState.Current:WorkshopReleaseState.UpdateAvailable;
        }
        internal static bool InstallIfChanged(string installedId,Version installedVersion,string installedDigest,
            string downloadedId,Version downloadedVersion,string downloadedDigest,Action install)
        {
            if(installedId!=downloadedId || downloadedVersion<installedVersion)
                throw new InvalidOperationException("工坊发布的身份或版本与此项更新不符。");
            if(installedVersion==downloadedVersion && installedDigest==downloadedDigest)return false;
            install();return true;
        }
    }
}
