using System.Drawing;
using System.Globalization;
using TXTextControl;
using TxImage = TXTextControl.Image;

namespace TextControl.RdlImport.Generation;

public sealed class TxTemplateGenerator
{
    private readonly Dictionary<TemplateTextStyle, string> _inlineStyleNames = [];
    private readonly Dictionary<TemplateParagraphStyleKey, string> _paragraphStyleNames = [];

    public TxTemplateGenerator()
    {
        ServerTextControl.EntryAssembly = typeof(TxTemplateGenerator).Assembly;
    }

    public void Save(TemplateDocument document, string outputFile, TxTemplateFormat format)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputFile))!);
        using FileStream stream = File.Create(outputFile);
        Save(document, stream, format);
    }

    public void Save(TemplateDocument document, Stream outputStream, TxTemplateFormat format)
    {
        byte[] documentBytes = SaveToBytes(document, format);
        outputStream.Write(documentBytes, 0, documentBytes.Length);
    }

    public byte[] SaveToBytes(TemplateDocument document, TxTemplateFormat format)
    {
        _inlineStyleNames.Clear();
        _paragraphStyleNames.Clear();

        using ServerTextControl tx = new();
        tx.Create();

        ApplyPageSettings(tx, document);

        InsertHeaderFooterBlocks(tx, document.HeaderBlocks, HeaderFooterType.Header);
        InsertBlocks(new TextTarget(tx), document.BodyBlocks);
        InsertHeaderFooterBlocks(tx, document.FooterBlocks, HeaderFooterType.Footer);

        tx.Save(out byte[] documentBytes, ToBinaryStreamType(format));
        return documentBytes;
    }

    private void InsertHeaderFooterBlocks(ServerTextControl tx, IReadOnlyList<TemplateBlock> blocks, HeaderFooterType type)
    {
        if (blocks.Count == 0)
        {
            return;
        }

        Section section = tx.Sections.GetItem();
        section.HeadersAndFooters.Add(type);
        HeaderFooter headerFooter = section.HeadersAndFooters.GetItem(type);
        headerFooter.Activate();
        InsertBlocks(new TextTarget(tx, headerFooter), blocks);
        headerFooter.Deactivate();
    }

    private void InsertBlocks(TextTarget target, IEnumerable<TemplateBlock> blocks)
    {
        foreach (TemplateBlock block in blocks)
        {
            switch (block)
            {
                case TemplateParagraph paragraph:
                    InsertParagraph(target, paragraph);
                    break;
                case TemplateTable table:
                    InsertTable(target, table);
                    break;
                case TemplateImage image:
                    InsertImage(target, image);
                    break;
            }
        }
    }

    private static StreamType ToStreamType(TxTemplateFormat format)
    {
        return format switch
        {
            TxTemplateFormat.InternalUnicode => StreamType.InternalUnicodeFormat,
            _ => StreamType.WordprocessingML
        };
    }

    private static BinaryStreamType ToBinaryStreamType(TxTemplateFormat format)
    {
        return format switch
        {
            TxTemplateFormat.InternalUnicode => BinaryStreamType.InternalUnicodeFormat,
            _ => BinaryStreamType.WordprocessingML
        };
    }

    private static void ApplyPageSettings(ServerTextControl tx, TemplateDocument document)
    {
        tx.PageUnit = MeasuringUnit.Twips;
        tx.PageSize = new PageSize(
            document.PageSettings.Width.ToTwips(),
            document.PageSettings.Height.ToTwips());
        tx.PageMargins = new PageMargins(
            document.PageSettings.LeftMargin.ToTwips(),
            document.PageSettings.TopMargin.ToTwips(),
            document.PageSettings.RightMargin.ToTwips(),
            document.PageSettings.BottomMargin.ToTwips());
    }

    private void InsertParagraph(TextTarget target, TemplateParagraph paragraph)
    {
        ApplyFormattingStyleAtCurrentPosition(target, paragraph.Style);
        ApplyParagraphStyleAtCurrentPosition(target, paragraph.Style, paragraph.LeftIndentTwips, paragraph.RightIndentTwips, paragraph.BottomDistanceTwips, paragraph.TopDistanceTwips);
        int start = target.Selection.Start;
        InsertInlines(target, paragraph.Inlines);
        ApplyParagraphStyle(target, paragraph.Style, paragraph.LeftIndentTwips, paragraph.RightIndentTwips, paragraph.BottomDistanceTwips, paragraph.TopDistanceTwips, start, GetVisibleTextLength(paragraph.Inlines));
        ApplyInlineStyle(target, paragraph.Style, start, GetVisibleTextLength(paragraph.Inlines));
        ClearFormattingStyleAtCurrentPosition(target);
        AppendText(target, Environment.NewLine);
        ClearParagraphStyleAtCurrentPosition(target);
    }

    private void InsertImage(TextTarget target, TemplateImage image)
    {
        using MemoryStream stream = new(image.Data, 0, image.Data.Length, false, true);
        TxImage txImage = new(stream)
        {
            Name = image.Name,
            DescriptiveText = image.Name,
            Sizeable = false
        };
        Size originalSize = txImage.Size;

        bool inserted = image.IsPositioned
            ? target.Images.Add(txImage, new Point((int)Math.Round(image.LeftTwips), (int)Math.Round(image.TopTwips)), ImageInsertionMode.AboveTheText)
            : target.Images.Add(txImage, -1);
        if (!inserted)
        {
            InsertParagraph(target, new TemplateParagraph([new TemplateReviewNote($"Could not insert image: {image.Name}")], TemplateTextStyle.Default));
            return;
        }

        TxImage insertedImage = target.Images.GetItem(image.Name) ?? txImage;
        if (image.IsPositioned && image.DisplaceText)
        {
            insertedImage.InsertionMode = ImageInsertionMode.DisplaceCompleteLines | ImageInsertionMode.FixedOnPage;
        }
        else if (!image.IsPositioned)
        {
            insertedImage.InsertionMode = ImageInsertionMode.AsCharacter;
        }
        if (originalSize.Width > 0 && originalSize.Height > 0)
        {
            insertedImage.HorizontalScaling = (int)Math.Round(image.WidthTwips / PixelsToTwips(originalSize.Width) * 100);
            insertedImage.VerticalScaling = (int)Math.Round(image.HeightTwips / PixelsToTwips(originalSize.Height) * 100);
        }
        if (!image.IsPositioned)
        {
            AppendText(target, Environment.NewLine);
        }
    }

    private static double PixelsToTwips(int pixels)
    {
        const double twipsPerPixelAt96Dpi = 15;
        return pixels * twipsPerPixelAt96Dpi;
    }

    private void InsertTable(TextTarget target, TemplateTable table)
    {
        int rowCount = Math.Max(1, table.Rows.Count);
        int columnCount = Math.Max(1, table.Rows.Select(row => row.Cells.Count).DefaultIfEmpty(1).Max());
        int tableId = StableTableId(table.Name);

        AppendText(target, Environment.NewLine);
        if (!target.Tables.Add(rowCount, columnCount, tableId))
        {
            InsertParagraph(target, new TemplateParagraph([new TemplateReviewNote($"Could not insert table: {table.Name}")], TemplateTextStyle.Default));
            return;
        }

        Table insertedTable = target.Tables.GetItem(tableId);
        if (insertedTable is null)
        {
            InsertParagraph(target, new TemplateParagraph([new TemplateReviewNote($"Could not locate inserted table: {table.Name}")], TemplateTextStyle.Default));
            return;
        }
        insertedTable.DescriptiveText = string.IsNullOrWhiteSpace(table.DataSetName)
            ? table.Name
            : $"MailMerge block source: {table.DataSetName}";
        ApplyColumnWidths(insertedTable, table);
        ApplyRowHeights(insertedTable, table);
        bool createMergeBlockBeforeContent = target.IsMainText && DetailRowContainsNestedMergeTable(table);
        bool mergeBlockCreated = false;
        if (createMergeBlockBeforeContent)
        {
            AddMergeBlockSubTextPart(target.Control, insertedTable, table);
            mergeBlockCreated = true;
        }

        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TemplateTableRow row = table.Rows[rowIndex];
            for (int columnIndex = 0; columnIndex < row.Cells.Count; columnIndex++)
            {
                insertedTable = target.Tables.GetItem(tableId);
                if (insertedTable is null)
                {
                    InsertParagraph(target, new TemplateParagraph([new TemplateReviewNote($"Could not locate table while filling cell: {table.Name}")], TemplateTextStyle.Default));
                    return;
                }

                TableCell cell = insertedTable.Cells.GetItem(rowIndex + 1, columnIndex + 1);
                ApplyCellStyle(cell, row.Cells[columnIndex].CellStyle);
                target.Selection = new Selection(Math.Max(0, cell.Start - 1), 0);
                InsertCellBlocks(target, row.Cells[columnIndex].Blocks);
            }
        }

        insertedTable = target.Tables.GetItem(tableId);
        if (insertedTable is null)
        {
            return;
        }

        ApplyColumnSpans(insertedTable, table);

        if (target.IsMainText && !mergeBlockCreated)
        {
            AddMergeBlockSubTextPart(target.Control, insertedTable, table);
        }

        insertedTable.Select();
        Selection tableSelection = target.Selection;
        target.Selection = new Selection(tableSelection.Start + tableSelection.Length, 0);
        AppendText(target, Environment.NewLine);
    }

    private static void AddMergeBlockSubTextPart(ServerTextControl tx, Table insertedTable, TemplateTable table)
    {
        if (string.IsNullOrWhiteSpace(table.DataSetName) || table.DetailRowIndex is null)
        {
            return;
        }

        int startRow = table.DetailRowIndex.Value + 1;
        int endRow = Math.Clamp((table.DetailRowEndIndex ?? table.DetailRowIndex.Value) + 1, startRow, insertedTable.Rows.Count);
        insertedTable.Select(startRow, 1, endRow, insertedTable.Columns.Count);
        string subTextPartName = $"txmb_{table.DataSetName}";
        SubTextPart subTextPart = new(subTextPartName, StableSubTextPartId(subTextPartName));
        SubTextPartCollection.AddResult result = tx.SubTextParts.Add(subTextPart);
        if (result != SubTextPartCollection.AddResult.Successful)
        {
            throw new InvalidOperationException($"Could not create merge block '{subTextPartName}': {result}.");
        }
    }

    private static bool ContainsNestedMergeTable(TemplateTableRow row)
    {
        return row.Cells
            .SelectMany(cell => cell.Blocks)
            .OfType<TemplateTable>()
            .Any(table => !string.IsNullOrWhiteSpace(table.DataSetName) && table.DetailRowIndex is not null);
    }

    private static bool DetailRowContainsNestedMergeTable(TemplateTable table)
    {
        if (table.DetailRowIndex is null)
        {
            return false;
        }

        int endRow = Math.Min(table.DetailRowEndIndex ?? table.DetailRowIndex.Value, table.Rows.Count - 1);
        return table.Rows
            .Skip(table.DetailRowIndex.Value)
            .Take(endRow - table.DetailRowIndex.Value + 1)
            .Any(ContainsNestedMergeTable);
    }

    private static void ApplyColumnSpans(Table insertedTable, TemplateTable table)
    {
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            TemplateTableRow row = table.Rows[rowIndex];
            for (int columnIndex = 0; columnIndex < row.Cells.Count; columnIndex++)
            {
                int columnSpan = Math.Min(row.Cells[columnIndex].ColumnSpan, insertedTable.Columns.Count - columnIndex);
                if (columnSpan <= 1)
                {
                    continue;
                }

                insertedTable.Select(rowIndex + 1, columnIndex + 1, rowIndex + 1, columnIndex + columnSpan);
                if (!insertedTable.MergeCells())
                {
                    throw new InvalidOperationException($"Could not merge {columnSpan} cells in table '{table.Name}', row {rowIndex + 1}.");
                }
            }
        }
    }

    private static void ApplyColumnWidths(Table insertedTable, TemplateTable table)
    {
        int columnsToFormat = Math.Min(insertedTable.Columns.Count, table.Columns.Count);
        for (int columnIndex = 0; columnIndex < columnsToFormat; columnIndex++)
        {
            TableColumn column = insertedTable.Columns.GetItem(columnIndex + 1);
            column.Width = (int)Math.Round(table.Columns[columnIndex].WidthTwips);
            if (table.LeftIndentTwips is not null)
            {
                column.Position = (int)Math.Round(table.LeftIndentTwips.Value + table.Columns.Take(columnIndex).Sum(tableColumn => tableColumn.WidthTwips));
            }
        }
    }

    private static void ApplyRowHeights(Table insertedTable, TemplateTable table)
    {
        int rowsToFormat = Math.Min(insertedTable.Rows.Count, table.Rows.Count);
        for (int rowIndex = 0; rowIndex < rowsToFormat; rowIndex++)
        {
            double? minimumHeightTwips = table.Rows[rowIndex].MinimumHeightTwips;
            if (minimumHeightTwips is null)
            {
                continue;
            }

            TableRow row = insertedTable.Rows.GetItem(rowIndex + 1);
            row.MinimumHeight = (int)Math.Round(minimumHeightTwips.Value);
        }
    }

    private static void ApplyCellStyle(TableCell cell, TemplateCellStyle? style)
    {
        if (style is null)
        {
            return;
        }

        TableCellFormat format = cell.CellFormat;
        if (TryParseColor(style.BackgroundColor, out Color backgroundColor))
        {
            format.BackColor = backgroundColor;
        }

        if (style.PaddingLeftTwips is not null)
        {
            format.LeftTextDistance = (int)Math.Round(style.PaddingLeftTwips.Value);
        }
        if (style.PaddingRightTwips is not null)
        {
            format.RightTextDistance = (int)Math.Round(style.PaddingRightTwips.Value);
        }
        if (style.PaddingTopTwips is not null)
        {
            format.TopTextDistance = (int)Math.Round(style.PaddingTopTwips.Value);
        }
        if (style.PaddingBottomTwips is not null)
        {
            format.BottomTextDistance = (int)Math.Round(style.PaddingBottomTwips.Value);
        }

        if (style.VerticalAlignment is not null)
        {
            format.VerticalAlignment = style.VerticalAlignment switch
            {
                TemplateVerticalAlignment.Middle => VerticalAlignment.Center,
                TemplateVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Top
            };
        }

        ApplyBorder(format, BorderSide.Top, ResolveBorder(style.Border, style.TopBorder));
        ApplyBorder(format, BorderSide.Right, ResolveBorder(style.Border, style.RightBorder));
        ApplyBorder(format, BorderSide.Bottom, ResolveBorder(style.Border, style.BottomBorder));
        ApplyBorder(format, BorderSide.Left, ResolveBorder(style.Border, style.LeftBorder));

        cell.CellFormat = format;
    }

    private static TemplateBorder? ResolveBorder(TemplateBorder? border, TemplateBorder? sideBorder)
    {
        if (border is null && sideBorder is null)
        {
            return null;
        }

        return new TemplateBorder(
            sideBorder?.Style ?? border?.Style,
            sideBorder?.Color ?? border?.Color,
            sideBorder?.WidthTwips ?? border?.WidthTwips);
    }

    private static void ApplyBorder(TableCellFormat format, BorderSide side, TemplateBorder? border)
    {
        if (border is null)
        {
            return;
        }

        int width = string.Equals(border.Style, "None", StringComparison.OrdinalIgnoreCase)
            ? 0
            : (int)Math.Round(border.WidthTwips ?? 20);
        Color color = TryParseColor(border.Color, out Color parsedColor) ? parsedColor : Color.Black;

        switch (side)
        {
            case BorderSide.Top:
                format.TopBorderWidth = width;
                format.TopBorderColor = color;
                break;
            case BorderSide.Right:
                format.RightBorderWidth = width;
                format.RightBorderColor = color;
                break;
            case BorderSide.Bottom:
                format.BottomBorderWidth = width;
                format.BottomBorderColor = color;
                break;
            case BorderSide.Left:
                format.LeftBorderWidth = width;
                format.LeftBorderColor = color;
                break;
        }
    }

    private enum BorderSide
    {
        Top,
        Right,
        Bottom,
        Left
    }

    private static bool TryParseColor(string? value, out Color color)
    {
        color = Color.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string normalized = value.Trim();
        if (normalized.StartsWith('#') && normalized.Length == 7)
        {
            color = Color.FromArgb(
                int.Parse(normalized.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(normalized.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(normalized.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return true;
        }

        Color namedColor = Color.FromName(normalized);
        if (namedColor.IsKnownColor || namedColor.IsNamedColor)
        {
            color = namedColor;
            return true;
        }

        return false;
    }

    private void ApplyInlineStyle(TextTarget target, TemplateTextStyle style, int start, int length)
    {
        if (!style.HasFormatting || length <= 0)
        {
            return;
        }

        Selection styledSelection = new(start, length)
        {
            FormattingStyle = EnsureInlineStyle(target.Control, style)
        };
        target.Selection = styledSelection;
        target.Selection = new Selection(start + length, 0);
    }

    private void ApplyParagraphStyle(TextTarget target, TemplateTextStyle style, double? leftIndentTwips, double? rightIndentTwips, double? bottomDistanceTwips, double? topDistanceTwips, int start, int length)
    {
        if (length <= 0)
        {
            return;
        }

        Selection styledSelection = new(start, length)
        {
            FormattingStyle = EnsureParagraphStyle(target.Control, style.Alignment ?? TemplateTextAlignment.Left, leftIndentTwips, rightIndentTwips, bottomDistanceTwips, topDistanceTwips)
        };
        target.Selection = styledSelection;
        target.Selection = new Selection(start + length, 0);
    }

    private void ApplyParagraphStyleAtCurrentPosition(TextTarget target, TemplateTextStyle style, double? leftIndentTwips, double? rightIndentTwips, double? bottomDistanceTwips, double? topDistanceTwips)
    {
        Selection selection = target.Selection;
        selection.FormattingStyle = EnsureParagraphStyle(target.Control, style.Alignment ?? TemplateTextAlignment.Left, leftIndentTwips, rightIndentTwips, bottomDistanceTwips, topDistanceTwips);
        target.Selection = selection;
    }

    private void ApplyFormattingStyleAtCurrentPosition(TextTarget target, TemplateTextStyle style)
    {
        Selection selection = target.Selection;
        selection.FormattingStyle = style.HasFormatting ? EnsureInlineStyle(target.Control, style) : EnsureDefaultInlineStyle(target.Control);
        target.Selection = selection;
    }

    private void ClearFormattingStyleAtCurrentPosition(TextTarget target)
    {
        Selection selection = target.Selection;
        selection.FormattingStyle = EnsureDefaultInlineStyle(target.Control);
        target.Selection = selection;
    }

    private void ClearParagraphStyleAtCurrentPosition(TextTarget target)
    {
        Selection selection = target.Selection;
        selection.FormattingStyle = EnsureParagraphStyle(target.Control, TemplateTextAlignment.Left, null, null, null, null);
        target.Selection = selection;
    }

    private string EnsureDefaultInlineStyle(ServerTextControl tx)
    {
        TemplateTextStyle defaultStyle = new(null, 200, false, false, false, false, null, null);
        if (_inlineStyleNames.TryGetValue(defaultStyle, out string? styleName))
        {
            return styleName;
        }

        styleName = "RDL-Default";
        tx.InlineStyles.Add(new InlineStyle(styleName)
        {
            Bold = false,
            FontSize = 200
        });
        _inlineStyleNames.Add(defaultStyle, styleName);
        return styleName;
    }

    private string EnsureInlineStyle(ServerTextControl tx, TemplateTextStyle style)
    {
        if (_inlineStyleNames.TryGetValue(style, out string? styleName))
        {
            return styleName;
        }

        styleName = CreateStyleName(style);
        InlineStyle inlineStyle = new(styleName)
        {
            Bold = style.Bold,
            Italic = style.Italic,
            Strikeout = style.Strikeout,
            Underline = style.Underline ? FontUnderlineStyle.Single : FontUnderlineStyle.None
        };

        if (!string.IsNullOrWhiteSpace(style.FontFamily))
        {
            inlineStyle.FontName = style.FontFamily;
        }

        if (style.FontSizeTwips is not null)
        {
            inlineStyle.FontSize = (int)Math.Round(style.FontSizeTwips.Value);
        }

        if (TryParseColor(style.Color, out Color foregroundColor))
        {
            inlineStyle.ForeColor = foregroundColor;
        }

        tx.InlineStyles.Add(inlineStyle);
        _inlineStyleNames.Add(style, styleName);
        return styleName;
    }

    private string EnsureParagraphStyle(ServerTextControl tx, TemplateTextAlignment alignment, double? leftIndentTwips, double? rightIndentTwips, double? bottomDistanceTwips, double? topDistanceTwips)
    {
        TemplateParagraphStyleKey key = new(
            alignment,
            leftIndentTwips is null ? null : (int)Math.Round(leftIndentTwips.Value),
            rightIndentTwips is null ? null : (int)Math.Round(rightIndentTwips.Value),
            bottomDistanceTwips is null ? null : (int)Math.Round(bottomDistanceTwips.Value),
            topDistanceTwips is null ? null : (int)Math.Round(topDistanceTwips.Value));
        if (_paragraphStyleNames.TryGetValue(key, out string? styleName))
        {
            return styleName;
        }

        styleName = CreateParagraphStyleName(key);
        ParagraphStyle paragraphStyle = new(styleName);
        paragraphStyle.ParagraphFormat.Alignment = alignment switch
        {
            TemplateTextAlignment.Center => HorizontalAlignment.Center,
            TemplateTextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };
        if (key.LeftIndentTwips is not null)
        {
            paragraphStyle.ParagraphFormat.LeftIndent = key.LeftIndentTwips.Value;
        }
        if (key.RightIndentTwips is not null)
        {
            paragraphStyle.ParagraphFormat.RightIndent = key.RightIndentTwips.Value;
        }
        if (key.BottomDistanceTwips is not null)
        {
            paragraphStyle.ParagraphFormat.BottomDistance = key.BottomDistanceTwips.Value;
        }
        if (key.TopDistanceTwips is not null)
        {
            paragraphStyle.ParagraphFormat.TopDistance = key.TopDistanceTwips.Value;
        }

        tx.ParagraphStyles.Add(paragraphStyle);
        _paragraphStyleNames.Add(key, styleName);
        return styleName;
    }

    private static string CreateParagraphStyleName(TemplateParagraphStyleKey key)
    {
        List<string> parts = [$"RDL-Align-{key.Alignment}"];
        if (key.LeftIndentTwips is not null)
        {
            parts.Add($"Indent-{key.LeftIndentTwips}");
        }
        if (key.RightIndentTwips is not null)
        {
            parts.Add($"Right-{key.RightIndentTwips}");
        }
        if (key.BottomDistanceTwips is not null)
        {
            parts.Add($"After-{key.BottomDistanceTwips}");
        }
        if (key.TopDistanceTwips is not null)
        {
            parts.Add($"Before-{key.TopDistanceTwips}");
        }

        return string.Join("-", parts);
    }

    private sealed record TemplateParagraphStyleKey(TemplateTextAlignment Alignment, int? LeftIndentTwips, int? RightIndentTwips, int? BottomDistanceTwips, int? TopDistanceTwips);

    private static string CreateStyleName(TemplateTextStyle style)
    {
        List<string> parts = ["RDL"];
        if (!string.IsNullOrWhiteSpace(style.FontFamily))
        {
            parts.Add(SanitizeStyleName(style.FontFamily));
        }

        if (style.FontSizeTwips is not null)
        {
            parts.Add($"{Math.Round(style.FontSizeTwips.Value)}tw");
        }

        if (style.Bold)
        {
            parts.Add("Bold");
        }

        if (style.Italic)
        {
            parts.Add("Italic");
        }

        if (style.Underline)
        {
            parts.Add("Underline");
        }

        if (style.Strikeout)
        {
            parts.Add("Strikeout");
        }

        if (!string.IsNullOrWhiteSpace(style.Color))
        {
            parts.Add(SanitizeStyleName(style.Color));
        }

        return string.Join("-", parts);
    }

    private void InsertCellBlocks(TextTarget target, IReadOnlyList<TemplateBlock> blocks)
    {
        bool hasInsertedBlock = false;
        foreach (TemplateBlock block in blocks)
        {
            if (hasInsertedBlock)
            {
                AppendText(target, Environment.NewLine);
            }

            switch (block)
            {
                case TemplateParagraph paragraph:
                    InsertCellParagraph(target, paragraph);
                    hasInsertedBlock = true;
                    break;
                case TemplateImage image:
                    InsertImage(target, image);
                    hasInsertedBlock = true;
                    break;
                case TemplateTable table:
                    InsertTable(target, table);
                    hasInsertedBlock = true;
                    break;
            }
        }
    }

    private void InsertCellParagraph(TextTarget target, TemplateParagraph paragraph)
    {
        ApplyFormattingStyleAtCurrentPosition(target, paragraph.Style);
        ApplyParagraphStyleAtCurrentPosition(target, paragraph.Style, null, null, null, null);
        int start = target.Selection.Start;
        InsertInlines(target, paragraph.Inlines);
        ApplyParagraphStyle(target, paragraph.Style, null, null, null, null, start, GetVisibleTextLength(paragraph.Inlines));
        ApplyInlineStyle(target, paragraph.Style, start, GetVisibleTextLength(paragraph.Inlines));
        ClearFormattingStyleAtCurrentPosition(target);
    }

    private static string SanitizeStyleName(string value)
    {
        string sanitized = new(value.Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());
        sanitized = sanitized.Trim('-');
        return string.IsNullOrWhiteSpace(sanitized) ? "Style" : sanitized;
    }

    private static void InsertInlines(TextTarget target, IEnumerable<TemplateInline> inlines)
    {
        foreach (TemplateInline inline in inlines)
        {
            switch (inline)
            {
                case TemplateText text:
                    AppendText(target, text.Text);
                    break;
                case TemplateMergeField mergeField:
                    target.ApplicationFields.Add(new ApplicationField(
                        ApplicationFieldFormat.MSWord,
                        "MERGEFIELD",
                        $"«{mergeField.Name}»",
                        [mergeField.Name]));
                    break;
                case TemplateIncludeTextField includeText:
                    target.ApplicationFields.Add(new ApplicationField(
                        ApplicationFieldFormat.MSWord,
                        "INCLUDETEXT",
                        includeText.Source,
                        [includeText.Source]));
                    break;
                case TemplateReviewNote reviewNote:
                    AppendText(target, $"[Review: {reviewNote.Text}]");
                    break;
            }
        }
    }
    private static int GetVisibleTextLength(IEnumerable<TemplateInline> inlines)
    {
        return inlines.Sum(inline => inline switch
        {
            TemplateText text => text.Text.Length,
            TemplateMergeField field => field.Name.Length + 2,
            TemplateIncludeTextField includeText => includeText.Source.Length,
            TemplateReviewNote note => $"[Review: {note.Text}]".Length,
            _ => 0
        });
    }

    private static void AppendText(TextTarget target, string text)
    {
        Selection selection = target.Selection;
        selection.Text = text;
        target.Selection = selection;
    }

    private static int StableTableId(string value)
    {
        unchecked
        {
            int hash = 17;
            foreach (char c in value)
            {
                hash = hash * 31 + c;
            }

            return Math.Abs(hash == int.MinValue ? 1 : hash) % 30000 + 1;
        }
    }

    private static int StableSubTextPartId(string value)
    {
        return StableTableId(value) + 30000;
    }

    private sealed class TextTarget
    {
        private readonly HeaderFooter? _headerFooter;

        public TextTarget(ServerTextControl control)
        {
            Control = control;
        }

        public TextTarget(ServerTextControl control, HeaderFooter headerFooter)
        {
            _headerFooter = headerFooter;
            Control = control;
        }

        public ServerTextControl Control { get; }

        public bool IsMainText => _headerFooter is null;

        public Selection Selection
        {
            get => _headerFooter?.Selection ?? Control.Selection;
            set
            {
                if (_headerFooter is null)
                {
                    Control.Selection = value;
                }
                else
                {
                    _headerFooter.Selection = value;
                }
            }
        }

        public TableCollection Tables => _headerFooter?.Tables ?? Control.Tables;

        public ImageCollection Images => _headerFooter?.Images ?? Control.Images;

        public ApplicationFieldCollection ApplicationFields => _headerFooter?.ApplicationFields ?? Control.ApplicationFields;
    }
}


