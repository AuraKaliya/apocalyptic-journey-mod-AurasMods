using System;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation.Media;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class ScenePresentationChecks
{
    internal static void Run()
    {
        void Check(bool value,string name){if(!value)throw new InvalidOperationException("Scene presentation / "+name);}
        var scene=new SceneTemplate(NativeScene.Shop,"橱窗",new SceneComponent("Bag","背包",4,12),
            new SceneComponent("Refresh","刷新",-50,32,90));
        Check(SceneLayout.Valid(scene),"native layout");
        var own=SceneLayout.Original(scene);
        Check(SceneLayout.Encode(scene,own)==null,"clear override on original");
        own[0]=new SceneComponent("Bag","背包",22,34,105);
        string saved=SceneLayout.Encode(scene,own)!;
        Check(SceneLayout.Read(scene,saved,out var read)&&read[0].Scale==105&&read[0].X==22&&read[0].Y==34,"round trip");
        foreach(var invalid in new[]{saved.Replace("Shop","Rest"),saved.Replace("Refresh","Bag"),saved.Replace("Refresh","ExitButton"),
            saved.Replace("Refresh,0,0","Refresh,0,99"),saved.Replace("105","199"),"null","[]","v1",new string('9',800)})
            Check(!SceneLayout.Read(scene,invalid,out var rejected)&&rejected[0].X==0,"reject invalid layout atomically");
        foreach(var any in new[]{"Market","ExitButton","ShopUI","Content/RoleList","../",""})
            Check(SceneLayout.Paths(NativeScene.Preparation,any).Length==0,"paths are internal only");
        var packet=new JObject{["type"]="tactics.v1",["battle"]="current",["at"]=5.5,["action"]="Focus",["target"]="enemy"};
        bool Accept(string token,double begin,double time)=>TacticalPanel.Decode(packet,token,begin,time,out var kind,out var target,out _)&&kind=="Focus"&&target=="enemy";
        Check(Accept("current",3,6),"in-room signal");
        Check(!Accept("previous",3,6)&&!Accept("",3,6)&&!Accept("current",6,6)&&!Accept("current",1,9)&&
            !Accept("current",1,3),"wrong room, wrong encounter or expired");
        packet["at"]=double.NaN;Check(!Accept("current",1,6),"NaN");
        packet["at"]="5.5";Check(!Accept("current",1,6),"typed clock");
        packet["at"]=5.5;packet["target"]=new JArray();Check(!Accept("current",1,6),"typed target");
    }
}
