namespace Altinn.App.Analyzers;

public static class Diagnostics
{
    public static readonly DiagnosticDescriptor UnknownError = Warning(
        "ALTINNAPP9999",
        Category.General,
        "Unknown analyzer error",
        "Unknown error occurred during analysis, contact support: '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor ProjectNotFound = Warning(
        "ALTINNAPP0001",
        Category.General,
        "Altinn app project not found",
        "While starting analysis, we couldn't find the project directory - contact support"
    );

    public static class CodeSmells
    {
        public static readonly DiagnosticDescriptor HttpContextAccessorUsage = Warning(
            "ALTINNAPP0500",
            Category.CodeSmells,
            "HttpContextAccessor dangerous usage",
            "IHttpContextAccessor.HttpContext should not be accessed in a constructor, see guidance at: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/use-http-context?view=aspnetcore-8.0#httpcontext-isnt-thread-safe"
        );
    }

    public static class FormDataWrapperGenerator
    {
        public static readonly DiagnosticDescriptor AppMetadataError = Warning(
            "ALTINNAPP0002",
            Category.Metadata,
            "Application metadata error",
            "Error in applicationmetadata.json: {0}"
        );
    }

    public static class Signing
    {
        // Warnings, since none of these stop a v8 app from running. '{1}' is what the task keeps in the data type.
        public static readonly DiagnosticDescriptor DataTypeNotAppOwned = Warning(
            "ALTINNAPP1016",
            Category.Process,
            "Data type must be app-owned",
            "Task '{0}' keeps {1} in the data type '{2}', whose allowedContributors is not exactly [\"app:owned\"]. "
                + "Parties other than the app may be able to change that data through the app's API. Set "
                + "allowedContributors to [\"app:owned\"], and remove any non-empty allowedContributers."
        );

        // Process next without an action is authorized by write as well as sign in a signing task
        // (ProcessEngineAuthorizer), and an IUserActionAuthorizer for the sign action does not run for write, so only
        // validation keeps an unsigned instance in the task. The analyzer cannot see whether a validator of the
        // app's own requires the signatures. '{1}' says what does not apply, '{2}' how to fix it.
        public static readonly DiagnosticDescriptor SigningTaskRequiresNoSignature = Warning(
            "ALTINNAPP1031",
            Category.Process,
            "Signing task can be completed without a signature",
            "Signing task '{0}' requires no signature: {1}. A user with the write or the sign right in the task can "
                + "then move the instance on unsigned. {2}. Suppress this warning if a validator of the app's own "
                + "requires the signatures."
        );

        // Storage enforces a data type's required actions, in its own API as well as through the app. It does not
        // enforce allowedContributors, which only the app's API does. '{3}' is what the data type lacks, and '{4}'
        // what follows.
        public static readonly DiagnosticDescriptor SigningDataTypeNotRestricted = Warning(
            "ALTINNAPP1032",
            Category.Process,
            "Signing data type must require an action to read and write",
            "Task '{0}' keeps {1} in the data type '{2}', which has {3}. {4}. Set actionRequiredToRead and "
                + "actionRequiredToWrite on the data type to an action, such as 'signature-access', and grant that "
                + "action to the service owner only in config/authorization/policy.xml. The app then reads and "
                + "writes the data as the service owner, which needs a Maskinporten client with the scopes "
                + "altinn:serviceowner/instances.read and altinn:serviceowner/instances.write."
        );
    }

    private const string DocsRoot = "https://docs.altinn.studio/nb/altinn-studio/reference/analysis/";
    private const string RulesRoot = DocsRoot + "rules/";

    private static DiagnosticDescriptor Warning(string id, string category, string title, string messageFormat) =>
        Create(id, title, messageFormat, category, DiagnosticSeverity.Warning);

    private static DiagnosticDescriptor Error(string id, string category, string title, string messageFormat) =>
        Create(id, title, messageFormat, category, DiagnosticSeverity.Error);

    private static DiagnosticDescriptor Create(
        string id,
        string title,
        string messageFormat,
        string category,
        DiagnosticSeverity severity
    ) => new(id, title, messageFormat, category, severity, true, helpLinkUri: RulesRoot + id.ToLowerInvariant());

    private static class Category
    {
        public const string General = nameof(General);
        public const string Metadata = nameof(Metadata);
        public const string CodeSmells = nameof(CodeSmells);
        public const string Process = nameof(Process);
    }
}
