using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Presentation;
using Aura.Core.Networking.Consistency;

namespace Aura.Core.Presentation;

internal sealed partial class RoomConsistencyPanel
{
    private bool management,summaryDetail;
    private int summaryPage;

    private (int Seat,string Name,string Ready)[] roster=Array.Empty<(int,string,string)>();
    private (int Seat,string Name,string Ready)[] ActiveSeats()
    {
        var window=nativeUi?.Invoke()==true?Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.GameEntryUI>("GameEntryUI"):null;
        if(window==null||!window.isActiveAndEnabled)return Array.Empty<(int,string,string)>();
        var list=new List<(int,string,string)>();
        for(int i=1;i<=4;i++)
        {
            var slot=window.transform.Find("Content/"+i+"P");
            var id=slot?.Find("RoleParent/role")?.GetComponent<AnimatorRole>()?.InstanceId;
            if(string.IsNullOrEmpty(id))continue;
            var label=slot?.Find("Bottom/Name/text")?.GetComponent<TMPro.TMP_Text>()?.text;
            var ready=slot?.Find("Bottom/Done/text")?.GetComponent<TMPro.TMP_Text>()?.text;
            list.Add((i,string.IsNullOrWhiteSpace(label)||label==id?"成员 "+i:label!,i==1?"房主":string.IsNullOrWhiteSpace(ready)?"等待准备":ready!));
        }
        return list.ToArray();
    }

    private ViewComponent RenderSummary()
    {
        bool health=mode=="LobbyStatus";
        var room=preview?.Room;
        bool local=room==null||room.Members.Count<=1;
        var lines=new List<(string Title,string Value,SceneInk Tone)>();
        string heading,note;
        if(health)
        {
            roster=ActiveSeats();
            foreach(var seat in roster)lines.Add((seat.Seat+"P  "+seat.Name,seat.Ready,SceneInk.Gold));
            heading="大厅成员    "+lines.Count+" / 4";
            note=lines.Count==0?"等待大厅席位信息。":"还有 "+(4-lines.Count)+" 个空位";
            local=false;
        }
        else if(local)
        {
            var enabled=native?.EnabledLocalPackages()??Array.Empty<RoomPackage>();
            heading=health?"当前仅本机":"本机已启用";
            note=room==null?"尚未加入房间，暂时只能检查本机。":"当前只有本机，等待其他成员加入。";
            foreach(var item in enabled)
                lines.Add((string.IsNullOrWhiteSpace(item.Name)?"本机模组":item.Name,
                    (item.RequiresRestart?"待重启  ":"")+(item.Version.Length==0?"版本未知":item.Version),
                    item.RequiresRestart?SceneInk.Coral:SceneInk.Soft));
        }
        else
        {
            var members=room!.Members.OrderBy(id=>id==room.Host?0:1)
                .ThenBy(id=>seats.TryGetValue(id,out var seat)?seat.Slot:int.MaxValue).ToArray();
            var host=room.Received.FirstOrDefault(m=>m.Member==room.Host);
            var differences=new List<(string,string,SceneInk)>();
            for(int i=0;i<members.Length;i++)
            {
                var id=members[i];
                bool known=seats.TryGetValue(id,out var seat);
                string who=(known?seat.Slot+"P  "+seat.Name:"成员 "+(i+1))+(id==room.Host?"  房主":"")+(id==room.Local?"  本机":"");
                var data=room.Received.FirstOrDefault(m=>m.Member==id);
                var issues=new List<PackageDifference>();
                if(data!=null&&host!=null)
                {
                    ConsistencyPlanner.ComparePackages(host,data,issues);
                    if(id!=room.Host)issues.RemoveAll(issue=>issue.Kind==PackageDifferenceKind.RestartRequired&&issue.Local==null);
                    foreach(var issue in issues)
                    {
                        string title=issue.Id=="Core"?"Core":issue.Host?.Name??issue.Local?.Name??"模组";
                        string version=issue.Kind==PackageDifferenceKind.RunningCore?data.RunningCore:issue.Local?.Version??"";
                        differences.Add((who+" · "+title,RoomPackageDetails.DifferenceKindText(issue.Kind)+" "+version,SceneInk.Coral));
                    }
                }
                string state=data==null||host==null?"等待清单":issues.Count>0?issues.Count+" 项待核对":id==room.Host?"房主基准":"包清单相符";
                lines.Add((who,state,data==null||host==null||issues.Count>0?SceneInk.Coral:SceneInk.Mint));
            }
            foreach(var entry in preview!.Resources.Where(r=>r.State!=ResourceTransferState.Verified))
                differences.Add(("受管资源  ·  "+Purpose(entry.Release.Descriptor),ResourceState(entry.State),SceneInk.Coral));
            if(preview.Unverified.Count>0)differences.Add(("尚未核实",preview.Unverified.Count+" 项",SceneInk.Coral));
            heading=summaryDetail?"成员与资源差异":"已收到清单  "+room.Received.Count+" / "+members.Length;
            note=health?"准备状态以大厅实时显示为准。":"仅核对清单。安装和启停需在管理中确认。";
            if(summaryDetail)lines=differences;
        }
        int n=lines.Count;
        int pages=Math.Max(1,(n+3)/4);
        summaryPage=Math.Min(summaryPage,pages-1);
        int w=local?432:532,h=local&&n<=2?350:464;
        var sheet=new SceneSheet(w,h,health?"大厅状态":"MOD 一致性检查",health?"People":"Check",back:summaryDetail);
        sheet.Label(heading,22,73,w-170,39,21,SceneInk.Soft);
        if(local&&pages==1)sheet.Label(n+" 个 MOD",w-159,73,137,39,22,SceneInk.Gold,1);
        if(pages>1)
        {
            sheet.Button("Previous","‹",w-144,73,34,36,enabled:summaryPage>0);
            sheet.Label((summaryPage+1)+"/"+pages,w-110,73,55,36,17,align:0);
            sheet.Button("Next","›",w-55,73,34,36,enabled:summaryPage+1<pages);
        }
        for(int j=0;j<4&&summaryPage*4+j<n;j++)
        {
            var row=lines[summaryPage*4+j];int y=120+55*j;
            sheet.Row(y,49);
            sheet.Label(row.Title,32,y+2,w-227,45,21);
            sheet.Label(row.Value,w-192,y+2,160,45,19,row.Tone,1);
        }
        if(n==0&&!health)sheet.Label(local?"没有可列出的已启用模组":"已收到的清单暂无可列出的差异",23,126,w-46,65,20,SceneInk.Soft,0);
        sheet.Label(note,18,h-114,w-36,48,19,SceneInk.Soft,0);
        if(local||health)sheet.Footer("Recheck","重新检查");
        else
        {
            sheet.Button("Recheck","重新检查",20,h-62,156,43);
            sheet.Button(summaryDetail?"BackSummary":"Differences",summaryDetail?"返回概览":"查看差异",187,h-62,157,43);
            sheet.Button("Manage","进入管理",355,h-62,157,43,SceneStyle.Primary);
        }
        return ViewComponent.SceneWindow(sheet);
    }
}
