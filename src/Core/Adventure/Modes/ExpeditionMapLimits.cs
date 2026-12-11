using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Data.Save;
using HarmonyLib;
using Witch;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private static readonly MethodInfo ReadWindowLimit=AccessTools.Method(typeof(NativeModes),nameof(ExpeditionWindowLimit));
        private bool expeditionSelectorsReady;
        private void AttachExpeditionSelectors()
        {
            // Rougamo's public wrapper calls a private method containing the actual native array reads.
            try
            {
                foreach(var site in new[]{(typeof(NormalMapManager),"MapItemInit"),(typeof(MapSelectUI),"ReadyToSelect")})
                {
                    var body=site.Item1.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic).Single(m=>m.Name.EndsWith("Rougamo_"+site.Item2,StringComparison.Ordinal));
                    patches.Patch(body,transpiler:new HarmonyMethod(typeof(NativeModes),nameof(ReadExpeditionLimits)));
                }
                expeditionSelectorsReady=true;
            }
            catch(Exception error){expeditionSelectorsReady=false;Diag.For(World.Log, "mode.expedition-map-unavailable")?.Write(("reason", error.GetBaseException()));}
        }
        private static IEnumerable<CodeInstruction> ReadExpeditionLimits(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            bool manager=__originalMethod.DeclaringType==typeof(NormalMapManager);
            int calls=0;
            foreach(var code in instructions)
            {
                if(code.opcode!=OpCodes.Call||code.operand is not MethodInfo get||get.DeclaringType!=typeof(GameSaveManager)||
                    get.Name!=nameof(GameSaveManager.GetValue)||!get.IsGenericMethod||get.GetGenericArguments()[0]!=typeof(int)||
                    get.GetParameters().Length!=1||get.GetParameters()[0].ParameterType!=typeof(GameVar))
                {yield return code;continue;}
                calls++;
                // The original map field is already on the stack. Pass the actual MapSelectUI to the scoped projection.
                code.opcode=manager?OpCodes.Ldarg_1:OpCodes.Ldarg_0;code.operand=null;yield return code;
                yield return new CodeInstruction(OpCodes.Call,ReadWindowLimit);
            }
            if(calls!=(manager?1:2))throw new InvalidOperationException("原生窗口可选槽/锁定槽读取点数量已变。");
        }
        private static int ExpeditionWindowLimit(GameVar field,MapSelectUI view)
        {
            if((field==GameVar.ExLockDes||field==GameVar.ExDeleteDes)&&ActiveExpedition() is NativeModes host&&host.expeditionSelectorsReady&&host.OwnsView(view)&&
                ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),view))return 0;
            return GameSaveManager.GetValue<int>(field);
        }
    }
}
