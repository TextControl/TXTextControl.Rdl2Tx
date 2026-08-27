using TextControl.RdlImport.Model;

namespace TextControl.RdlImport.Generation;

public sealed record TemplateDocument
{
    public RdlPageSettings PageSettings { get; init; } = new();
    public IReadOnlyList<TemplateBlock> HeaderBlocks { get; init; } = [];
    public IReadOnlyList<TemplateBlock> BodyBlocks { get; init; } = [];
    public IReadOnlyList<TemplateBlock> FooterBlocks { get; init; } = [];
}

public abstract record TemplateBlock;

public sealed record TemplateParagraph(IReadOnlyList<TemplateInline> Inlines, TemplateTextStyle Style, string? SourceName = null, double? LeftIndentTwips = null, double? RightIndentTwips = null, double? BottomDistanceTwips = null, double? TopDistanceTwips = null) : TemplateBlock;

public sealed record TemplateTable(string Name, string? DataSetName, IReadOnlyList<TemplateTableColumn> Columns, IReadOnlyList<TemplateTableRow> Rows, int? DetailRowIndex, double? LeftIndentTwips = null, int? DetailRowEndIndex = null) : TemplateBlock;

public sealed record TemplateImage(string Name, byte[] Data, string MimeType, bool IsPositioned, double LeftTwips, double TopTwips, double WidthTwips, double HeightTwips, bool DisplaceText = true) : TemplateBlock;

public sealed record TemplateTableColumn(double WidthTwips);

public sealed record TemplateTableRow(IReadOnlyList<TemplateTableCell> Cells, double? MinimumHeightTwips = null);

public sealed record TemplateTableCell(IReadOnlyList<TemplateBlock> Blocks, TemplateCellStyle? CellStyle = null, int ColumnSpan = 1);

public sealed record TemplateCellStyle(string? BackgroundColor, TemplateBorder? Border, TemplateBorder? TopBorder, TemplateBorder? RightBorder, TemplateBorder? BottomBorder, TemplateBorder? LeftBorder, TemplateVerticalAlignment? VerticalAlignment, double? PaddingLeftTwips, double? PaddingRightTwips, double? PaddingTopTwips, double? PaddingBottomTwips);

public sealed record TemplateBorder(string? Style, string? Color, double? WidthTwips);

public sealed record TemplateTextStyle(string? FontFamily, double? FontSizeTwips, bool Bold, bool Italic, bool Underline, bool Strikeout, string? Color, TemplateTextAlignment? Alignment)
{
    public static TemplateTextStyle Default { get; } = new(null, null, false, false, false, false, null, null);

    public bool HasFormatting => FontFamily is not null || FontSizeTwips is not null || Bold || Italic || Underline || Strikeout || Color is not null;
    public bool HasParagraphFormatting => Alignment is not null;
}

public enum TemplateTextAlignment
{
    Left,
    Center,
    Right,
    General
}

public enum TemplateVerticalAlignment
{
    Top,
    Middle,
    Bottom
}

public abstract record TemplateInline;

public sealed record TemplateText(string Text) : TemplateInline;

public sealed record TemplateMergeField(string Name) : TemplateInline;

public sealed record TemplateIncludeTextField(string Source) : TemplateInline;

public sealed record TemplateReviewNote(string Text) : TemplateInline;

public enum TxTemplateFormat
{
    Docx,
    InternalUnicode
}
