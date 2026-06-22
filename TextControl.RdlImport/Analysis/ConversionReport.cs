namespace TextControl.RdlImport.Analysis;

public sealed record ConversionReport
{
    public string? ReportName { get; init; }
    public int QualityScore { get; init; }
    public int TextboxCount { get; init; }
    public int TablixCount { get; init; }
    public int ImageCount { get; init; }
    public int LineCount { get; init; }
    public IReadOnlyList<string> Supported { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Unsupported { get; init; } = [];
}
