using TextControl.RdlImport.Generation;
using TextControl.RdlImport.Model;

namespace TextControl.RdlImport.Mapping;

public sealed class RdlTemplateMapper
{
    public TemplateDocument Map(RdlReport report)
    {
        IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages = report.EmbeddedImages.ToDictionary(image => image.Name, StringComparer.OrdinalIgnoreCase);

        return new TemplateDocument
        {
            PageSettings = report.PageSettings,
            HeaderBlocks = MapItems(report.HeaderItems, report.PageSettings, embeddedImages),
            BodyBlocks = MapItems(report.BodyItems, report.PageSettings, embeddedImages),
            FooterBlocks = MapItems(report.FooterItems, report.PageSettings, embeddedImages)
        };
    }

    private static IReadOnlyList<TemplateBlock> MapItems(IEnumerable<RdlReportItem> items, RdlPageSettings pageSettings, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        List<TemplateBlock> blocks = [];
        AddItems(items, blocks, pageSettings, embeddedImages);
        return blocks;
    }

    private static void AddItems(IEnumerable<RdlReportItem> items, List<TemplateBlock> blocks, RdlPageSettings pageSettings, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        RdlReportItem[] orderedItems = items.ToArray();
        int index = 0;
        int layoutTableIndex = 1;

        while (index < orderedItems.Length)
        {
            if (orderedItems[index] is RdlTextbox)
            {
                List<RdlTextbox> textboxRun = [];
                while (index < orderedItems.Length && orderedItems[index] is RdlTextbox textbox)
                {
                    textboxRun.Add(textbox);
                    index++;
                }

                layoutTableIndex = AddTextboxRows(textboxRun, blocks, pageSettings, layoutTableIndex);

                continue;
            }

            RdlReportItem item = orderedItems[index];
            switch (item)
            {
                case RdlTablix tablix:
                    blocks.Add(MapTable(tablix, pageSettings, embeddedImages));
                    break;
                case RdlImage image:
                    blocks.Add(MapImage(image, pageSettings, embeddedImages));
                    break;
                case RdlLine line:
                    blocks.Add(new TemplateParagraph([new TemplateText(new string('-', 60))], TemplateTextStyle.Default, line.Name));
                    break;
                case RdlSubreport subreport:
                    blocks.Add(MapSubreport(subreport));
                    break;
                case RdlUnsupportedItem unsupported:
                    blocks.Add(new TemplateParagraph([new TemplateReviewNote($"Unsupported {unsupported.ElementName}: {unsupported.Name}")], TemplateTextStyle.Default, unsupported.Name));
                    break;
            }

            index++;
        }
    }

    private static int AddTextboxRows(IReadOnlyList<RdlTextbox> textboxes, List<TemplateBlock> blocks, RdlPageSettings pageSettings, int layoutTableIndex)
    {
        foreach (RdlTextbox[] rowTextboxes in textboxes
            .GroupBy(textbox => textbox.Top.ToTwips(), new TwipRowComparer())
            .OrderBy(group => group.Min(textbox => textbox.Top.ToTwips()))
            .Select(group => group.OrderBy(textbox => textbox.Left.ToTwips()).ToArray()))
        {
            if (rowTextboxes.Length == 1)
            {
                blocks.Add(MapTextboxParagraph(rowTextboxes[0], pageSettings));
                continue;
            }

            blocks.Add(MapPositionedRowTable(rowTextboxes, layoutTableIndex));
            layoutTableIndex++;
        }

        return layoutTableIndex;
    }

    private static TemplateTable MapPositionedRowTable(IReadOnlyList<RdlTextbox> textboxes, int layoutTableIndex)
    {
        RdlTextbox[] orderedTextboxes = textboxes.OrderBy(textbox => textbox.Left.ToTwips()).ToArray();
        List<TemplateTableColumn> columns = [];
        List<TemplateTableCell> cells = [];

        double tableLeft = orderedTextboxes[0].Left.ToTwips();
        double currentLeft = tableLeft;
        foreach (RdlTextbox textbox in orderedTextboxes)
        {
            double textboxLeft = textbox.Left.ToTwips();
            if (textboxLeft > currentLeft)
            {
                columns.Add(new TemplateTableColumn(textboxLeft - currentLeft));
                cells.Add(EmptyCell());
            }

            columns.Add(new TemplateTableColumn(Math.Max(1, textbox.Width.ToTwips())));
            cells.Add(MapLayoutCell([textbox]));
            currentLeft = textboxLeft + textbox.Width.ToTwips();
        }

        return new TemplateTable(
            $"LayoutTextboxes{layoutTableIndex}",
            null,
            columns,
            [new TemplateTableRow(cells)],
            null,
            tableLeft);
    }

    private static TemplateParagraph MapTextboxParagraph(RdlTextbox textbox, RdlPageSettings pageSettings)
    {
        TemplateTextStyle style = MapStyle(textbox.Style);
        if (style.Alignment is null && IsRightSidePositionedTextbox(textbox, pageSettings))
        {
            style = style with { Alignment = TemplateTextAlignment.Right };
        }

        double? leftIndentTwips = textbox.Left.ToTwips() > 0 ? textbox.Left.ToTwips() : null;
        double? rightIndentTwips = MapRightIndent(textbox, pageSettings);
        double? bottomDistanceTwips = MapBottomDistance(textbox, style);
        return new TemplateParagraph(MapText(textbox.Value), style, textbox.Name, leftIndentTwips, rightIndentTwips, bottomDistanceTwips);
    }

    private static TemplateBlock MapImage(RdlImage image, RdlPageSettings pageSettings, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        if (string.Equals(image.Source, "Embedded", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(image.Value)
            && embeddedImages.TryGetValue(image.Value, out RdlEmbeddedImage? embeddedImage))
        {
            return new TemplateImage(
                image.Name,
                embeddedImage.Data,
                string.IsNullOrWhiteSpace(image.MimeType) ? embeddedImage.MimeType : image.MimeType,
                image.HasExplicitLocation,
                pageSettings.LeftMargin.ToTwips() + image.Left.ToTwips(),
                pageSettings.TopMargin.ToTwips() + image.Top.ToTwips(),
                image.Width.ToTwips(),
                image.Height.ToTwips());
        }

        return new TemplateParagraph([new TemplateReviewNote($"Image placeholder: {image.Name}")], TemplateTextStyle.Default, image.Name);
    }

    private static double? MapRightIndent(RdlReportItem item, RdlPageSettings pageSettings)
    {
        double contentWidth = GetContentWidthTwips(pageSettings);
        double rightIndentTwips = contentWidth - item.Left.ToTwips() - item.Width.ToTwips();
        return rightIndentTwips > 0 ? rightIndentTwips : null;
    }

    private static bool IsRightSidePositionedTextbox(RdlTextbox textbox, RdlPageSettings pageSettings)
    {
        return textbox.Left.ToTwips() + textbox.Width.ToTwips() >= GetContentWidthTwips(pageSettings) * 0.8;
    }

    private static double GetContentWidthTwips(RdlPageSettings pageSettings)
    {
        return pageSettings.Width.ToTwips() - pageSettings.LeftMargin.ToTwips() - pageSettings.RightMargin.ToTwips();
    }

    private static double? MapBottomDistance(RdlTextbox textbox, TemplateTextStyle style)
    {
        double heightTwips = textbox.Height.ToTwips();
        if (heightTwips <= 0)
        {
            return null;
        }

        double contentHeightTwips = style.FontSizeTwips ?? 200;
        double bottomDistanceTwips = heightTwips - contentHeightTwips;
        return bottomDistanceTwips > 0 ? bottomDistanceTwips : null;
    }

    private static TemplateTableCell MapLayoutCell(IReadOnlyList<RdlTextbox> textboxes)
    {
        if (textboxes.Count == 0)
        {
            return EmptyCell();
        }

        RdlTextbox firstTextbox = textboxes[0];
        IReadOnlyList<TemplateInline> inlines = textboxes
            .SelectMany((textbox, index) => index == 0
                ? MapText(textbox.Value)
                : [new TemplateText(Environment.NewLine), .. MapText(textbox.Value)])
            .ToArray();

        TemplateTextStyle style = MapStyle(firstTextbox.Style);
        return new TemplateTableCell([new TemplateParagraph(inlines, style)]);
    }

    private static TemplateTable MapTable(RdlTablix tablix, RdlPageSettings pageSettings, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        IReadOnlyList<TemplateTableColumn> columns = tablix.Columns
            .Select(column => new TemplateTableColumn(column.Width.ToTwips()))
            .ToArray();

        IReadOnlyList<TemplateTableRow> rows = tablix.Rows
            .Select(row => new TemplateTableRow(
                row.Cells
                    .Select(cell => MapCell(cell, pageSettings, embeddedImages))
                    .ToArray(),
                row.Height.ToTwips()))
            .ToArray();

        int? detailRowIndex = string.IsNullOrWhiteSpace(tablix.DataSetName)
            ? null
            : FindDetailRowIndex(tablix, rows);

        return new TemplateTable(tablix.Name, tablix.DataSetName, columns, rows, detailRowIndex, tablix.Left.ToTwips());
    }

    private static int? FindDetailRowIndex(RdlTablix tablix, IReadOnlyList<TemplateTableRow> rows)
    {
        int[] rowIndexesWithFields = rows
            .Select((row, index) => new { Row = row, Index = index })
            .Where(candidate => RowContainsMergeField(candidate.Row))
            .Select(candidate => candidate.Index)
            .ToArray();

        int? explicitDetailRowIndex = rowIndexesWithFields
            .Where(index => tablix.Rows[index].Member?.IsDetail == true)
            .Select(index => (int?)index)
            .FirstOrDefault();
        if (explicitDetailRowIndex is not null)
        {
            return explicitDetailRowIndex;
        }

        int? groupedRowIndex = rowIndexesWithFields
            .Where(index => !string.IsNullOrWhiteSpace(tablix.Rows[index].Member?.GroupName))
            .Select(index => (int?)index)
            .FirstOrDefault();
        if (groupedRowIndex is not null)
        {
            return groupedRowIndex;
        }

        return rowIndexesWithFields
            .Select(index => (int?)index)
            .FirstOrDefault();
    }

    private static bool RowContainsMergeField(TemplateTableRow row)
    {
        return row.Cells
            .SelectMany(cell => cell.Blocks)
            .OfType<TemplateParagraph>()
            .SelectMany(paragraph => paragraph.Inlines)
            .OfType<TemplateMergeField>()
            .Any();
    }

    private static TemplateTableCell MapCell(RdlTablixCell cell, RdlPageSettings pageSettings, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        RdlTextbox? firstTextbox = cell.Items.OfType<RdlTextbox>().FirstOrDefault();
        if (cell.Items.Count == 0)
        {
            return EmptyCell();
        }

        List<TemplateBlock> blocks = [];
        foreach (RdlReportItem item in cell.Items)
        {
            switch (item)
            {
                case RdlTextbox textbox:
                    blocks.Add(new TemplateParagraph(MapText(textbox.Value), MapStyle(textbox.Style), textbox.Name));
                    break;
                case RdlImage image:
                    blocks.Add(MapCellImage(image, embeddedImages));
                    break;
                case RdlTablix nestedTablix:
                    blocks.Add(MapTable(nestedTablix, pageSettings, embeddedImages));
                    break;
                case RdlLine:
                    blocks.Add(new TemplateParagraph([new TemplateText(new string('-', 20))], TemplateTextStyle.Default, item.Name));
                    break;
                case RdlSubreport subreport:
                    blocks.Add(MapSubreport(subreport));
                    break;
                case RdlUnsupportedItem unsupported:
                    blocks.Add(new TemplateParagraph([new TemplateReviewNote($"Unsupported {unsupported.ElementName}: {unsupported.Name}")], TemplateTextStyle.Default, unsupported.Name));
                    break;
            }
        }

        return new TemplateTableCell(
            blocks.Count == 0 ? EmptyCell().Blocks : blocks,
            firstTextbox is null ? null : MapCellStyle(firstTextbox.Style));
    }

    private static TemplateTableCell EmptyCell()
    {
        return new TemplateTableCell([new TemplateParagraph([new TemplateText("")], TemplateTextStyle.Default)]);
    }

    private static TemplateBlock MapCellImage(RdlImage image, IReadOnlyDictionary<string, RdlEmbeddedImage> embeddedImages)
    {
        if (string.Equals(image.Source, "Embedded", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(image.Value)
            && embeddedImages.TryGetValue(image.Value, out RdlEmbeddedImage? embeddedImage))
        {
            return new TemplateImage(
                image.Name,
                embeddedImage.Data,
                string.IsNullOrWhiteSpace(image.MimeType) ? embeddedImage.MimeType : image.MimeType,
                false,
                0,
                0,
                image.Width.ToTwips(),
                image.Height.ToTwips());
        }

        return new TemplateParagraph([new TemplateReviewNote($"Image placeholder: {image.Name}")], TemplateTextStyle.Default, image.Name);
    }

    private static TemplateParagraph MapSubreport(RdlSubreport subreport)
    {
        List<TemplateInline> inlines = [new TemplateIncludeTextField(subreport.ReportName)];
        if (subreport.Parameters.Count > 0)
        {
            inlines.Add(new TemplateText(" ("));
            for (int index = 0; index < subreport.Parameters.Count; index++)
            {
                RdlSubreportParameter parameter = subreport.Parameters[index];
                if (index > 0)
                {
                    inlines.Add(new TemplateText(", "));
                }

                inlines.Add(new TemplateText($"{parameter.Name}: "));
                inlines.AddRange(MapText(parameter.Value));
            }
            inlines.Add(new TemplateText(")"));
        }

        return new TemplateParagraph(
            inlines,
            TemplateTextStyle.Default,
            subreport.Name);
    }

    private static TemplateCellStyle? MapCellStyle(RdlTextStyle style)
    {
        TemplateVerticalAlignment? verticalAlignment = style.VerticalAlign?.Trim().ToLowerInvariant() switch
        {
            "middle" => TemplateVerticalAlignment.Middle,
            "bottom" => TemplateVerticalAlignment.Bottom,
            "top" => TemplateVerticalAlignment.Top,
            _ => null
        };

        double? borderWidthTwips = string.IsNullOrWhiteSpace(style.BorderWidth)
            ? null
            : RdlLength.Parse(style.BorderWidth).ToTwips();

        if (string.IsNullOrWhiteSpace(style.BackgroundColor)
            && string.IsNullOrWhiteSpace(style.BorderStyle)
            && string.IsNullOrWhiteSpace(style.BorderColor)
            && borderWidthTwips is null
            && verticalAlignment is null
            && string.IsNullOrWhiteSpace(style.PaddingLeft)
            && string.IsNullOrWhiteSpace(style.PaddingRight)
            && string.IsNullOrWhiteSpace(style.PaddingTop)
            && string.IsNullOrWhiteSpace(style.PaddingBottom))
        {
            return null;
        }

        return new TemplateCellStyle(
            style.BackgroundColor,
            style.BorderStyle,
            style.BorderColor,
            borderWidthTwips,
            verticalAlignment,
            MapLength(style.PaddingLeft),
            MapLength(style.PaddingRight),
            MapLength(style.PaddingTop),
            MapLength(style.PaddingBottom));
    }

    private static double? MapLength(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : RdlLength.Parse(value).ToTwips();
    }

    private static IReadOnlyList<TemplateInline> MapText(string value)
    {
        return RdlExpressionClassifier.Map(value)
            .Select<TemplateToken, TemplateInline>(token => token.Kind switch
            {
                TemplateTokenKind.Text => new TemplateText(token.Value),
                TemplateTokenKind.MergeField => new TemplateMergeField(token.Value),
                _ => new TemplateReviewNote(token.Value)
            })
            .ToArray();
    }

    private static TemplateTextStyle MapStyle(RdlTextStyle style)
    {
        return new TemplateTextStyle(
            style.FontFamily,
            string.IsNullOrWhiteSpace(style.FontSize) ? null : RdlLength.Parse(style.FontSize).ToTwips(),
            style.Bold,
            style.Italic,
            style.Underline,
            style.Strikeout,
            style.Color,
            style.TextAlign switch
            {
                RdlTextAlignment.Left => TemplateTextAlignment.Left,
                RdlTextAlignment.Center => TemplateTextAlignment.Center,
                RdlTextAlignment.Right => TemplateTextAlignment.Right,
                RdlTextAlignment.General => TemplateTextAlignment.General,
                _ => null
            });
    }

    private sealed class TwipRowComparer : IEqualityComparer<double>
    {
        private const double ToleranceTwips = 72;

        public bool Equals(double x, double y)
        {
            return Math.Abs(x - y) <= ToleranceTwips;
        }

        public int GetHashCode(double obj)
        {
            return (int)Math.Round(obj / ToleranceTwips);
        }
    }
}
