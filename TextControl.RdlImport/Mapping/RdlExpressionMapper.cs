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
    private static readonly Regex FieldExpression = new(@"^\s*Fields!(?<name>[A-Za-z_]\w*)\.Value\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ParameterExpression = new(@"^\s*Parameters!(?<name>[A-Za-z_]\w*)\.Value\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex QuotedString = new("^\\s*\"(?<text>(?:\"\"|[^\"])*)\"\\s*$", RegexOptions.Compiled);
    private static readonly Regex FunctionExpression = new(@"^\s*(?<name>(?:Code\.)?[A-Za-z_]\w*)\s*\((?<arguments>.*)\)\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static bool IsSupported(string expression)
    {
        return Map(expression).All(token => token.Kind is TemplateTokenKind.Text or TemplateTokenKind.MergeField);
    }

    public static IReadOnlyList<TemplateToken> Map(string value)
    {
        if (!value.StartsWith('='))
        {
            return [new TemplateToken(TemplateTokenKind.Text, value)];
        }

        string expression = value[1..].Trim();
        IReadOnlyList<string> parts = SplitTopLevel(expression, '+', '&');
        if (parts.Count == 0)
        {
            return [new TemplateToken(TemplateTokenKind.ReviewNote, value)];
        }

        List<TemplateToken> tokens = [];
        foreach (string part in parts)
        {
            IReadOnlyList<TemplateToken> mappedPart = MapOperand(part);
            if (mappedPart.Any(token => token.Kind == TemplateTokenKind.ReviewNote))
            {
                return [new TemplateToken(TemplateTokenKind.ReviewNote, value)];
            }

            tokens.AddRange(mappedPart);
        }

        return tokens.Count == 0
            ? [new TemplateToken(TemplateTokenKind.ReviewNote, value)]
            : tokens;
    }

    private static IReadOnlyList<TemplateToken> MapOperand(string operand)
    {
        Match field = FieldExpression.Match(operand);
        if (field.Success)
        {
            return [new TemplateToken(TemplateTokenKind.MergeField, field.Groups["name"].Value)];
        }

        Match parameter = ParameterExpression.Match(operand);
        if (parameter.Success)
        {
            return [new TemplateToken(TemplateTokenKind.MergeField, parameter.Groups["name"].Value)];
        }

        Match quoted = QuotedString.Match(operand);
        if (quoted.Success)
        {
            return [new TemplateToken(TemplateTokenKind.Text, quoted.Groups["text"].Value.Replace("\"\"", "\"", StringComparison.Ordinal))];
        }

        Match function = FunctionExpression.Match(operand);
        if (!function.Success)
        {
            return [new TemplateToken(TemplateTokenKind.ReviewNote, operand.Trim())];
        }

        string functionName = function.Groups["name"].Value;
        IReadOnlyList<string> arguments = SplitTopLevel(function.Groups["arguments"].Value, ',');

        if (functionName.Equals("Today", StringComparison.OrdinalIgnoreCase)
            || functionName.Equals("Now", StringComparison.OrdinalIgnoreCase))
        {
            return [new TemplateToken(TemplateTokenKind.MergeField, functionName)];
        }

        if (functionName.Equals("CStr", StringComparison.OrdinalIgnoreCase)
            || functionName.Equals("CDate", StringComparison.OrdinalIgnoreCase)
            || functionName.Equals("CInt", StringComparison.OrdinalIgnoreCase)
            || functionName.Equals("Format", StringComparison.OrdinalIgnoreCase))
        {
            return arguments.Count == 0
                ? [new TemplateToken(TemplateTokenKind.ReviewNote, operand.Trim())]
                : MapOperand(arguments[0]);
        }

        if (functionName.StartsWith("Code.", StringComparison.OrdinalIgnoreCase))
        {
            string shortFunctionName = functionName["Code.".Length..];
            string[] inputNames = arguments
                .Select(MapOperand)
                .Where(mapped => mapped.All(token => token.Kind != TemplateTokenKind.ReviewNote))
                .SelectMany(mapped => mapped)
                .Where(token => token.Kind == TemplateTokenKind.MergeField)
                .Select(token => token.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string? literalKey = arguments
                .Select(argument => QuotedString.Match(argument))
                .Where(match => match.Success)
                .Select(match => match.Groups["text"].Value.Replace("\"\"", "\"", StringComparison.Ordinal))
                .FirstOrDefault();
            string placeholderName = inputNames.Length > 0
                ? $"{shortFunctionName}_{string.Join("_", inputNames)}"
                : string.IsNullOrWhiteSpace(literalKey)
                    ? shortFunctionName
                    : SanitizeMergeFieldName(literalKey);
            return [new TemplateToken(TemplateTokenKind.MergeField, placeholderName)];
        }

        return [new TemplateToken(TemplateTokenKind.ReviewNote, operand.Trim())];
    }

    private static string SanitizeMergeFieldName(string value)
    {
        string sanitized = new(value.Select(character => char.IsLetterOrDigit(character) || character == '_'
            ? character
            : '_').ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "Expression" : sanitized;
    }

    private static IReadOnlyList<string> SplitTopLevel(string value, params char[] separators)
    {
        List<string> parts = [];
        int start = 0;
        int depth = 0;
        bool inString = false;

        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            if (character == '"')
            {
                if (inString && index + 1 < value.Length && value[index + 1] == '"')
                {
                    index++;
                    continue;
                }

                inString = !inString;
                continue;
            }

            if (inString)
            {
                continue;
            }

            if (character == '(')
            {
                depth++;
                continue;
            }

            if (character == ')')
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (depth == 0 && separators.Contains(character))
            {
                string part = value[start..index].Trim();
                if (part.Length > 0)
                {
                    parts.Add(part);
                }
                start = index + 1;
            }
        }

        string finalPart = value[start..].Trim();
        if (finalPart.Length > 0)
        {
            parts.Add(finalPart);
        }

        return parts;
    }
}
