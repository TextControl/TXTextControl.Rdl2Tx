using System.Text.RegularExpressions;

namespace TextControl.RdlImport.Mapping;

public enum TemplateTokenKind
{
    Text,
    MergeField,
    ReviewNote
}

public sealed record TemplateToken(TemplateTokenKind Kind, string Value);

public static class RdlExpressionClassifier
{
    private static readonly Regex FieldExpression = new(@"^=\s*Fields!(?<name>[A-Za-z_]\w*)\.Value\s*$", RegexOptions.Compiled);
    private static readonly Regex ParameterExpression = new(@"^=\s*Parameters!(?<name>[A-Za-z_]\w*)\.Value\s*$", RegexOptions.Compiled);
    private static readonly Regex QuotedString = new("^=\"(?<text>.*)\"$", RegexOptions.Compiled);
    private static readonly Regex ConcatenationPart = new(
        "(\"(?<text>[^\"]*)\")|((Fields|Parameters)!(?<name>[A-Za-z_]\\w*)\\.Value)",
        RegexOptions.Compiled);

    public static bool IsSupported(string expression)
    {
        return FieldExpression.IsMatch(expression)
            || ParameterExpression.IsMatch(expression)
            || QuotedString.IsMatch(expression)
            || Map(expression).All(token => token.Kind is TemplateTokenKind.Text or TemplateTokenKind.MergeField);
    }

    public static IReadOnlyList<TemplateToken> Map(string value)
    {
        if (!value.StartsWith('='))
        {
            return [new TemplateToken(TemplateTokenKind.Text, value)];
        }

        Match field = FieldExpression.Match(value);
        if (field.Success)
        {
            return [new TemplateToken(TemplateTokenKind.MergeField, field.Groups["name"].Value)];
        }

        Match parameter = ParameterExpression.Match(value);
        if (parameter.Success)
        {
            return [new TemplateToken(TemplateTokenKind.MergeField, parameter.Groups["name"].Value)];
        }

        Match quoted = QuotedString.Match(value);
        if (quoted.Success)
        {
            return [new TemplateToken(TemplateTokenKind.Text, quoted.Groups["text"].Value)];
        }

        string expression = value[1..];
        MatchCollection parts = ConcatenationPart.Matches(expression);
        if (parts.Count == 0)
        {
            return [new TemplateToken(TemplateTokenKind.ReviewNote, value)];
        }

        List<TemplateToken> tokens = [];
        foreach (Match part in parts)
        {
            if (part.Groups["text"].Success)
            {
                tokens.Add(new TemplateToken(TemplateTokenKind.Text, part.Groups["text"].Value));
            }
            else if (part.Groups["name"].Success)
            {
                tokens.Add(new TemplateToken(TemplateTokenKind.MergeField, part.Groups["name"].Value));
            }
        }

        return tokens.Count == 0 ? [new TemplateToken(TemplateTokenKind.ReviewNote, value)] : tokens;
    }
}
