namespace TextControl.RdlImport.Model;

public sealed record RdlPageSettings
{
    public RdlLength Width { get; init; } = RdlLength.Parse("8.5in");
    public RdlLength Height { get; init; } = RdlLength.Parse("11in");
    public RdlLength LeftMargin { get; init; } = RdlLength.Parse("0.5in");
    public RdlLength RightMargin { get; init; } = RdlLength.Parse("0.5in");
    public RdlLength TopMargin { get; init; } = RdlLength.Parse("0.5in");
    public RdlLength BottomMargin { get; init; } = RdlLength.Parse("0.5in");
}
