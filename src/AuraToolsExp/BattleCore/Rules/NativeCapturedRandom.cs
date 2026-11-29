using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Version-bound captured Mono System.Random and Unity xorshift state transitions. Never uses a future native result.</summary>
public static class NativeCapturedRandom
{
    public const string UnityPlayerHash = "1dc7b86ea52ce736234df0428dc747abd4e2a416abc335a56634e875477cd6a7";
    public static float UnityValue(SnapshotBuilder state)
    {
        RequireUnityPlayer(state);
        return (float)(UnityWord(state) & 0x7fffffU) * StateValue.Float32Bits(0x34000001).AsFloat32();
    }
    public static int UnityRange(SnapshotBuilder state, int minimum, int maximum)
    {
        RequireUnityPlayer(state);
        if (minimum == maximum) return minimum;
        var word = UnityWord(state);
        return minimum < maximum ? unchecked(minimum + (int)(word % unchecked((uint)(maximum - minimum)))) : unchecked(minimum - (int)(word % unchecked((uint)(minimum - maximum))));
    }
    private static void RequireUnityPlayer(SnapshotBuilder state)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (battle.Fields["presentation/unityPlayerHash"].AsText() != UnityPlayerHash) throw new NotSupportedException("Unity random value/range requires the reviewed native player binary.");
    }
    private sealed class Field
    { internal string Name = ""; internal byte Kind; internal int Number; internal int[] Array = System.Array.Empty<int>(); }
    public static void CreateSystem(SnapshotBuilder state,string alias,int seed)
    {
        // Pinned Mono Random(int): no use of the external runtime's Random implementation.
        var values=new int[56];var mj=unchecked(161803398-(seed==int.MinValue?int.MaxValue:Math.Abs(seed)));values[55]=mj;var mk=1;var index=0;
        for(var i=1;i<55;i++){index+=21;if(index>=55)index-=55;values[index]=mk;mk=unchecked(mj-mk);if(mk<0)mk=unchecked(mk+int.MaxValue);mj=values[index];}
        for(var n=1;n<5;n++)for(var i=1;i<56;i++){var k=i+30;if(k>=55)k-=55;values[i]=unchecked(values[i]-values[1+k]);if(values[i]<0)values[i]=unchecked(values[i]+int.MaxValue);}
        var id=checked(state.RandomStreams.Max(s=>s.Id)+1);var stream=new RandomStreamState(id,"system-random-raw",new byte[]{0});state.RandomStreams.Add(stream);state.RandomAliases[alias]=id;
        Write(state,stream,new[]{new Field{Name="_inext",Kind=1,Number=0},new Field{Name="_inextp",Kind=1,Number=21},new Field{Name="_seedArray",Kind=3,Array=values}});
    }
    internal static void ValidateInitialSystem(IReadOnlyList<int> values)
    {
        if (values.Count != 56 || values[0] != 0 || values.Any(value => value < 0 || value >= int.MaxValue))
            throw new ArgumentException("The captured constructor did not produce an initial Mono System.Random state.");
    }
    internal static void CreateSystemFromInitial(SnapshotBuilder state, string alias, IReadOnlyList<int> values)
    {
        ValidateInitialSystem(values);
        var id = checked(state.RandomStreams.Max(stream => stream.Id) + 1);
        var stream = new RandomStreamState(id, "system-random-raw", new byte[] { 0 });
        state.RandomStreams.Add(stream); state.RandomAliases[alias] = id;
        Write(state, stream, new[] {
            new Field { Name = "_inext", Kind = 1, Number = 0 },
            new Field { Name = "_inextp", Kind = 1, Number = 21 },
            new Field { Name = "_seedArray", Kind = 3, Array = values.ToArray() }
        });
    }
    private static List<Field> Read(RandomStreamState stream)
    {
        using var input = new MemoryStream(stream.State.ToArray()); using var reader = new BinaryReader(input, Encoding.UTF8);
        var fields = new List<Field>();
        while (input.Position < input.Length)
        {
            var field = new Field { Name = reader.ReadString(), Kind = reader.ReadByte() };
            if (field.Kind == 1 || field.Kind == 2) field.Number = reader.ReadInt32();
            else if (field.Kind == 3)
            { var length = reader.ReadInt32(); if (length < 0 || length > 4096) throw new InvalidDataException("Random array size."); field.Array = Enumerable.Range(0, length).Select(_ => reader.ReadInt32()).ToArray(); }
            else throw new NotSupportedException("Random state field kind.");
            fields.Add(field);
        }
        return fields;
    }
    private static void Write(SnapshotBuilder state, RandomStreamState stream, IEnumerable<Field> fields)
    {
        using var output = new MemoryStream(); using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        foreach (var field in fields)
        {
            writer.Write(field.Name); writer.Write(field.Kind);
            if (field.Kind == 3) { writer.Write(field.Array.Length); foreach (var number in field.Array) writer.Write(number); }
            else writer.Write(field.Number);
        }
        writer.Flush(); var index = state.RandomStreams.FindIndex(s => s.Id == stream.Id);
        state.RandomStreams[index] = new RandomStreamState(stream.Id, stream.Algorithm, output.ToArray());
    }
    public static int SystemNext(SnapshotBuilder state, string alias, int minimum, int maximum)
    {
        var stream = state.RandomStreams.Single(s => s.Id == state.RandomAliases[alias]);
        if (stream.Algorithm != "system-random-raw" || minimum > maximum || (long)maximum - minimum > int.MaxValue) throw new NotSupportedException("Unsupported System.Random range/profile.");
        var fields = Read(stream); var names = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        if (fields.Count != 3 || !names.ContainsKey("_inext") || !names.ContainsKey("_inextp") || !names.ContainsKey("_seedArray") || names["_seedArray"].Array.Length != 56) throw new NotSupportedException("Unrecognized Mono Random layout.");
        var next = names["_inext"].Number + 1; if (next >= 56) next = 1;
        var nextp = names["_inextp"].Number + 1; if (nextp >= 56) nextp = 1;
        var seed = names["_seedArray"].Array;
        var value = seed[next] - seed[nextp]; if (value == int.MaxValue) value--; if (value < 0) value += int.MaxValue;
        seed[next] = value; names["_inext"].Number = next; names["_inextp"].Number = nextp;
        Write(state, stream, fields);
        return (int)(value * (1d / int.MaxValue) * ((long)maximum - minimum)) + minimum;
    }
    public static uint UnityWord(SnapshotBuilder state, string alias = "unity")
    {
        var stream = state.RandomStreams.Single(s => s.Id == state.RandomAliases[alias]);
        if (stream.Algorithm != "unity-state-raw") throw new NotSupportedException("Unrecognized Unity random algorithm.");
        var fields = Read(stream); var names = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        if (fields.Count != 4 || Enumerable.Range(0, 4).Any(i => !names.ContainsKey("s" + i))) throw new NotSupportedException("Unrecognized Unity random layout.");
        var x = unchecked((uint)names["s0"].Number); var w = unchecked((uint)names["s3"].Number); var t = x ^ (x << 11);
        var next = w ^ (w >> 19) ^ t ^ (t >> 8);
        names["s0"].Number = names["s1"].Number; names["s1"].Number = names["s2"].Number; names["s2"].Number = names["s3"].Number; names["s3"].Number = unchecked((int)next);
        Write(state, stream, fields); return next;
    }
}
