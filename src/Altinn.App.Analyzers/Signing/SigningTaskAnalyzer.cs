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
        [
            Diagnostics.Signing.DataTypeNotAppOwned,
            Diagnostics.Signing.SigningTaskRequiresNoSignature,
            Diagnostics.UnknownError,
        ];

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
        try
        {
            SigningTaskUtils.CollectDiagnostics(
                compilationContext.Options.AdditionalFiles,
                options.ProjectDirectory(),
                compilationContext.CancellationToken,
                diagnostics
            );
        }
        catch (Exception exception)
            when (exception is not OperationCanceledException
                || !compilationContext.CancellationToken.IsCancellationRequested
            )
        {
            // The checks stay quiet about a file they cannot parse, so this is a fault of their own. A build that
            // said nothing would look as if the app had passed them.
            diagnostics.Add(
                Diagnostic.Create(
                    Diagnostics.UnknownError,
                    Location.None,
                    $"{nameof(SigningTaskAnalyzer)}: {exception.GetType().Name}: {exception.Message}",
                    exception.StackTrace?.Split('\n')[0].Trim() ?? ""
                )
            );
        }

        foreach (var diagnostic in diagnostics)
        {
            compilationContext.ReportDiagnostic(diagnostic);
        }
    }
}
