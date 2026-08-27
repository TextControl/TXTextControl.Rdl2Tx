using TextControl.RdlImport;
using TextControl.RdlImport.Analysis;
using TextControl.RdlImport.Generation;
using TextControl.RdlImport.Mapping;
using TextControl.RdlImport.Model;
using TextControl.RdlImport.Parsing;
using System.IO.Compression;
using TXTextControl;

namespace TextControl.RdlImport.Tests;

public sealed class RdlImportTests
{
    [Fact]
    public void LengthParserConvertsInchesToTwips()
    {
        Assert.Equal(1440, RdlLength.Parse("1in").ToTwips());
        Assert.Equal(720, RdlLength.Parse("36pt").ToTwips());
    }

    [Fact]
    public void ParserReadsInvoiceSample()
    {
        RdlReport report = new RdlParser().ParseFile(SamplePath("invoice-basic.rdl"));

        Assert.Equal("Invoice", report.DataSets[0].Name);
        Assert.Equal("InvoiceItems", report.DataSets[1].Name);
        Assert.Contains(report.BodyItems, item => item is RdlTextbox { Name: "Title" });
        Assert.Contains(report.BodyItems, item => item is RdlTablix { Name: "InvoiceItemsTable", DataSetName: "InvoiceItems" });
    }

    [Fact]
    public void ParserReadsTablixRowHierarchy()
    {
        RdlReport report = new RdlParser().ParseFile(SamplePath("grouped-tablix-detail-row.rdl"));
        RdlTablix tablix = Assert.IsType<RdlTablix>(Assert.Single(report.BodyItems));

        Assert.False(tablix.Rows[0].Member?.IsDetail);
        Assert.True(tablix.Rows[0].Member?.KeepWithGroupAfter);
        Assert.True(tablix.Rows[0].Member?.RepeatOnNewPage);
        Assert.True(tablix.Rows[1].Member?.IsDetail);
        Assert.Equal("detail_group", tablix.Rows[1].Member?.GroupName);
    }

    [Fact]
    public void ExpressionMapperMapsFieldsParametersAndConcatenation()
    {
        Assert.Equal(
            [new TemplateToken(TemplateTokenKind.MergeField, "CustomerName")],
            RdlExpressionClassifier.Map("=Fields!CustomerName.Value"));

        Assert.Equal(
            [new TemplateToken(TemplateTokenKind.MergeField, "ReportDate")],
            RdlExpressionClassifier.Map("=Parameters!ReportDate.Value"));

        Assert.Equal(
            [
                new TemplateToken(TemplateTokenKind.Text, "Invoice "),
                new TemplateToken(TemplateTokenKind.MergeField, "InvoiceNo")
            ],
            RdlExpressionClassifier.Map("=\"Invoice \" & Fields!InvoiceNo.Value"));
    }

    [Fact]
    public void ExpressionMapperMapsCustomCodeFormattingAndCurrentDatePlaceholders()
    {
        Assert.Equal(
            [new TemplateToken(TemplateTokenKind.MergeField, "CardTitle")],
            RdlExpressionClassifier.Map("=Code.Localize(Parameters, \"CardTitle\", \"short\")"));

        Assert.Equal(
            [
                new TemplateToken(TemplateTokenKind.MergeField, "ResolveUnit_UnitId"),
                new TemplateToken(TemplateTokenKind.Text, ", "),
                new TemplateToken(TemplateTokenKind.MergeField, "ReportDate")
            ],
            RdlExpressionClassifier.Map("=Code.ResolveUnit(Parameters, Fields!UnitId.Value) + \", \" + Format(Parameters!ReportDate.Value, Fields!DateFormat.Value)"));

        Assert.Equal(
            [new TemplateToken(TemplateTokenKind.MergeField, "Today")],
            RdlExpressionClassifier.Map("=Today()"));
    }

    [Fact]
    public void ParserAndMapperPreserveGroupedRowsColumnSpansAndSideBorders()
    {
        RdlReport report = new RdlParser().ParseFile(SamplePath("grouped-card-layout.rdl"));
        RdlTablix tablix = Assert.IsType<RdlTablix>(Assert.Single(report.BodyItems));

        Assert.All(tablix.Rows, row =>
        {
            Assert.True(row.Member?.IsDetail);
            Assert.Equal("CardDetails", row.Member?.GroupName);
        });
        Assert.Equal(2, tablix.Rows[1].Cells[0].ColumnSpan);
        Assert.Equal("Solid", tablix.Rows[2].Cells[1].Items.OfType<RdlTextbox>().Single().Style.TopBorder?.Style);

        TemplateDocument template = new RdlTemplateMapper().Map(report);
        TemplateTable table = Assert.IsType<TemplateTable>(Assert.Single(template.BodyBlocks));
        Assert.Equal(0, table.DetailRowIndex);
        Assert.Equal(2, table.DetailRowEndIndex);
        Assert.Equal(2, table.Rows[1].Cells[0].ColumnSpan);
        Assert.IsType<TemplateImage>(template.HeaderBlocks[^1]);
        TemplateParagraph cardTitle = Assert.IsType<TemplateParagraph>(template.HeaderBlocks[1]);
        Assert.Equal(1152, cardTitle.TopDistanceTwips.GetValueOrDefault(), 6);
    }

    [Fact]
    public void AnalyzerReportsSupportedInvoiceFeatures()
    {
        RdlReport report = new RdlParser().ParseFile(SamplePath("invoice-basic.rdl"));
        ConversionReport conversionReport = new RdlAnalyzer().Analyze(report);

        Assert.True(conversionReport.QualityScore >= 90);
        Assert.Equal(13, conversionReport.TextboxCount);
        Assert.Equal(1, conversionReport.TablixCount);
        Assert.Empty(conversionReport.Unsupported);
    }

    [Fact]
    public void ConverterCanReturnDocxAndReportFromMemory()
    {
        byte[] rdlBytes = File.ReadAllBytes(SamplePath("invoice-basic.rdl"));

        RdlMemoryConversionResult result = new RdlToTxConverter().ConvertToMemory(
            rdlBytes,
            TxTemplateFormat.Docx,
            "invoice-basic-memory");

        Assert.True(result.Document.Length > 0);
        Assert.True(result.ReportJson.Length > 0);
        Assert.Equal("invoice-basic-memory", result.Conversion.ConversionReport.ReportName);

        using MemoryStream docxStream = new(result.Document);
        using ZipArchive archive = new(docxStream);
        Assert.NotNull(archive.GetEntry("word/document.xml"));

        string reportJson = System.Text.Encoding.UTF8.GetString(result.ReportJson);
        Assert.Contains("\"ReportName\": \"invoice-basic-memory\"", reportJson);
    }

    [Fact]
    public void ConverterCanUseStreamsWithoutFiles()
    {
        using MemoryStream inputStream = new(File.ReadAllBytes(SamplePath("invoice-basic.rdl")));
        using MemoryStream outputStream = new();
        using MemoryStream reportStream = new();

        RdlConversionResult result = new RdlToTxConverter().Convert(new RdlStreamConversionOptions
        {
            InputStream = inputStream,
            OutputStream = outputStream,
            ReportStream = reportStream,
            ReportName = "invoice-basic-stream",
            OutputFormat = TxTemplateFormat.InternalUnicode
        });

        Assert.Equal("invoice-basic-stream", result.ConversionReport.ReportName);
        Assert.True(outputStream.Length > 0);
        Assert.True(reportStream.Length > 0);

        ServerTextControl.EntryAssembly = typeof(TxTemplateGenerator).Assembly;
        using ServerTextControl tx = new();
        tx.Create();
        tx.Load(outputStream.ToArray(), BinaryStreamType.InternalUnicodeFormat);

        Assert.Contains(tx.SubTextParts.Cast<SubTextPart>(), part => part.Name == "txmb_InvoiceItems" && part.Length > 0);
    }

    [Fact]
    public void ConverterCreatesDocxTxAndJsonReportForEachRdlFixture()
    {
        string outputDirectory = TestOutputDirectory();
        CleanGeneratedOutputs(outputDirectory);

        string[] inputFiles = Directory.GetFiles(RdlFixtureDirectory(), "*.rdl").Order().ToArray();

        Assert.Equal(16, inputFiles.Length);

        foreach (string inputFile in inputFiles)
        {
            string name = Path.GetFileNameWithoutExtension(inputFile);
            string docxFile = Path.Combine(outputDirectory, $"{name}.docx");
            string txFile = Path.Combine(outputDirectory, $"{name}.tx");
            string reportFile = Path.Combine(outputDirectory, $"{name}.json");

            RdlConversionResult result = new RdlToTxConverter().Convert(new RdlConversionOptions
            {
                InputFile = inputFile,
                OutputFile = docxFile,
                ReportFile = reportFile
            });

            new RdlToTxConverter().Convert(new RdlConversionOptions
            {
                InputFile = inputFile,
                OutputFile = txFile,
                OutputFormat = TxTemplateFormat.InternalUnicode
            });

            Assert.True(result.ConversionReport.QualityScore >= 90);
            Assert.True(File.Exists(docxFile), $"Expected DOCX output for {name}.");
            Assert.True(new FileInfo(docxFile).Length > 0, $"Expected non-empty DOCX output for {name}.");
            Assert.True(File.Exists(txFile), $"Expected TX output for {name}.");
            Assert.True(new FileInfo(txFile).Length > 0, $"Expected non-empty TX output for {name}.");
            Assert.Contains($"\"ReportName\": \"{name}\"", File.ReadAllText(reportFile));
            AssertDocxUsesApplicationFields(docxFile);

            if (name == "invoice-basic")
            {
                AssertInvoiceMetadataUsesPositionedParagraphs(docxFile);
                AssertInvoiceTableContainsLineItems(docxFile);
                AssertInvoiceTotalUsesPositionedParagraphAfterLineItems(docxFile);
                AssertInvoiceTitleUsesRdlStyle(docxFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_InvoiceItems");
            }

            if (name == "sales-order-alignment")
            {
                AssertSalesOrderUsesRdlAlignmentStyles(docxFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_OrderLines");
            }

            if (name == "positioned-layout")
            {
                AssertSameRowPositionedTextboxesUseLayoutTable(docxFile);
            }

            if (name == "multi-textbox-row")
            {
                AssertMultiTextboxRowUsesLayoutTable(docxFile);
            }

            if (name == "embedded-image-logo")
            {
                AssertPositionedEmbeddedImageIsRendered(docxFile);
                AssertPositionedImageUsesFlowAroundMode(txFile);
            }

            if (name == "embedded-image-inline")
            {
                AssertInlineEmbeddedImageIsRendered(docxFile);
            }

            if (name == "header-footer-basic")
            {
                AssertHeaderAndFooterUseDocxParts(docxFile);
            }

            if (name == "styled-table-cells")
            {
                AssertStyledTableCellFormatting(docxFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_StyledItems");
            }

            if (name == "nested-tables")
            {
                AssertNestedTablesAreRendered(docxFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_CustomerInvoices");
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_Customers");
            }

            if (name == "report-sections-subreports")
            {
                AssertReportSectionsAndSubreportsAreRendered(docxFile, reportFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_Reports");
            }

            if (name == "complex-invoice-supported-features")
            {
                AssertComplexInvoiceUsesSupportedFeatures(docxFile, txFile, reportFile);
            }

            if (name == "grouped-tablix-detail-row")
            {
                AssertGroupedTablixUsesHierarchyDetailRow(docxFile);
                AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_GroupedItems");
            }

            if (name == "grouped-card-layout")
            {
                AssertGroupedCardLayoutUsesMergedCellsAndGroupedMergeBlock(docxFile, txFile, reportFile);
            }

            if (name == "text-decorations")
            {
                AssertTextDecorationsUseInlineStyles(docxFile);
            }
        }
    }

    private static string SamplePath(string fileName)
    {
        return Path.Combine(RdlFixtureDirectory(), fileName);
    }

    private static string RdlFixtureDirectory()
    {
        return Path.Combine(AppContext.BaseDirectory, "TestData", "Rdl");
    }

    private static string TestOutputDirectory()
    {
        string outputDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestOutput"));
        Directory.CreateDirectory(outputDirectory);
        return outputDirectory;
    }

    private static void CleanGeneratedOutputs(string outputDirectory)
    {
        string[] generatedPatterns = ["*.docx", "*.tx", "*.json"];
        foreach (string file in generatedPatterns.SelectMany(pattern => Directory.GetFiles(outputDirectory, pattern)))
        {
            File.Delete(file);
        }
    }

    private static void AssertDocxUsesApplicationFields(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);

        Assert.DoesNotContain("{{", documentXml);
        Assert.DoesNotContain("}}", documentXml);

        if (documentXml.Contains("InvoiceNo", StringComparison.Ordinal)
            || documentXml.Contains("CustomerName", StringComparison.Ordinal)
            || documentXml.Contains("Description", StringComparison.Ordinal))
        {
            Assert.Contains("MERGEFIELD", documentXml);
        }
    }

    private static void AssertInvoiceTableContainsLineItems(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        var tableMatch = System.Text.RegularExpressions.Regex.Matches(documentXml, "(?s)<w:tbl>.*?</w:tbl>")
            .Cast<System.Text.RegularExpressions.Match>()
            .FirstOrDefault(match => match.Value.Contains("MERGEFIELD Description", StringComparison.Ordinal));

        Assert.NotNull(tableMatch);

        string tableXml = tableMatch.Value;
        string[] expectedTableContent =
        [
            "Description",
            "Qty",
            "Unit",
            "Total",
            "MERGEFIELD Description",
            "MERGEFIELD Quantity",
            "MERGEFIELD UnitPrice",
            "MERGEFIELD LineTotal",
            "«Description»",
            "«Quantity»",
            "«UnitPrice»",
            "«LineTotal»"
        ];

        foreach (string expected in expectedTableContent)
        {
            Assert.Contains(expected, tableXml);
        }

        Assert.DoesNotContain("MERGEFIELD Total", tableXml);

        string[] expectedColumnWidths =
        [
            "w:w=\"5040\"",
            "w:w=\"1440\"",
            "w:w=\"1800\"",
            "w:w=\"1800\""
        ];

        foreach (string expectedWidth in expectedColumnWidths)
        {
            Assert.Contains(expectedWidth, tableXml);
        }

        Assert.Contains("<w:tblInd w:type=\"dxa\" w:w=\"288\"", tableXml);
    }

    private static void AssertInvoiceMetadataUsesPositionedParagraphs(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");

        Assert.Contains("Invoice No. ", documentXml);
        Assert.Contains("MERGEFIELD InvoiceNo", documentXml);
        Assert.Contains("RDL-Align-Right-Indent-7488-Right-432-After-160", documentXml);
        Assert.Contains("<w:spacing w:after=\"160\"", stylesXml);
        Assert.Contains("<w:ind w:left=\"7488\" w:right=\"432\"", stylesXml);
        Assert.Contains("<w:jc w:val=\"right\"", stylesXml);

        string[] tables = GetDocxTables(documentXml);
        Assert.DoesNotContain(tables, table => table.Contains("MERGEFIELD InvoiceNo", StringComparison.Ordinal));
    }

    private static void AssertInvoiceTotalUsesPositionedParagraphAfterLineItems(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");
        string[] tables = GetDocxTables(documentXml);

        Assert.Single(tables, table => table.Contains("MERGEFIELD LineTotal", StringComparison.Ordinal));
        Assert.DoesNotContain(tables, table => table.Contains("MERGEFIELD Total", StringComparison.Ordinal));

        int lineItemTableEnd = documentXml.IndexOf("</w:tbl>", documentXml.IndexOf("MERGEFIELD LineTotal", StringComparison.Ordinal), StringComparison.Ordinal);
        int totalIndex = documentXml.IndexOf("MERGEFIELD Total", StringComparison.Ordinal);

        Assert.True(totalIndex > lineItemTableEnd, "Expected Total paragraph after the line-item table.");
        Assert.Contains("Total: ", documentXml);
        Assert.Contains("RDL-Align-Right-Indent-7488-Right-432-After-160", documentXml);
        Assert.Contains("<w:spacing w:after=\"160\"", stylesXml);
        Assert.Contains("<w:ind w:left=\"7488\" w:right=\"432\"", stylesXml);
        Assert.Contains("<w:jc w:val=\"right\"", stylesXml);
    }

    private static void AssertInvoiceTitleUsesRdlStyle(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");

        Assert.Contains("Invoice", documentXml);
        Assert.Contains("w:val=\"RDL-400tw-Bold\"", documentXml);
        Assert.Contains("w:styleId=\"RDL-400tw-Bold\"", stylesXml);
        Assert.Contains("RDL-Align-Left-Indent-288-Right-6192-After-104", documentXml);
        Assert.Contains("<w:spacing w:after=\"104\"", stylesXml);
        Assert.Contains("<w:b>", stylesXml);
        Assert.Contains("<w:sz w:val=\"40\"", stylesXml);
    }

    private static void AssertTxContainsMergeBlockSubTextPart(string txFile, string expectedName)
    {
        ServerTextControl.EntryAssembly = typeof(TxTemplateGenerator).Assembly;
        using ServerTextControl tx = new();
        tx.Create();
        tx.Load(txFile, StreamType.InternalUnicodeFormat);

        Assert.Contains(tx.SubTextParts.Cast<SubTextPart>(), part => part.Name == expectedName && part.Length > 0);
    }

    private static void AssertTxDoesNotContainMergeBlockSubTextPart(string txFile, string expectedName)
    {
        ServerTextControl.EntryAssembly = typeof(TxTemplateGenerator).Assembly;
        using ServerTextControl tx = new();
        tx.Create();
        tx.Load(txFile, StreamType.InternalUnicodeFormat);

        Assert.DoesNotContain(tx.SubTextParts.Cast<SubTextPart>(), part => part.Name == expectedName);
    }

    private static void AssertSalesOrderUsesRdlAlignmentStyles(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");

        Assert.Contains("RDL-Align-Right", documentXml);
        Assert.Contains("RDL-Align-Center", documentXml);
        Assert.Contains("w:styleId=\"RDL-Align-Right\"", stylesXml);
        Assert.Contains("w:styleId=\"RDL-Align-Center\"", stylesXml);
        Assert.Contains("<w:jc w:val=\"right\"", stylesXml);
        Assert.Contains("<w:jc w:val=\"center\"", stylesXml);
    }

    private static void AssertSameRowPositionedTextboxesUseLayoutTable(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");
        string[] tables = GetDocxTables(documentXml);

        string layoutTable = Assert.Single(tables, table =>
            table.Contains("Customer Statement", StringComparison.Ordinal)
            && table.Contains("MERGEFIELD StatementNo", StringComparison.Ordinal));

        Assert.Contains("RDL-Align-Right", layoutTable);
        Assert.Contains("<w:tblInd w:type=\"dxa\" w:w=\"360\"", layoutTable);
        Assert.DoesNotContain(tables, table => table.Contains("MERGEFIELD CustomerName", StringComparison.Ordinal));
        Assert.Contains("RDL-Align-Left-Indent-360", documentXml);
    }

    private static void AssertMultiTextboxRowUsesLayoutTable(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string[] tables = GetDocxTables(documentXml);

        string layoutTable = Assert.Single(tables, table =>
            table.Contains("MERGEFIELD QuoteNo", StringComparison.Ordinal)
            && table.Contains("MERGEFIELD QuoteDate", StringComparison.Ordinal)
            && table.Contains("MERGEFIELD SalesRep", StringComparison.Ordinal)
            && table.Contains("MERGEFIELD ValidUntil", StringComparison.Ordinal));

        Assert.Contains("<w:tblInd w:type=\"dxa\" w:w=\"360\"", layoutTable);
        Assert.Contains("RDL-Align-Center", layoutTable);
        Assert.Contains("RDL-Align-Right", layoutTable);
        Assert.DoesNotContain(tables, table => table.Contains("MERGEFIELD CustomerName", StringComparison.Ordinal));
        Assert.Contains("RDL-Align-Left-Indent-360", documentXml);
    }

    private static void AssertPositionedEmbeddedImageIsRendered(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string[] tables = GetDocxTables(documentXml);

        Assert.DoesNotContain("Image placeholder: Logo", documentXml);
        Assert.Contains("Embedded Image Example", documentXml);
        Assert.DoesNotContain(tables, table => table.Contains("<w:drawing>", StringComparison.Ordinal));
        Assert.Contains("<wp:anchor", documentXml);
        Assert.Contains("<wp:positionH relativeFrom=\"page\"", documentXml);
        Assert.Contains("<wp:positionV relativeFrom=\"page\"", documentXml);
        Assert.Contains("<wp:posOffset>685800</wp:posOffset>", documentXml);
        Assert.Contains("<wp:posOffset>280035</wp:posOffset>", documentXml);

        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertPositionedImageUsesFlowAroundMode(string txFile)
    {
        ServerTextControl.EntryAssembly = typeof(TxTemplateGenerator).Assembly;
        using ServerTextControl tx = new();
        tx.Create();
        tx.Load(txFile, StreamType.InternalUnicodeFormat);

        TXTextControl.Image image = Assert.Single(tx.Images.Cast<TXTextControl.Image>());
        Assert.Equal(ImageInsertionMode.DisplaceCompleteLines | ImageInsertionMode.FixedOnPage, image.InsertionMode);
    }

    private static void AssertInlineEmbeddedImageIsRendered(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);

        Assert.DoesNotContain("Image placeholder: InlineLogo", documentXml);
        Assert.Contains("<wp:inline", documentXml);
        Assert.DoesNotContain("<wp:anchor", documentXml);

        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertHeaderAndFooterUseDocxParts(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string headerXml = ReadFirstDocxPart(docxFile, "word/header");
        string footerXml = ReadFirstDocxPart(docxFile, "word/footer");

        Assert.Contains("Section Body Content", documentXml);
        Assert.DoesNotContain("RDL Header ", documentXml);
        Assert.DoesNotContain("RDL Footer ", documentXml);
        Assert.Contains("RDL Header ", headerXml);
        Assert.Contains("RDL Footer ", footerXml);
        Assert.Contains("MERGEFIELD CustomerName", headerXml);
        Assert.Contains("MERGEFIELD CustomerName", footerXml);
    }

    private static void AssertStyledTableCellFormatting(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");
        string[] tables = GetDocxTables(documentXml);

        string tableXml = Assert.Single(tables, table =>
            table.Contains("Styled Table Cells", StringComparison.Ordinal) is false
            && table.Contains("MERGEFIELD Amount", StringComparison.Ordinal));

        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"1F4E79\"", tableXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"E2F0D9\"", tableXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"FFF2CC\"", tableXml);
        Assert.Contains("<w:vAlign w:val=\"center\"", tableXml);
        Assert.Contains("<w:trHeight w:hRule=\"atLeast\" w:val=\"576\"", tableXml);
        Assert.Contains("<w:trHeight w:hRule=\"atLeast\" w:val=\"504\"", tableXml);
        Assert.Contains("w:color=\"70AD47\"", tableXml);
        Assert.Contains("w:color=\"D6B656\"", tableXml);
        Assert.Contains("RDL-Align-Center", tableXml);
        Assert.Contains("RDL-Align-Right", tableXml);
        Assert.Contains("Secondary item note", tableXml);
        Assert.Contains("<w:drawing>", tableXml);
        Assert.Contains("<wp:inline", tableXml);
        Assert.Contains("<w:tcMar>", tableXml);
        Assert.Contains("<w:left w:type=\"dxa\" w:w=\"164\"", tableXml);
        Assert.Contains("RDL-Bold-FFFFFF", tableXml);
        Assert.Contains("RDL-160tw-666666", tableXml);
        Assert.Contains("<w:color w:val=\"FFFFFF\"", stylesXml);
        Assert.Contains("<w:color w:val=\"666666\"", stylesXml);

        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertNestedTablesAreRendered(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);

        Assert.Contains("Nested Customer Invoices", documentXml);
        Assert.Contains("MERGEFIELD CustomerName", documentXml);
        Assert.Contains("MERGEFIELD InvoiceNo", documentXml);
        Assert.Contains("MERGEFIELD InvoiceDate", documentXml);
        Assert.Contains("MERGEFIELD InvoiceTotal", documentXml);
        Assert.Contains("w:name=\"txmb_Customers\"", documentXml);
        Assert.Contains("w:name=\"txmb_CustomerInvoices\"", documentXml);

        Assert.True(System.Text.RegularExpressions.Regex.Matches(documentXml, "<w:tbl>").Count >= 2, "Expected the outer table and nested invoice table to be exported.");
        Assert.Contains("<w:gridCol w:w=\"3168\"", documentXml);
        Assert.Contains("<w:gridCol w:w=\"6912\"", documentXml);
        Assert.DoesNotContain("<w:gridCol w:w=\"2160\"></w:gridCol>\r\n\t\t\t\t<w:gridCol w:w=\"2016\"></w:gridCol>\r\n\t\t\t\t<w:gridCol w:w=\"2160\"></w:gridCol>\r\n\t\t\t\t<w:gridCol w:w=\"2160\"></w:gridCol>", documentXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"E2F0D9\"", documentXml);
        Assert.Contains("RDL-Align-Right", documentXml);
    }

    private static void AssertReportSectionsAndSubreportsAreRendered(string docxFile, string reportFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string reportJson = File.ReadAllText(reportFile);

        Assert.Contains("MERGEFIELD report_name", documentXml);
        Assert.Contains("INCLUDETEXT", documentXml);
        Assert.Contains("Report Documentation Variables", documentXml);
        Assert.Contains("ItemID: ", documentXml);
        Assert.Contains("MERGEFIELD ItemID", documentXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"DCDCDC\"", documentXml);
        Assert.Contains("Subreport INCLUDETEXT fields: 1", reportJson);
        Assert.Contains("Subreports: 1 INCLUDETEXT field(s) generated", reportJson);
    }

    private static void AssertComplexInvoiceUsesSupportedFeatures(string docxFile, string txFile, string reportFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string headerXml = ReadFirstDocxPart(docxFile, "word/header");
        string footerXml = ReadFirstDocxPart(docxFile, "word/footer");
        string reportJson = File.ReadAllText(reportFile);

        Assert.Contains("Complex Invoice", documentXml);
        Assert.Contains("MERGEFIELD InvoiceNo", documentXml);
        Assert.Contains("MERGEFIELD Description", documentXml);
        Assert.Contains("MERGEFIELD AdjustmentName", documentXml);
        Assert.Contains("INCLUDETEXT", documentXml);
        Assert.Contains("Invoice Line Terms", documentXml);
        Assert.Contains("MERGEFIELD LineNo", documentXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"1F4E79\"", documentXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"E2F0D9\"", documentXml);
        Assert.Contains("<w:shd w:color=\"auto\" w:fill=\"FFF2CC\"", documentXml);
        Assert.Contains("<wp:anchor", documentXml);
        Assert.Contains("Prepared by ", headerXml);
        Assert.Contains("MERGEFIELD PreparedBy", headerXml);
        Assert.Contains("Thank you for your business.", footerXml);
        Assert.Contains("MERGEFIELD InvoiceNo", footerXml);
        Assert.Contains("Subreport INCLUDETEXT fields: 1", reportJson);

        AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_InvoiceItems");
        AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_LineAdjustments");

        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertGroupedTablixUsesHierarchyDetailRow(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        int preparedByIndex = documentXml.IndexOf("MERGEFIELD PreparedBy", StringComparison.Ordinal);
        int bookmarkIndex = documentXml.IndexOf("w:name=\"txmb_GroupedItems\"", StringComparison.Ordinal);
        int itemNameIndex = documentXml.IndexOf("MERGEFIELD ItemName", StringComparison.Ordinal);
        int amountIndex = documentXml.IndexOf("MERGEFIELD Amount", StringComparison.Ordinal);

        Assert.True(preparedByIndex >= 0, "Expected header parameter field.");
        Assert.True(bookmarkIndex >= 0, "Expected grouped-items merge block bookmark.");
        Assert.True(itemNameIndex >= 0, "Expected detail ItemName field.");
        Assert.True(amountIndex >= 0, "Expected detail Amount field.");
        Assert.True(bookmarkIndex > preparedByIndex, "Expected merge block after the static header row.");
        Assert.True(bookmarkIndex < itemNameIndex, "Expected merge block to start before the detail row content.");
        Assert.True(bookmarkIndex < amountIndex, "Expected merge block to include the amount field.");
    }

    private static void AssertGroupedCardLayoutUsesMergedCellsAndGroupedMergeBlock(string docxFile, string txFile, string reportFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string headerXml = ReadFirstDocxPart(docxFile, "word/header");
        string reportJson = File.ReadAllText(reportFile);

        Assert.Contains("<w:gridSpan w:val=\"2\"", documentXml);
        Assert.Matches("<w:top[^>]+w:val=\"single\"", documentXml);
        Assert.Contains("MERGEFIELD CardNameLabel", documentXml);
        Assert.Contains("MERGEFIELD FullWidthNote", documentXml);
        Assert.Contains("MERGEFIELD Signature", documentXml);
        Assert.Contains("MERGEFIELD OrganizationTitle", headerXml);
        Assert.Contains("MERGEFIELD CardTitle", headerXml);
        Assert.Contains("Before-1152", headerXml);
        Assert.DoesNotContain("[Review:", documentXml);
        Assert.Contains("\"QualityScore\": 100", reportJson);
        AssertTxContainsMergeBlockSubTextPart(txFile, "txmb_Cards");
    }

    private static void AssertTextDecorationsUseInlineStyles(string docxFile)
    {
        string documentXml = ReadDocumentXml(docxFile);
        string stylesXml = ReadDocxPart(docxFile, "word/styles.xml");

        Assert.Contains("Bold italic underline text", documentXml);
        Assert.Contains("Line-through text", documentXml);
        Assert.Contains("RDL-Tahoma-240tw-Bold-Italic-Underline", stylesXml);
        Assert.Contains("<w:b>", stylesXml);
        Assert.Contains("<w:i>", stylesXml);
        Assert.Contains("<w:u w:val=\"single\"", stylesXml);
        Assert.Contains("RDL-Georgia-220tw-Strikeout-666666", stylesXml);
        Assert.Contains("<w:strike>", stylesXml);
        Assert.Contains("<w:color w:val=\"666666\"", stylesXml);
    }

    private static string ReadDocumentXml(string docxFile)
    {
        return ReadDocxPart(docxFile, "word/document.xml");
    }

    private static string[] GetDocxTables(string documentXml)
    {
        return System.Text.RegularExpressions.Regex.Matches(documentXml, "(?s)<w:tbl>.*?</w:tbl>")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => match.Value)
            .ToArray();
    }

    private static string ReadDocxPart(string docxFile, string partName)
    {
        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        ZipArchiveEntry documentEntry = archive.GetEntry(partName)
            ?? throw new InvalidOperationException($"The DOCX does not contain {partName}.");

        using StreamReader reader = new(documentEntry.Open());
        return reader.ReadToEnd();
    }

    private static string ReadFirstDocxPart(string docxFile, string partPrefix)
    {
        using ZipArchive archive = ZipFile.OpenRead(docxFile);
        ZipArchiveEntry documentEntry = archive.Entries
            .Where(entry => entry.FullName.StartsWith(partPrefix, StringComparison.OrdinalIgnoreCase)
                && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => entry.FullName)
            .FirstOrDefault()
            ?? throw new InvalidOperationException($"The DOCX does not contain a part starting with {partPrefix}.");

        using StreamReader reader = new(documentEntry.Open());
        return reader.ReadToEnd();
    }
}
