using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private bool viewingOldJournal,historicalSnapshots;
    private string? historicalId,historicalOwner;
    private long? historicalStep;
    private int historicalAssetPage;
    private void ResetHistorical()
    {
        viewingOldJournal=false;historicalSnapshots=false;historicalId=null;historicalOwner=null;
        historicalStep=null;historicalAssetPage=0;
    }

    private void HistoricalJournal(IHistoricalAdventureJournalApi archive,Action<string> label,Action<string,string,Action> button)
    {
        if(!scopes.HasLocalPlayer || scopes.LocalPlayer.Id!=historicalOwner)
        {ResetHistorical();page=0;label("玩家身份已切换，请重新选择本人的冒险。");return;}
        void ChangePage(int delta){page+=delta;historicalStep=null;historicalAssetPage=0;}
        void Nav(bool more)
        {
            if(page>0)button("OlderPrev","上一页",()=>ChangePage(-1));
            if(more)button("OlderNext","下一页",()=>ChangePage(1));
        }
        if(historicalId==null)
        {
            button("ModernJournal","当前冒险记录",()=>{ResetHistorical();page=0;});
            var found=archive.ListHistoricalAdventures(page*PageSize,PageSize);
            if(!found.IsSuccess){label(found.Error.Message);return;}
            var list=found.Value;
            if(list.Notice.Length>0)label(list.Notice);
            if(list.Items.Count==0 && list.Notice.Length==0)label("原库中没有可核实为本人的历程。");
            int index=0;
            foreach(var item in list.Items)
            {
                string title=item.StartedUtc+"　"+item.Mode+"　"+item.Role+"　"+item.Stage+"　"+item.Status+"　"+item.Result;
                label(item.PlayedMilliseconds.HasValue?(item.PartialDuration?"已记录游玩时间　":"有效游玩时间　")+
                    TimeSpan.FromTicks(item.PlayedMilliseconds.Value*TimeSpan.TicksPerMillisecond).ToString("c"):"有效游玩时间未知");
                if(item.Schema<1||item.Schema>4){label(title+"　不支持的原档版本 "+item.Schema);continue;}
                button("OlderAdventure"+index++,title,()=>{historicalId=item.Id;historicalStep=null;historicalSnapshots=false;page=0;});
            }
            Nav(list.HasMore);
            return;
        }
        button("OlderList","旧版冒险列表",()=>{historicalId=null;historicalStep=null;page=0;});
        button("OlderKind",historicalSnapshots?"查看原事件":"查看原资产快照",()=>{
            historicalSnapshots=!historicalSnapshots;historicalStep=null;historicalAssetPage=0;page=0;});
        int size=historicalSnapshots?4:PageSize;
        var rows=historicalSnapshots?archive.ReadHistoricalSnapshots(historicalId,page*size,size):archive.ReadHistoricalEvents(historicalId,page*size,size);
        if(!rows.IsSuccess){label(rows.Error.Message);return;}
        var result=rows.Value;
        if(result.Notice.Length>0)label(result.Notice);
        if(result.Items.Count==0&&result.Notice.Length==0)label("这份原档没有这一类条目。");
        if(historicalStep.HasValue)
        {
            var selectedLine=result.Items.FirstOrDefault(r=>r.Sequence==historicalStep);
            button("OlderRows","返回本页",()=>historicalStep=null);
            if(selectedLine==null){label("所选原始步骤已不可读。");return;}
            label(selectedLine.TimeUtc+"　"+selectedLine.Title+"　"+selectedLine.Detail);
            if(selectedLine.Notice.Length>0)label(selectedLine.Notice);
            if(historicalSnapshots)
            {
                foreach(var item in selectedLine.Inventory.Skip(historicalAssetPage*PageSize).Take(PageSize))
                    label(item.Container+"　"+(item.Name.Length==0?item.Definition:item.Name+" ("+item.Definition+")")+" ×"+item.Count+
                        (item.Provider.Length==0?"":"　"+item.Provider));
                if(historicalAssetPage>0)button("PrevInventory","前一页资产",()=>historicalAssetPage--);
                if((historicalAssetPage+1)*PageSize<selectedLine.Inventory.Count)button("NextInventory","后一页资产",()=>historicalAssetPage++);
            }
            else if(selectedLine.PayloadJson.Length>2)
            {
                // Large viewingOldJournal event bodies remain retrievable without building a single unbounded text view.
                const int chars=1000;
                int pos=historicalAssetPage*chars;
                if(pos<selectedLine.PayloadJson.Length)label(selectedLine.PayloadJson.Substring(pos,Math.Min(chars,selectedLine.PayloadJson.Length-pos)));
                if(pos>0)button("PrevEventData","前一页事件资料",()=>historicalAssetPage--);
                if(pos+chars<selectedLine.PayloadJson.Length)button("NextEventData","后一页事件资料",()=>historicalAssetPage++);
            }
            return;
        }
        foreach(var item in result.Items)
            button("OlderStep"+item.Sequence,"#"+item.Sequence+"　"+item.TimeUtc+"　"+item.Title+"　"+item.Detail+
                (item.Notice.Length==0?"":"　"+item.Notice),()=>{historicalStep=item.Sequence;historicalAssetPage=0;});
        Nav(result.HasMore);
    }
}
