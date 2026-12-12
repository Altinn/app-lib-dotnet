using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Altinn.App.Analyzers.Signing;
using Altinn.App.Analyzers.Tests.Fixtures;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Altinn.App.Analyzers.Tests.Signing;

public class SigningTaskAnalyzerTests
{
    private const string AppRoot = "/repo/App/";
    private const string ProcessPath = AppRoot + "config/process/process.bpmn";
    private const string MetadataPath = AppRoot + "config/applicationmetadata.json";

    private const string Process = """
        <?xml version="1.0" encoding="UTF-8"?>
        <bpmn:definitions xmlns:bpmn="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:altinn="http://altinn.no/process" id="Definitions_1">
          <bpmn:process id="Altinn_Process_Definition" isExecutable="true">
            <bpmn:task id="Task_Sign">
              <bpmn:extensionElements>
                <altinn:taskExtension>
                  <altinn:taskType>signing</altinn:taskType>
                  <altinn:signatureConfig>
                    <altinn:signatureDataType>signatures</altinn:signatureDataType>
                  </altinn:signatureConfig>
                </altinn:taskExtension>
              </bpmn:extensionElements>
            </bpmn:task>
          </bpmn:process>
        </bpmn:definitions>
        """;

    private const string Metadata = """{ "id": "ttd/app", "dataTypes": [{ "id": "signatures" }] }""";

    private static readonly Dictionary<string, string> _altinnApp = new()
    {
        ["build_property.IsAltinnApp"] = "true",
        ["build_property.ProjectDir"] = AppRoot,
    };

    [Fact]
    public async Task An_Altinn_App_Gets_The_Warnings_For_Its_Own_Files()
    {
        var diagnostics = await Analyze(
            _altinnApp,
            new InMemoryAdditionalText(AppRoot + "config/backup/config/process/process.bpmn", "<old />"),
            new InMemoryAdditionalText(ProcessPath, Process),
            new InMemoryAdditionalText(MetadataPath, Metadata)
        );

        Assert.Equal(["ALTINNAPP1016", "ALTINNAPP1031"], diagnostics.Select(d => d.Id).Order());
        Assert.All(diagnostics, d => Assert.Equal(ProcessPath, d.Location.GetLineSpan().Path));
    }

    [Fact]
    public async Task A_Project_That_Is_Not_An_Altinn_App_Gets_None()
    {
        var diagnostics = await Analyze(
            new() { ["build_property.ProjectDir"] = AppRoot },
            new InMemoryAdditionalText(ProcessPath, Process),
            new InMemoryAdditionalText(MetadataPath, Metadata)
        );

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task A_Fault_In_The_Checks_Is_Reported()
    {
        var diagnostics = await Analyze(
            _altinnApp,
            new ThrowingAdditionalText(ProcessPath),
            new InMemoryAdditionalText(MetadataPath, Metadata)
        );

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("ALTINNAPP9999", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("SigningTaskAnalyzer: InvalidOperationException: no text", diagnostic.GetMessage());
    }

    [Fact]
    public async Task A_File_That_Cannot_Be_Parsed_Is_Not_A_Fault_In_The_Checks()
    {
        var diagnostics = await Analyze(
            _altinnApp,
            new InMemoryAdditionalText(ProcessPath, Process),
            new InMemoryAdditionalText(MetadataPath, "{ \"id\": \"")
        );

        Assert.Empty(diagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(
        Dictionary<string, string> globalOptions,
        params AdditionalText[] additionalFiles
    )
    {
        var compilation = CSharpCompilation.Create(
            "App",
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([.. additionalFiles], new GlobalOptionsProvider(globalOptions)),
            static (exception, _, diagnostic) => Assert.Fail($"Analyzer exception due to {diagnostic.Id}: {exception}"),
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false
        );

        return await compilation
            .WithAnalyzers([new SigningTaskAnalyzer()], options)
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None);
    }

    private sealed class ThrowingAdditionalText(string path) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("no text");
    }

    private sealed class GlobalOptionsProvider(Dictionary<string, string> globalOptions) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(globalOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options([]);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options([]);

        private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
                values.TryGetValue(key, out value);
        }
    }
}
