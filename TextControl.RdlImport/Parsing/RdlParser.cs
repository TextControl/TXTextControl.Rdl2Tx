using System.Xml.Linq;
using TextControl.RdlImport.Model;

namespace TextControl.RdlImport.Parsing;

public sealed class RdlParser
{
    public RdlReport ParseFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Parse(stream, Path.GetFileNameWithoutExtension(path));
    }

    public RdlReport Parse(Stream stream, string? reportName = null)
    {
        XDocument document = XDocument.Load(stream, LoadOptions.SetLineInfo);
        XElement root = document.Root ?? throw new InvalidDataException("RDL document has no root element.");
        XNamespace ns = root.Name.Namespace;
        IReadOnlyList<RdlVariable> variables = ParseVariables(root, ns);
        IReadOnlyDictionary<string, string> literalVariables = variables.ToDictionary(variable => variable.Name, variable => variable.Value, StringComparer.OrdinalIgnoreCase);
        XElement[] reportSections = root.Element(ns + "ReportSections")?
            .Elements(ns + "ReportSection")
            .ToArray() ?? [];

        return new RdlReport
        {
            Name = reportName,
            NamespaceUri = ns.NamespaceName,
            PageSettings = ParsePageSettings(root, ns, reportSections),
            DataSets = ParseDataSets(root, ns),
            Parameters = ParseParameters(root, ns),
            Variables = variables,
            EmbeddedImages = ParseEmbeddedImages(root, ns),
            HeaderItems = ParseHeaderItems(root, reportSections, ns, literalVariables),
            FooterItems = ParseFooterItems(root, reportSections, ns, literalVariables),
            BodyItems = ParseBodyItems(root, reportSections, ns, literalVariables)
        };
    }

    private static RdlPageSettings ParsePageSettings(XElement root, XNamespace ns, IReadOnlyList<XElement> reportSections)
    {
        XElement? page = reportSections
            .Select(section => section.Element(ns + "Page"))
            .FirstOrDefault(sectionPage => sectionPage is not null)
            ?? root.Element(ns + "Page");

        return new RdlPageSettings
        {
            Width = RdlLength.Parse(page?.Element(ns + "PageWidth")?.Value),
            Height = RdlLength.Parse(page?.Element(ns + "PageHeight")?.Value),
            LeftMargin = RdlLength.Parse(page?.Element(ns + "LeftMargin")?.Value),
            RightMargin = RdlLength.Parse(page?.Element(ns + "RightMargin")?.Value),
            TopMargin = RdlLength.Parse(page?.Element(ns + "TopMargin")?.Value),
            BottomMargin = RdlLength.Parse(page?.Element(ns + "BottomMargin")?.Value)
        };
    }

    private static IReadOnlyList<RdlReportItem> ParseHeaderItems(XElement root, IReadOnlyList<XElement> reportSections, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        XElement? rootHeaderItems = root.Element(ns + "Page")?.Element(ns + "PageHeader")?.Element(ns + "ReportItems");
        IEnumerable<XElement?> sectionHeaderItems = reportSections.Select(section => section.Element(ns + "Page")?.Element(ns + "PageHeader")?.Element(ns + "ReportItems"));
        return ParseReportItemCollections(sectionHeaderItems.Prepend(rootHeaderItems), ns, variables);
    }

    private static IReadOnlyList<RdlReportItem> ParseFooterItems(XElement root, IReadOnlyList<XElement> reportSections, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        XElement? rootFooterItems = root.Element(ns + "Page")?.Element(ns + "PageFooter")?.Element(ns + "ReportItems");
        IEnumerable<XElement?> sectionFooterItems = reportSections.Select(section => section.Element(ns + "Page")?.Element(ns + "PageFooter")?.Element(ns + "ReportItems"));
        return ParseReportItemCollections(sectionFooterItems.Prepend(rootFooterItems), ns, variables);
    }

    private static IReadOnlyList<RdlReportItem> ParseBodyItems(XElement root, IReadOnlyList<XElement> reportSections, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        XElement? rootBodyItems = root.Element(ns + "Body")?.Element(ns + "ReportItems");
        IEnumerable<XElement?> sectionBodyItems = reportSections.Select(section => section.Element(ns + "Body")?.Element(ns + "ReportItems"));
        return ParseReportItemCollections(sectionBodyItems.Prepend(rootBodyItems), ns, variables);
    }

    private static IReadOnlyList<RdlReportItem> ParseReportItemCollections(IEnumerable<XElement?> reportItems, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        return reportItems
            .Where(collection => collection is not null)
            .SelectMany(collection => ParseReportItems(collection, ns, variables))
            .OrderBy(item => item.Top.ToTwips())
            .ThenBy(item => item.Left.ToTwips())
            .ToArray();
    }

    private static IReadOnlyList<RdlDataSet> ParseDataSets(XElement root, XNamespace ns)
    {
        return root.Element(ns + "DataSets")?
            .Elements(ns + "DataSet")
            .Select(dataSet => new RdlDataSet(
                RequiredName(dataSet),
                dataSet.Element(ns + "Fields")?
                    .Elements(ns + "Field")
                    .Select(RequiredName)
                    .ToArray() ?? []))
            .ToArray() ?? [];
    }

    private static IReadOnlyList<RdlParameter> ParseParameters(XElement root, XNamespace ns)
    {
        return root.Element(ns + "ReportParameters")?
            .Elements(ns + "ReportParameter")
            .Select(parameter => new RdlParameter(
                RequiredName(parameter),
                parameter.Element(ns + "DataType")?.Value))
            .ToArray() ?? [];
    }

    private static IReadOnlyList<RdlVariable> ParseVariables(XElement root, XNamespace ns)
    {
        return root.Element(ns + "Variables")?
            .Elements(ns + "Variable")
            .Select(variable => new RdlVariable(
                RequiredName(variable),
                variable.Element(ns + "Value")?.Value.Trim() ?? ""))
            .ToArray() ?? [];
    }

    private static IReadOnlyList<RdlEmbeddedImage> ParseEmbeddedImages(XElement root, XNamespace ns)
    {
        return root.Element(ns + "EmbeddedImages")?
            .Elements(ns + "EmbeddedImage")
            .Select(image => new RdlEmbeddedImage(
                RequiredName(image),
                image.Element(ns + "MIMEType")?.Value ?? "image/png",
                Convert.FromBase64String((image.Element(ns + "ImageData")?.Value ?? "").Trim())))
            .ToArray() ?? [];
    }

    private static IReadOnlyList<RdlReportItem> ParseReportItems(XElement? reportItems, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        if (reportItems is null)
        {
            return [];
        }

        return reportItems.Elements()
            .Select(item => ParseReportItem(item, ns, variables))
            .Where(item => item is not null)
            .Cast<RdlReportItem>()
            .OrderBy(item => item.Top.ToTwips())
            .ThenBy(item => item.Left.ToTwips())
            .ToArray();
    }

    private static RdlReportItem? ParseReportItem(XElement item, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        RdlReportItem parsed = item.Name.LocalName switch
        {
            "Textbox" => ParseTextbox(item, ns, variables),
            "Tablix" => ParseTablix(item, ns, variables),
            "Image" => ParseImage(item, ns),
            "Line" => new RdlLine(),
            "Subreport" => ParseSubreport(item, ns),
            _ => new RdlUnsupportedItem { ElementName = item.Name.LocalName }
        };

        return parsed with
        {
            Name = RequiredName(item),
            Top = RdlLength.Parse(item.Element(ns + "Top")?.Value),
            Left = RdlLength.Parse(item.Element(ns + "Left")?.Value),
            Width = RdlLength.Parse(item.Element(ns + "Width")?.Value),
            Height = RdlLength.Parse(item.Element(ns + "Height")?.Value),
            HasExplicitLocation = item.Element(ns + "Top") is not null || item.Element(ns + "Left") is not null
        };
    }

    private static RdlTextbox ParseTextbox(XElement item, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        XElement? textRunStyle = item.Descendants(ns + "TextRun").FirstOrDefault()?.Element(ns + "Style");
        XElement? paragraphStyle = item.Descendants(ns + "Paragraph").FirstOrDefault()?.Element(ns + "Style");
        XElement? itemStyle = item.Element(ns + "Style");

        return new RdlTextbox
        {
            Value = item.Descendants(ns + "Value").FirstOrDefault()?.Value ?? "",
            Style = new RdlTextStyle
            {
                FontFamily = FirstStyleValue(ns, "FontFamily", textRunStyle, paragraphStyle, itemStyle),
                FontSize = FirstStyleValue(ns, "FontSize", textRunStyle, paragraphStyle, itemStyle),
                Bold = string.Equals(FirstStyleValue(ns, "FontWeight", textRunStyle, paragraphStyle, itemStyle), "Bold", StringComparison.OrdinalIgnoreCase),
                Italic = string.Equals(FirstStyleValue(ns, "FontStyle", textRunStyle, paragraphStyle, itemStyle), "Italic", StringComparison.OrdinalIgnoreCase),
                Underline = IsUnderline(FirstStyleValue(ns, "TextDecoration", textRunStyle, paragraphStyle, itemStyle)),
                Strikeout = IsStrikeout(FirstStyleValue(ns, "TextDecoration", textRunStyle, paragraphStyle, itemStyle)),
                Color = ResolveVariableReference(FirstStyleValue(ns, "Color", textRunStyle, paragraphStyle, itemStyle), variables),
                Format = FirstStyleValue(ns, "Format", textRunStyle, paragraphStyle, itemStyle),
                TextAlign = ParseTextAlignment(FirstStyleValue(ns, "TextAlign", paragraphStyle, itemStyle, textRunStyle)),
                BackgroundColor = ResolveVariableReference(FirstStyleValue(ns, "BackgroundColor", itemStyle), variables),
                BorderStyle = FirstStyleValue(ns, "Style", itemStyle?.Element(ns + "Border"), itemStyle),
                BorderColor = ResolveVariableReference(FirstStyleValue(ns, "Color", itemStyle?.Element(ns + "Border")), variables),
                BorderWidth = FirstStyleValue(ns, "Width", itemStyle?.Element(ns + "Border"), itemStyle),
                TopBorder = ParseBorder(itemStyle?.Element(ns + "TopBorder"), ns, variables),
                RightBorder = ParseBorder(itemStyle?.Element(ns + "RightBorder"), ns, variables),
                BottomBorder = ParseBorder(itemStyle?.Element(ns + "BottomBorder"), ns, variables),
                LeftBorder = ParseBorder(itemStyle?.Element(ns + "LeftBorder"), ns, variables),
                VerticalAlign = FirstStyleValue(ns, "VerticalAlign", itemStyle),
                PaddingLeft = FirstStyleValue(ns, "PaddingLeft", itemStyle),
                PaddingRight = FirstStyleValue(ns, "PaddingRight", itemStyle),
                PaddingTop = FirstStyleValue(ns, "PaddingTop", itemStyle),
                PaddingBottom = FirstStyleValue(ns, "PaddingBottom", itemStyle)
            }
        };
    }

    private static RdlBorder? ParseBorder(XElement? border, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        if (border is null)
        {
            return null;
        }

        return new RdlBorder(
            border.Element(ns + "Style")?.Value,
            ResolveVariableReference(border.Element(ns + "Color")?.Value, variables),
            border.Element(ns + "Width")?.Value);
    }

    private static string? FirstStyleValue(XNamespace ns, string name, params XElement?[] styles)
    {
        return styles
            .Select(style => style?.Element(ns + name)?.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    private static bool IsUnderline(string? value)
    {
        return string.Equals(value, "Underline", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStrikeout(string? value)
    {
        return value?.Trim().ToLowerInvariant() is "linethrough" or "line-through" or "strikethrough" or "strike-through";
    }

    private static RdlTextAlignment? ParseTextAlignment(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "left" => RdlTextAlignment.Left,
            "center" => RdlTextAlignment.Center,
            "right" => RdlTextAlignment.Right,
            "general" => RdlTextAlignment.General,
            _ => null
        };
    }

    private static string? ResolveVariableReference(string? value, IReadOnlyDictionary<string, string> variables)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        string trimmed = value.Trim();
        const string prefix = "=Variables!";
        const string suffix = ".Value";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            string variableName = trimmed[prefix.Length..^suffix.Length];
            return variables.TryGetValue(variableName, out string? resolvedValue) ? resolvedValue : value;
        }

        return value;
    }

    private static RdlTablix ParseTablix(XElement item, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        XElement? tablixBody = item.Element(ns + "TablixBody");

        IReadOnlyList<RdlTablixColumn> columns = tablixBody?
            .Element(ns + "TablixColumns")?
            .Elements(ns + "TablixColumn")
            .Select(column => new RdlTablixColumn(RdlLength.Parse(column.Element(ns + "Width")?.Value)))
            .ToArray() ?? [];

        IReadOnlyList<RdlTablixMember> rowMembers = ParseTablixRowMembers(item, ns);

        IReadOnlyList<RdlTablixRow> rows = tablixBody?
            .Element(ns + "TablixRows")?
            .Elements(ns + "TablixRow")
            .Select((row, index) => new { Row = row, Index = index })
            .Select(rowInfo => new RdlTablixRow(
                RdlLength.Parse(rowInfo.Row.Element(ns + "Height")?.Value),
                rowInfo.Row.Element(ns + "TablixCells")?
                    .Elements(ns + "TablixCell")
                    .Select(cell =>
                    {
                        XElement? cellContents = cell.Element(ns + "CellContents");
                        int columnSpan = int.TryParse(cellContents?.Element(ns + "ColSpan")?.Value, out int parsedColumnSpan)
                            ? Math.Max(1, parsedColumnSpan)
                            : 1;
                        return new RdlTablixCell(ParseCellContents(cellContents, ns, variables), columnSpan);
                    })
                    .ToArray() ?? [],
                rowInfo.Index < rowMembers.Count ? rowMembers[rowInfo.Index] : null))
            .ToArray() ?? [];

        return new RdlTablix
        {
            DataSetName = item.Element(ns + "DataSetName")?.Value,
            Columns = columns,
            Rows = rows
        };
    }

    private static IReadOnlyList<RdlTablixMember> ParseTablixRowMembers(XElement tablix, XNamespace ns)
    {
        XElement? rootMembers = tablix
            .Element(ns + "TablixRowHierarchy")?
            .Element(ns + "TablixMembers");
        if (rootMembers is null)
        {
            return [];
        }

        List<RdlTablixMember> members = [];
        foreach (XElement member in rootMembers.Elements(ns + "TablixMember"))
        {
            AddLeafMembers(member, ns, members, null);
        }

        return members;
    }

    private static void AddLeafMembers(XElement member, XNamespace ns, List<RdlTablixMember> members, RdlTablixMember? inheritedGroup)
    {
        XElement? group = member.Element(ns + "Group");
        bool isDetailGroup = group is not null
            && !(group.Element(ns + "GroupExpressions")?.Elements(ns + "GroupExpression").Any() ?? false);
        RdlTablixMember? currentGroup = group is null
            ? inheritedGroup
            : new RdlTablixMember(
                group.Attribute("Name")?.Value,
                isDetailGroup,
                string.Equals(member.Element(ns + "KeepWithGroup")?.Value, "After", StringComparison.OrdinalIgnoreCase),
                string.Equals(member.Element(ns + "RepeatOnNewPage")?.Value, "true", StringComparison.OrdinalIgnoreCase));

        XElement? childMembers = member.Element(ns + "TablixMembers");
        if (childMembers is not null)
        {
            foreach (XElement child in childMembers.Elements(ns + "TablixMember"))
            {
                AddLeafMembers(child, ns, members, currentGroup);
            }

            return;
        }

        members.Add(currentGroup ?? new RdlTablixMember(
            null,
            false,
            string.Equals(member.Element(ns + "KeepWithGroup")?.Value, "After", StringComparison.OrdinalIgnoreCase),
            string.Equals(member.Element(ns + "RepeatOnNewPage")?.Value, "true", StringComparison.OrdinalIgnoreCase)));
    }

    private static IReadOnlyList<RdlReportItem> ParseCellContents(XElement? cellContents, XNamespace ns, IReadOnlyDictionary<string, string> variables)
    {
        if (cellContents is null)
        {
            return [];
        }

        return cellContents.Element(ns + "ReportItems") is XElement reportItems
            ? ParseReportItems(reportItems, ns, variables)
            : cellContents.Elements()
                .Where(element => element.Name != ns + "ColSpan" && element.Name != ns + "RowSpan")
                .Select(element => ParseReportItem(element, ns, variables))
                .Where(item => item is not null)
                .Cast<RdlReportItem>()
                .OrderBy(item => item.Top.ToTwips())
                .ThenBy(item => item.Left.ToTwips())
                .ToArray();
    }

    private static RdlSubreport ParseSubreport(XElement item, XNamespace ns)
    {
        return new RdlSubreport
        {
            ReportName = item.Element(ns + "ReportName")?.Value.Trim() ?? "",
            Parameters = item.Element(ns + "Parameters")?
                .Elements(ns + "Parameter")
                .Select(parameter => new RdlSubreportParameter(
                    RequiredName(parameter),
                    parameter.Element(ns + "Value")?.Value.Trim() ?? ""))
                .ToArray() ?? []
        };
    }

    private static RdlImage ParseImage(XElement item, XNamespace ns)
    {
        return new RdlImage
        {
            Source = item.Element(ns + "Source")?.Value,
            Value = item.Element(ns + "Value")?.Value,
            MimeType = item.Element(ns + "MIMEType")?.Value
        };
    }

    private static string RequiredName(XElement element)
    {
        return element.Attribute("Name")?.Value ?? element.Name.LocalName;
    }
}
