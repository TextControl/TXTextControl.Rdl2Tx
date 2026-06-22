using System.Text.Json;
using System.Text;
using TextControl.RdlImport.Analysis;
using TextControl.RdlImport.Generation;
using TextControl.RdlImport.Mapping;
using TextControl.RdlImport.Model;
using TextControl.RdlImport.Parsing;

namespace TextControl.RdlImport;

public sealed record RdlConversionOptions
{
    public required string InputFile { get; init; }
    public required string OutputFile { get; init; }
    public string? ReportFile { get; init; }
    public TxTemplateFormat OutputFormat { get; init; } = TxTemplateFormat.Docx;
}

public sealed record RdlConversionResult(RdlReport Report, TemplateDocument Template, ConversionReport ConversionReport);

public sealed record RdlStreamConversionOptions
{
    public required Stream InputStream { get; init; }
    public required Stream OutputStream { get; init; }
    public string? ReportName { get; init; }
    public Stream? ReportStream { get; init; }
    public TxTemplateFormat OutputFormat { get; init; } = TxTemplateFormat.Docx;
    public bool LeaveOpen { get; init; } = true;
}

public sealed record RdlMemoryConversionResult(RdlConversionResult Conversion, byte[] Document, byte[] ReportJson);

public sealed class RdlToTxConverter
{
    private readonly RdlParser _parser = new();
    private readonly RdlAnalyzer _analyzer = new();
    private readonly RdlTemplateMapper _mapper = new();
    private readonly TxTemplateGenerator _generator = new();

    public RdlConversionResult Analyze(string inputFile)
    {
        using FileStream stream = File.OpenRead(inputFile);
        return Analyze(stream, Path.GetFileNameWithoutExtension(inputFile));
    }

    public RdlConversionResult Analyze(Stream inputStream, string? reportName = null)
    {
        ArgumentNullException.ThrowIfNull(inputStream);

        RdlReport report = _parser.Parse(inputStream, reportName);
        TemplateDocument template = _mapper.Map(report);
        ConversionReport conversionReport = _analyzer.Analyze(report);
        return new RdlConversionResult(report, template, conversionReport);
    }

    public RdlConversionResult Convert(RdlConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        using FileStream inputStream = File.OpenRead(options.InputFile);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.OutputFile))!);
        using FileStream outputStream = File.Create(options.OutputFile);
        using FileStream? reportStream = string.IsNullOrWhiteSpace(options.ReportFile)
            ? null
            : CreateReportStream(options.ReportFile);

        return Convert(new RdlStreamConversionOptions
        {
            InputStream = inputStream,
            OutputStream = outputStream,
            ReportName = Path.GetFileNameWithoutExtension(options.InputFile),
            ReportStream = reportStream,
            OutputFormat = options.OutputFormat,
            LeaveOpen = false
        });
    }

    public RdlConversionResult Convert(RdlStreamConversionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.InputStream);
        ArgumentNullException.ThrowIfNull(options.OutputStream);

        try
        {
            RdlConversionResult result = Analyze(options.InputStream, options.ReportName);
            _generator.Save(result.Template, options.OutputStream, options.OutputFormat);

            if (options.ReportStream is not null)
            {
                WriteReportJson(result.ConversionReport, options.ReportStream);
            }

            return result;
        }
        finally
        {
            if (!options.LeaveOpen)
            {
                options.InputStream.Dispose();
                options.OutputStream.Dispose();
                options.ReportStream?.Dispose();
            }
        }
    }

    public RdlMemoryConversionResult ConvertToMemory(Stream inputStream, TxTemplateFormat outputFormat = TxTemplateFormat.Docx, string? reportName = null)
    {
        ArgumentNullException.ThrowIfNull(inputStream);

        using MemoryStream documentStream = new();
        using MemoryStream reportStream = new();
        RdlConversionResult result = Convert(new RdlStreamConversionOptions
        {
            InputStream = inputStream,
            OutputStream = documentStream,
            ReportStream = reportStream,
            ReportName = reportName,
            OutputFormat = outputFormat
        });

        return new RdlMemoryConversionResult(result, documentStream.ToArray(), reportStream.ToArray());
    }

    public RdlMemoryConversionResult ConvertToMemory(byte[] rdlDocument, TxTemplateFormat outputFormat = TxTemplateFormat.Docx, string? reportName = null)
    {
        ArgumentNullException.ThrowIfNull(rdlDocument);

        using MemoryStream inputStream = new(rdlDocument, writable: false);
        return ConvertToMemory(inputStream, outputFormat, reportName);
    }

    public byte[] ConvertDocumentToMemory(Stream inputStream, TxTemplateFormat outputFormat = TxTemplateFormat.Docx, string? reportName = null)
    {
        return ConvertToMemory(inputStream, outputFormat, reportName).Document;
    }

    public byte[] ConvertDocumentToMemory(byte[] rdlDocument, TxTemplateFormat outputFormat = TxTemplateFormat.Docx, string? reportName = null)
    {
        return ConvertToMemory(rdlDocument, outputFormat, reportName).Document;
    }

    private static FileStream CreateReportStream(string reportFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportFile))!);
        return File.Create(reportFile);
    }

    private static void WriteReportJson(ConversionReport conversionReport, Stream outputStream)
    {
        string json = JsonSerializer.Serialize(conversionReport, new JsonSerializerOptions { WriteIndented = true });
        byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
        outputStream.Write(jsonBytes, 0, jsonBytes.Length);
    }
}
