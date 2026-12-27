#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.GUI
{
    /// <summary>Immutable, non-modal conversation. The host keeps the input and scroll view alive.</summary>
    public sealed class ConversationSheet
    {
        public enum Mark { None,Star,Paths,Steps,Quote,More,Energy,Shield,Heart }
        public sealed class Reading
        {
            public string Label {get;}
            public int Before {get;}
            public int After {get;}
            public Mark Icon {get;}
            public Reading(string label,int before,int after,Mark icon=Mark.None)
            {
                if(string.IsNullOrWhiteSpace(label)||label.Length>12)throw new ArgumentException(nameof(label));
                Label=label;Before=before;After=after;Icon=icon;
            }
        }
        public sealed class Item
        {
            public string Text {get;}
            public string Key {get;}
            public string Action {get;}
            public string ObjectKey {get;private set;}="";
            public string ObjectName {get;private set;}="";
            public string ObjectAction {get;private set;}="";
            public string ObjectDetail {get;private set;}="";
            public Mark Icon {get;private set;}
            public string Subject {get;private set;}="";
            public string Detail {get;private set;}="";
            public IReadOnlyList<Reading> Readings {get;private set;}=Array.Empty<Reading>();
            public Item WithObject(string key,string name,string detail,string action="")
            {
                var copy=(Item)MemberwiseClone();
                copy.ObjectAction=action;copy.ObjectKey=key;copy.ObjectName=name;copy.ObjectDetail=detail;return copy;
            }
            public Item WithIcon(Mark icon)
            {
                var copy=(Item)MemberwiseClone();copy.Icon=icon;return copy;
            }
            public Item WithDetail(string text)
            {
                if(text.Length>18000)throw new ArgumentException(nameof(text));
                var copy=(Item)MemberwiseClone();copy.Detail=text;return copy;
            }
            public Item WithReadings(IEnumerable<Reading> items,string subject="")
            {
                var values=items.Take(4).ToArray();
                if(subject.Length>12||values.Length>3||values.Any(r=>r==null))throw new ArgumentException(nameof(items));
                var copy=(Item)MemberwiseClone();copy.Readings=Array.AsReadOnly(values);copy.Subject=subject;return copy;
            }
            public bool Own {get;}
            public bool Dim {get;}
            public Item(string text,string key="",string action="",bool own=false,bool dim=false)
            {Text=text;Key=key;Action=action;Own=own;Dim=dim;}
        }
        public string Thread {get;}
        public string Title {get;}
        public string Status {get;}
        public string Alert {get;}
        public bool Open {get;}
        public string Draft {get;}
        public string Placeholder {get;}
        public string Submit {get;}
        public IReadOnlyList<Item> Lines {get;}
        public IReadOnlyList<Item> Actions {get;}
        public bool Menu {get;}
        public bool Editable {get;}
        public ConversationSheet(string thread,string title,string status,string alert,bool open,string draft,
            string placeholder,string submit,IEnumerable<Item> lines,IEnumerable<Item> actions,bool menu=false,bool editable=true)
        {
            Thread=thread;Title=title;Status=status;Alert=alert;Open=open;Draft=draft;Placeholder=placeholder;
            Submit=submit;Menu=menu;Editable=editable;
            Lines=Array.AsReadOnly(lines.Take(161).ToArray());
            Actions=Array.AsReadOnly(actions.Take(6).ToArray());
            if(Lines.Count>160||Actions.Count>5||Actions.Any(x=>string.IsNullOrEmpty(x.Key))||
                Lines.Concat(Actions).Any(x=>x.Text.Length>18000||x.Key.Length>96)||draft.Length>1200)
                throw new ArgumentException("Invalid conversation.");
        }
    }
}
