using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Workshop.Graph;

internal enum CardNodeKind { Entry, Effect, If, Repeat, ForEach, CaptureNumber, CaptureObject, Value, Object, Stop, Note, Unsupported, PickEnemy, PickFriend, PickFromSet }
internal enum CardPortType { Execution, Number, Boolean, Actor, Actors }

internal sealed class CardGraphNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int Version { get; set; } = 2;
    public CardNodeKind Kind { get; set; }
    public CardRuleTrigger Trigger { get; set; } = CardRuleTrigger.Use;
    public CardEffectKind Effect { get; set; }
    public bool ManyTargets { get; set; }
    public CardValueKind ValueKind { get; set; }
    public CardObjectKind Subject { get; set; } = CardObjectKind.Self;
    public CardDataField Field { get; set; }
    public string ResourceId { get; set; } = "";
    public string VariableId { get; set; } = "";
    public string Label { get; set; } = "";
    public string VariableName { get; set; } = "";
    public Dictionary<string,CardNumber> Numbers { get; set; } = new();
    // Convenience accessors share the single persisted operand store; legacy JSON is read by migration only.
    [Newtonsoft.Json.JsonIgnore] public double Number { get=>PeekOperand("a").Value;set=>SetNumber("a",value); }
    [Newtonsoft.Json.JsonIgnore] public double Second { get=>PeekOperand("b").Value;set=>SetNumber("b",value); }
    [Newtonsoft.Json.JsonIgnore] public double Third { get=>PeekOperand("c").Value;set=>SetNumber("c",value); }
    public CardNumber PeekOperand(string port)=>Numbers.TryGetValue(port=="b"||port=="c"?port:"a",out var value)?value:new();
    public CardNumber Operand(string port)
    {
        port=port=="b"||port=="c"?port:"a";
        if(!Numbers.TryGetValue(port,out var value))Numbers[port]=value=new();return value;
    }
    private void SetNumber(string port,double value){var number=Operand(port);number.Value=value;number.IsSet=true;}
    public float X { get; set; }
    public float Y { get; set; }
    public string GroupId { get; set; } = "";
    public float NoteWidth { get; set; } = 320;
    public float NoteHeight { get; set; } = 160;
}

internal sealed class CardGraphEdge
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string From { get; set; } = "";
    public string Output { get; set; } = "next";
    public string To { get; set; } = "";
    public string Input { get; set; } = "in";
}

internal sealed class CardGraphGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "组合片段";
    public bool Collapsed { get; set; }
}

internal sealed class CardBlueprint
{
    public List<CardGraphNode> Nodes { get; set; } = new();
    public List<CardGraphEdge> Edges { get; set; } = new();
    public List<CardGraphGroup> Groups { get; set; } = new();
}

internal sealed class CardNodePort
{
    public string Id { get; }
    public string Name { get; }
    public CardPortType Type { get; }
    public bool Output { get; }
    public bool Required { get; }
    public CardNodePort(string id,string name,CardPortType type,bool output,bool required=false){Id=id;Name=name;Type=type;Output=output;Required=required;}
}
