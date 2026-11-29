using System.Text;

namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// Splits a GS1 element string into application identifiers and their data (GS1 General
/// Specifications section 7.8): fields of predefined length end where their length says,
/// others at a group separator (U+001D) or the end of the data.
/// </summary>
internal static class Gs1
{
    private const char GroupSeparator = '\u001D';

    /// <summary>Total length (identifier and data) of the fields whose length is fixed, by the first two digits.</summary>
    private static readonly Dictionary<string, int> Predefined = new()
    {
        ["00"] = 20, ["01"] = 16, ["02"] = 16, ["03"] = 16, ["04"] = 18,
        ["11"] = 8, ["12"] = 8, ["13"] = 8, ["14"] = 8, ["15"] = 8, ["16"] = 8, ["17"] = 8, ["18"] = 8, ["19"] = 8,
        ["20"] = 4,
        ["31"] = 10, ["32"] = 10, ["33"] = 10, ["34"] = 10, ["35"] = 10, ["36"] = 10,
        ["41"] = 16,
    };

    /// <summary>
    /// The element string with each identifier in brackets, such as <c>(01)09506000134352(10)ABC</c>.
    /// Data that does not start with digits is returned unchanged, without group separators.
    /// </summary>
    public static string HumanReadable(string data)
    {
        var result = new StringBuilder(data.Length + 16);
        var pos = 0;
        while (pos < data.Length)
        {
            if (data[pos] == GroupSeparator)
            {
                pos++;
                continue;
            }

            var aiLength = IdentifierLength(data, pos);
            if (aiLength == 0) return data.Replace(GroupSeparator.ToString(), string.Empty);
            result.Append('(').Append(data, pos, aiLength).Append(')');
            int end;
            if (Predefined.TryGetValue(data.Substring(pos, 2), out var total))
            {
                end = Math.Min(data.Length, pos + total);
            }
            else
            {
                end = data.IndexOf(GroupSeparator, pos + aiLength);
                if (end < 0) end = data.Length;
            }

            result.Append(data, pos + aiLength, end - pos - aiLength);
            pos = end;
        }

        return result.ToString();
    }

    /// <summary>How many digits the application identifier at <paramref name="pos"/> has (2, 3 or 4), or 0 if it is not one.</summary>
    private static int IdentifierLength(string data, int pos)
    {
        if (pos + 2 > data.Length || !char.IsDigit(data[pos]) || !char.IsDigit(data[pos + 1])) return 0;
        var length = (data[pos], data[pos + 1]) switch
        {
            ('0' or '1' or '9', _) => 2,
            ('2', '0' or '1' or '2') => 2,
            ('2', _) => 3,
            ('3', '0' or '7') => 2,
            ('3', _) => 4,
            ('4', _) => 3,
            ('7', '1') => 3,
            _ => 4,
        };
        if (pos + length > data.Length) return 0;
        for (var i = pos; i < pos + length; i++)
        {
            if (!char.IsDigit(data[i])) return 0;
        }

        return length;
    }
}
