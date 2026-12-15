namespace Altinn.App.Analyzers.Signing;

/// <summary>
/// Checks the signing tasks in <c>config/process/process.bpmn</c> against <c>config/applicationmetadata.json</c> at
/// build time. The app runs with a signing task that requires no signature, or whose signatures others than the app
/// can change, so nothing else shows it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SigningTaskAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Diagnostics.Signing.DataTypeNotAppOwned, Diagnostics.Signing.SigningTaskRequiresNoSignature];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationAction(CompilationAnalysisAction);
    }

    private static void CompilationAnalysisAction(CompilationAnalysisContext compilationContext)
    {
        var options = compilationContext.Options.AnalyzerConfigOptionsProvider;
        if (!options.IsAltinnApp())
            return;

        var diagnostics = new List<Diagnostic>();
        SigningTaskUtils.CollectDiagnostics(
            compilationContext.Options.AdditionalFiles,
            compilationContext.CancellationToken,
            diagnostics
        );

        foreach (var diagnostic in diagnostics)
        {
            compilationContext.ReportDiagnostic(diagnostic);
        }
    }
}
