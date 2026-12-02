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
        if (!compilationContext.Options.AnalyzerConfigOptionsProvider.IsAltinnApp())
            return;

        var diagnostics = new List<Diagnostic>();
        try
        {
            SigningTaskUtils.CollectDiagnostics(
                compilationContext.Options.AdditionalFiles,
                compilationContext.CancellationToken,
                diagnostics
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException
                || !compilationContext.CancellationToken.IsCancellationRequested
            )
        {
            // A file the checks cannot read is not theirs to report, and must not surface as AD0001 in a build
            // that passed before.
            return;
        }

        foreach (var diagnostic in diagnostics)
        {
            compilationContext.ReportDiagnostic(diagnostic);
        }
    }
}
