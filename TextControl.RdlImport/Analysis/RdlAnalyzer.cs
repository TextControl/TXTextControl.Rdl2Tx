using TextControl.RdlImport.Mapping;
using TextControl.RdlImport.Model;

namespace TextControl.RdlImport.Analysis;

public sealed class RdlAnalyzer
{
    public ConversionReport Analyze(RdlReport report)
    {
        List<string> supported = [];
        List<string> warnings = [];
        List<string> unsupported = [];

        IReadOnlyList<RdlReportItem> allItems = Flatten(report);
        int textboxCount = allItems.OfType<RdlTextbox>().Count();
        int tablixCount = allItems.OfType<RdlTablix>().Count();
        int imageCount = allItems.OfType<RdlImage>().Count();
        int lineCount = allItems.OfType<RdlLine>().Count();
        int subreportCount = allItems.OfType<RdlSubreport>().Count();

        if (textboxCount > 0)
        {
            supported.Add($"Textboxes: {textboxCount}");
        }

        if (tablixCount > 0)
        {
            supported.Add($"Simple tablix regions: {tablixCount}");
        }

        if (imageCount > 0)
        {
            int embeddedImageCount = allItems
                .OfType<RdlImage>()
                .Count(image => string.Equals(image.Source, "Embedded", StringComparison.OrdinalIgnoreCase));
            if (embeddedImageCount > 0)
            {
                supported.Add($"Embedded images: {embeddedImageCount}");
            }

            int unresolvedImageCount = imageCount - embeddedImageCount;
            if (unresolvedImageCount > 0)
            {
                warnings.Add($"Images: {unresolvedImageCount} external or data-bound placeholder(s) generated.");
            }
        }

        if (lineCount > 0)
        {
            warnings.Add($"Lines: {lineCount} approximated as simple separator text.");
        }

        if (subreportCount > 0)
        {
            supported.Add($"Subreport INCLUDETEXT fields: {subreportCount}");
            warnings.Add($"Subreports: {subreportCount} INCLUDETEXT field(s) generated. Parameter mappings are emitted as adjacent merge fields.");
        }

        if (report.HeaderItems.Count > 0)
        {
            supported.Add("Page header content");
        }

        if (report.FooterItems.Count > 0)
        {
            supported.Add("Page footer content");
        }

        foreach (RdlUnsupportedItem item in allItems.OfType<RdlUnsupportedItem>())
        {
            unsupported.Add($"{item.ElementName}: {item.Name}");
        }

        foreach (RdlTextbox textbox in allItems.OfType<RdlTextbox>())
        {
            if (textbox.Value.StartsWith('=') && !RdlExpressionClassifier.IsSupported(textbox.Value))
            {
                warnings.Add($"Textbox '{textbox.Name}' contains an expression that will be converted as review text: {textbox.Value}");
            }
        }

        int quality = 100;
        quality -= unsupported.Count * 20;
        quality -= warnings.Count * 5;
        quality = Math.Clamp(quality, 10, 100);

        return new ConversionReport
        {
            ReportName = report.Name,
            QualityScore = quality,
            TextboxCount = textboxCount,
            TablixCount = tablixCount,
            ImageCount = imageCount,
            LineCount = lineCount,
            Supported = supported,
            Warnings = warnings,
            Unsupported = unsupported
        };
    }

    private static IReadOnlyList<RdlReportItem> Flatten(RdlReport report)
    {
        List<RdlReportItem> items = [];
        AddItems(report.HeaderItems, items);
        AddItems(report.BodyItems, items);
        AddItems(report.FooterItems, items);
        return items;
    }

    private static void AddItems(IEnumerable<RdlReportItem> source, List<RdlReportItem> target)
    {
        foreach (RdlReportItem item in source)
        {
            target.Add(item);
            if (item is RdlTablix tablix)
            {
                foreach (RdlTablixCell cell in tablix.Rows.SelectMany(row => row.Cells))
                {
                    AddItems(cell.Items, target);
                }
            }
        }
    }
}
