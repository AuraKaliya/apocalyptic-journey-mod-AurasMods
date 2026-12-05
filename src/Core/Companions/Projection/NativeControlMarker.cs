using System;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions
{
    internal sealed partial class NativeCompanions
    {
        internal sealed class MarkerWrite : IDisposable
        {
            internal readonly StatusManager Body;internal readonly BuffBarUI Bar;internal readonly string Id;
            internal BuffItem? Created;internal int Calls,Creations;
            private readonly MarkerWrite? previous;
            internal MarkerWrite(StatusManager body,BuffBarUI bar,string id)
            {Body=body;Bar=bar;Id=id;previous=writingMarker;writingMarker=this;}
            public void Dispose(){writingMarker=previous;}
        }
        [ThreadStatic] private static MarkerWrite? writingMarker;
        private static readonly System.Reflection.FieldInfo ActualBuffBar=AccessTools.Field(typeof(StatusManager),"buffBarUI");
        internal static MarkerWrite? BeginMarker(StatusManager body,string id)
        {
            if(active==null||!Mirror.NetworkServer.active||body==null||ActualBuffBar.GetValue(body) is not BuffBarUI bar||
                bar==null||bar.isDisplay||bar.gameObject==null||!ReferenceEquals(bar.status,body))return null;
            return new MarkerWrite(body,bar,id);
        }
        private void AttachControlMarkers()
        {
            Hook(typeof(BuffBarUI),"AddBuff",nameof(MarkerAdd),final:nameof(MarkerAdded),args:new[]{typeof(string),typeof(int)});
            Hook(typeof(BuffBarUI),"AddBuff",nameof(MarkerAdd),final:nameof(MarkerAdded),args:new[]{typeof(IBuffItemConfig)});
            Hook(typeof(BuffBarUI),"CreateNewBuff",nameof(MarkerCreate),final:nameof(MarkerCreated),args:new[]{typeof(string),typeof(int)});
            Hook(typeof(BuffItem),"Init",nameof(MarkerItem),args:new[]{typeof(BuffItemConfig),typeof(StatusManager),typeof(BuffBarUI)});
        }
        private static void MarkerAdd(BuffBarUI __instance,out MarkerWrite? __state)
        {__state=writingMarker;if(__state!=null&&ReferenceEquals(__instance,__state.Bar))__state.Calls++;else __state=null;}
        private static void MarkerAdded(MarkerWrite? __state){if(__state!=null)__state.Calls--;}
        private static void MarkerCreate(BuffBarUI __instance,string __0,out MarkerWrite? __state)
        {__state=writingMarker;if(__state!=null&&ReferenceEquals(__instance,__state.Bar)&&__0==__state.Id)__state.Creations++;else __state=null;}
        private static void MarkerCreated(MarkerWrite? __state){if(__state!=null)__state.Creations--;}
        private static void MarkerItem(BuffItem __instance,BuffItemConfig __0,StatusManager __1,BuffBarUI __2)
        {
            var source=writingMarker;
            if(source!=null&&source.Calls==1&&source.Creations==1&&source.Created==null&&__0?.BuffId==source.Id&&
                ReferenceEquals(source.Body,__1)&&ReferenceEquals(source.Bar,__2))source.Created=__instance;
        }
    }
}
