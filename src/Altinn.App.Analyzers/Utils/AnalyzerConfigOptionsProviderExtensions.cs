namespace Altinn.App.Analyzers;

public static class AnalyzerConfigOptionsProviderExtensions
{
    private const string IsAltinnAppProperty = "build_property.IsAltinnApp";
    private const string ProjectDirProperty = "build_property.ProjectDir";

    public static bool IsAltinnApp(this AnalyzerConfigOptionsProvider provider)
    {
        return provider.GlobalOptions.TryGetValue(IsAltinnAppProperty, out var value)
            && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The directory of the project file, which the .NET SDK passes to the compiler, or null.</summary>
    public static string? ProjectDirectory(this AnalyzerConfigOptionsProvider provider)
    {
        return
            provider.GlobalOptions.TryGetValue(ProjectDirProperty, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;
    }
}
