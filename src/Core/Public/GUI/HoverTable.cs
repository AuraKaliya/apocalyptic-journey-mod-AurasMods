using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.GUI;

/// <summary>Immutable display data. No input actions or Unity objects are retained.</summary>
public sealed class HoverTable
{
    public string Title {get;}
    public IReadOnlyList<string> Columns {get;}
    public IReadOnlyList<IReadOnlyList<string>> Rows {get;}
    public HoverTable(string title,IEnumerable<string> columns,IEnumerable<IEnumerable<string>> rows)
    {
        Title=title;Columns=Array.AsReadOnly(columns.ToArray());
        Rows=Array.AsReadOnly(rows.Select(r=>(IReadOnlyList<string>)Array.AsReadOnly(r.ToArray())).ToArray());
        if(Columns.Count is <1 or >6||Rows.Count>12||Rows.Any(r=>r.Count!=Columns.Count))
            throw new ArgumentException("Invalid hover table dimensions.");
    }
}
