namespace TextControl.RdlImport.Model;

public sealed record RdlReport
{
    public string? Name { get; init; }
    public string NamespaceUri { get; init; } = "";
    public RdlPageSettings PageSettings { get; init; } = new();
    public IReadOnlyList<RdlDataSet> DataSets { get; init; } = [];
    public IReadOnlyList<RdlParameter> Parameters { get; init; } = [];
    public IReadOnlyList<RdlVariable> Variables { get; init; } = [];
    public IReadOnlyList<RdlEmbeddedImage> EmbeddedImages { get; init; } = [];
    public IReadOnlyList<RdlReportItem> BodyItems { get; init; } = [];
    public IReadOnlyList<RdlReportItem> HeaderItems { get; init; } = [];
    public IReadOnlyList<RdlReportItem> FooterItems { get; init; } = [];
}

public sealed record RdlDataSet(string Name, IReadOnlyList<string> Fields);

public sealed record RdlParameter(string Name, string? DataType);

public sealed record RdlVariable(string Name, string Value);

public sealed record RdlEmbeddedImage(string Name, string MimeType, byte[] Data);

public abstract record RdlReportItem
{
    public string Name { get; init; } = "";
    public RdlLength Top { get; init; } = RdlLength.Zero;
    public RdlLength Left { get; init; } = RdlLength.Zero;
    public RdlLength Width { get; init; } = RdlLength.Zero;
    public RdlLength Height { get; init; } = RdlLength.Zero;
    public bool HasExplicitLocation { get; init; }
}

public sealed record RdlTextbox : RdlReportItem
{
    public string Value { get; init; } = "";
    public RdlTextStyle Style { get; init; } = new();
}

public sealed record RdlTextStyle
{
    public string? FontFamily { get; init; }
    public string? FontSize { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikeout { get; init; }
    public string? Color { get; init; }
    public string? Format { get; init; }
    public RdlTextAlignment? TextAlign { get; init; }
    public string? BackgroundColor { get; init; }
    public string? BorderStyle { get; init; }
    public string? BorderColor { get; init; }
    public string? BorderWidth { get; init; }
    public RdlBorder? TopBorder { get; init; }
    public RdlBorder? RightBorder { get; init; }
    public RdlBorder? BottomBorder { get; init; }
    public RdlBorder? LeftBorder { get; init; }
    public string? VerticalAlign { get; init; }
    public string? PaddingLeft { get; init; }
    public string? PaddingRight { get; init; }
    public string? PaddingTop { get; init; }
    public string? PaddingBottom { get; init; }

    public bool HasFormatting => FontFamily is not null || FontSize is not null || Bold || Italic || Underline || Strikeout || Color is not null || Format is not null || TextAlign is not null || BackgroundColor is not null || BorderStyle is not null || BorderColor is not null || BorderWidth is not null || TopBorder is not null || RightBorder is not null || BottomBorder is not null || LeftBorder is not null || VerticalAlign is not null || PaddingLeft is not null || PaddingRight is not null || PaddingTop is not null || PaddingBottom is not null;
}

public sealed record RdlBorder(string? Style, string? Color, string? Width);

public enum RdlTextAlignment
{
    Left,
    Center,
    Right,
    General
}

public sealed record RdlTablix : RdlReportItem
{
    public string? DataSetName { get; init; }
    public IReadOnlyList<RdlTablixColumn> Columns { get; init; } = [];
    public IReadOnlyList<RdlTablixRow> Rows { get; init; } = [];
}

public sealed record RdlTablixColumn(RdlLength Width);

public sealed record RdlTablixRow(RdlLength Height, IReadOnlyList<RdlTablixCell> Cells, RdlTablixMember? Member = null);

public sealed record RdlTablixMember(string? GroupName, bool IsDetail, bool KeepWithGroupAfter, bool RepeatOnNewPage);

public sealed record RdlTablixCell(IReadOnlyList<RdlReportItem> Items, int ColumnSpan = 1);

public sealed record RdlImage : RdlReportItem
{
    public string? Source { get; init; }
    public string? Value { get; init; }
    public string? MimeType { get; init; }
}

public sealed record RdlLine : RdlReportItem;

public sealed record RdlSubreport : RdlReportItem
{
    public string ReportName { get; init; } = "";
    public IReadOnlyList<RdlSubreportParameter> Parameters { get; init; } = [];
}

public sealed record RdlSubreportParameter(string Name, string Value);

public sealed record RdlUnsupportedItem : RdlReportItem
{
    public string ElementName { get; init; } = "";
}
