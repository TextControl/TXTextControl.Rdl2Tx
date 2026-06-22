using System.Globalization;
using System.Text.RegularExpressions;

namespace TextControl.RdlImport.Model;

public readonly record struct RdlLength(double Value, string Unit)
{
    private static readonly Regex LengthPattern = new(
        @"^\s*(?<value>-?\d+(?:\.\d+)?)\s*(?<unit>in|cm|mm|pt)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static RdlLength Zero { get; } = new(0, "in");

    public static RdlLength Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Zero;
        }

        Match match = LengthPattern.Match(value);
        if (!match.Success)
        {
            throw new FormatException($"Unsupported RDL length value '{value}'.");
        }

        return new RdlLength(
            double.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture),
            match.Groups["unit"].Success ? match.Groups["unit"].Value.ToLowerInvariant() : "in");
    }

    public double ToTwips() => Unit switch
    {
        "in" => Value * 1440,
        "cm" => Value / 2.54 * 1440,
        "mm" => Value / 25.4 * 1440,
        "pt" => Value * 20,
        _ => Value * 1440
    };

    public override string ToString() => $"{Value.ToString(CultureInfo.InvariantCulture)}{Unit}";
}
