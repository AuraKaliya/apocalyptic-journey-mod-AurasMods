using AuraToolsExp.Dll.Features.CustomCards;
using Newtonsoft.Json;

internal static partial class AuraToolsTestSuite
{
    private static void TestCardGraphCompleteness(bool executeLua)
    {
        var catalog = CardNodeCatalog.Library();
        var rejectedPairs = 0;
        foreach (var source in catalog)
        foreach (var target in catalog)
        foreach (var output in CardNodeCatalog.Ports(source).Where(port => port.Output))
        foreach (var input in CardNodeCatalog.Ports(target).Where(port => !port.Output && port.Type != output.Type))
        {
            var a = JsonConvert.DeserializeObject<CardGraphNode>(JsonConvert.SerializeObject(source))!;
            var b = JsonConvert.DeserializeObject<CardGraphNode>(JsonConvert.SerializeObject(target))!;
            a.Id = "source"; b.Id = "target";
            var graph = new CardBlueprint { Nodes = new() { a, b } };
            var before = JsonConvert.SerializeObject(graph);
            var connected = CardBlueprintCompiler.Connect(graph, new() { From = a.Id, To = b.Id, Output = output.Id, Input = input.Id }, true, out var reason);
            Assert(!connected && !string.IsNullOrWhiteSpace(reason) && JsonConvert.SerializeObject(graph) == before,
                "catalog connection type mismatch preserves the draft: " + output.Type + " -> " + input.Type);
            rejectedPairs++;
        }
        Assert(rejectedPairs > 100, "connection matrix covers the actual public node inventory");

        var broken = new CardBlueprint();
        var entry = broken.Add(CardNodeKind.Entry);
        var capture = broken.Add(CardNodeKind.CaptureObject);
        var self = broken.Add(CardNodeKind.Object);
        var hit = broken.Add(CardNodeKind.Effect); hit.Effect = CardEffectKind.Shield;
        broken.Link(entry, "next", capture, "in"); broken.Link(self, "result", capture, "object");
        broken.Link(capture, "next", hit, "in"); broken.Link(capture, "result", hit, "object");
        broken.Delete(new[] { capture.Id });
        var fragment = broken.Fragment(broken.Nodes.Select(node => node.Id));
        Assert(fragment.Edges.Any(edge => !fragment.Nodes.Any(node => node.Id == edge.From)),
            "copying a broken capture preserves its unresolved reference instead of silently changing the target");
        var destination = new CardBlueprint();
        destination.Paste(fragment);
        Assert(!CustomCardCompiler.Compile(new() { Graph = destination }).Success,
            "pasting an unresolved capture remains an editable invalid draft and does not throw");

        var insertion = new CardBlueprint();
        var percentage = insertion.Add(CardNodeKind.Value); percentage.ValueKind = CardValueKind.Read; percentage.Field = CardDataField.HealthPercent;
        var comparison = insertion.Add(CardNodeKind.Value); comparison.ValueKind = CardValueKind.Greater;
        insertion.Link(percentage, "result", comparison, "a");
        var add = new CardGraphNode { Kind = CardNodeKind.Value, ValueKind = CardValueKind.Add };
        var beforeProbe = JsonConvert.SerializeObject(add);
        _ = CardBlueprintCompiler.InsertionError(insertion, insertion.Edges[0].Id, add, true);
        Assert(JsonConvert.SerializeObject(add) == beforeProbe, "insertion preflight leaves the proposed node untouched");
        Assert(CardBlueprintCompiler.Insert(insertion, insertion.Edges[0].Id, add, true, out _), "ratio expression accepts a compatible insertion");
        Assert(add.PeekOperand("b").Kind == CardNumberKind.Ratio && add.PeekOperand("b").Format == CardNumberFormat.Percent,
            "inserted arithmetic field adopts the ratio display before the player edits its literal");
        Console.WriteLine($"Card connection audit: {catalog.Count} catalog nodes; {rejectedPairs} incompatible port pairs.");
    }
}
