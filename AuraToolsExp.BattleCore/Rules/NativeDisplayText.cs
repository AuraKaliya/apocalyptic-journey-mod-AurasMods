using System.Text;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeDisplayText
{
    public static string Digits(string source)
    {
        var output = new StringBuilder(); var inTag = false;
        foreach (var c in source)
        {
            if (c == '<') { inTag = true; output.Append(c); }
            else if (c == '>') { inTag = false; output.Append(c); }
            else if (!inTag && char.IsDigit(c) || c == '*') output.Append("<sprite name=\"").Append(c).Append("\">");
            else output.Append(c);
        }
        return output.ToString();
    }
}
