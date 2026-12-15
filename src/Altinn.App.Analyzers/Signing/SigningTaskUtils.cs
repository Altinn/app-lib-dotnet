using System.Xml;
using System.Xml.Linq;
using Altinn.App.Analyzers.Utils;
using NanoJsonReader;

namespace Altinn.App.Analyzers.Signing;

/// <summary>
/// Checks what keeps the signatures of a signing task trustworthy, which is configuration that the app runs without.
/// <para>
/// Users must not change the signatures and signee states through the app. Only a data type whose
/// <c>allowedContributors</c> is exactly <c>app:owned</c> keeps them from it, and the app checks that only in the
/// Development environment (AllowedContributorsHelper).
/// </para>
/// <para>
/// A signing task must not let an instance leave unsigned. Leaving the task is a matter for validation, not for who
/// may sign (ProcessEngineAuthorizer), and of what the runtime validates by itself, two things require a signature:
/// <list type="bullet">
/// <item>
/// SigningTaskValidator, which runs only when <c>runDefaultValidator</c> is true. It requires the <c>minCount</c> of
/// the signature data type, and a signature from every signee of a signee provider, which can name none.
/// </item>
/// <item>
/// DefaultTaskValidator, which requires the <c>minCount</c> of a data type only in the task its <c>taskId</c> names.
/// </item>
/// </list>
/// </para>
/// The process is read as the runtime deserializes it: the tasks directly in the first <c>process</c>, the first
/// <c>altinn:taskExtension</c> of a task and the first <c>altinn:signatureConfig</c> in it. Data types are found by exact id, and the first one wins. Of two properties
/// with the same name in a data type, the last one wins.
/// </summary>
public static class SigningTaskUtils
{
    private const string ConfigFolder = "config/";
    private const string ProcessPath = ConfigFolder + "process/process.bpmn";
    private const string MetadataPath = ConfigFolder + "applicationmetadata.json";
    private const string SigningTaskType = "signing";
    private const string AppOwned = "app:owned";

    private static readonly XNamespace _bpmn = "http://www.omg.org/spec/BPMN/20100524/MODEL";

    // NOSONAR: an XML namespace name, which is an identifier and not an address the app calls.
    private static readonly XNamespace _altinn = "http://altinn.no/process"; // NOSONAR

    /// <summary>The settings that name a data type the task keeps signing data in, and what it keeps there.</summary>
    private static readonly (string Setting, string What)[] _keptData =
    [
        ("signatureDataType", "its signatures"),
        ("signeeStatesDataTypeId", "its signee states"),
    ];

    /// <summary>
    /// Appends a diagnostic for every signing task that requires no signature, and for each data type a signing task
    /// keeps its signatures and signee states in that is not app-owned. <paramref name="projectDirectory"/> is the
    /// directory of the app's project file, or null when it is not known.
    /// </summary>
    public static void CollectDiagnostics(
        ImmutableArray<AdditionalText> additionalFiles,
        string? projectDirectory,
        CancellationToken token,
        List<Diagnostic> diagnostics
    )
    {
        // Without both there is nothing to reason about; the app does not start then.
        if (
            AppFile(additionalFiles, projectDirectory, ProcessPath) is not { } processFile
            || AppFile(additionalFiles, projectDirectory, MetadataPath) is not { } metadataFile
            || processFile.GetText(token)?.ToString() is not { } processContent
            || metadataFile.GetText(token)?.ToString() is not { } metadataContent
            || ReadDataTypes(metadataContent) is not { } dataTypes
        )
        {
            return;
        }

        XDocument document;
        try
        {
            // The checks need no DTD, and the compiler must not fetch one that the file names.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreWhitespace = true,
            };
            using var reader = XmlReader.Create(new StringReader(processContent), settings);
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return;
        }

        var tasks =
            document
                .Root?.Element(_bpmn + "process")
                ?.Elements()
                .Where(e => e.Name == _bpmn + "task" || e.Name == _bpmn + "serviceTask")
            ?? [];
        foreach (var task in tasks)
        {
            if (
                task.Attribute("id")?.Value is not { Length: > 0 } taskId
                || task.Element(_bpmn + "extensionElements")?.Element(_altinn + "taskExtension") is not { } extension
                || extension.Element(_altinn + "taskType")?.Value != SigningTaskType
                || extension.Element(_altinn + "signatureConfig") is not { } config
            )
            {
                continue;
            }

            void Report(DiagnosticDescriptor descriptor, XElement anchor, params object[] args) =>
                diagnostics.Add(
                    Diagnostic.Create(
                        descriptor,
                        FileLocationHelper.GetXmlElementLocation(processFile, processContent, anchor),
                        args
                    )
                );

            if (FindUnenforced(config, taskId, dataTypes) is (var anchor, var reason, var fix))
            {
                Report(Diagnostics.Signing.SigningTaskRequiresNoSignature, anchor, taskId, reason, fix);
            }

            foreach (var (setting, what) in _keptData)
            {
                if (
                    config.Element(_altinn + setting) is not { } element
                    || dataTypes.Find(d => d.Id == element.Value) is not { } dataType
                )
                {
                    continue;
                }

                if (!dataType.AppOwned)
                {
                    Report(Diagnostics.Signing.DataTypeNotAppOwned, element, taskId, what, dataType.Id);
                }
            }
        }
    }

    /// <summary>
    /// Why nothing requires a signature in the task and how to fix it, or null when something does. A configuration
    /// the app fails on is left alone.
    /// </summary>
    private static (XElement Anchor, string Reason, string Fix)? FindUnenforced(
        XElement config,
        string taskId,
        List<DataType> dataTypes
    )
    {
        var signatureDataTypeElement = config.Element(_altinn + "signatureDataType");
        if (signatureDataTypeElement?.Value is not { } signatureDataTypeId)
        {
            return null;
        }

        var runDefaultValidatorElement = config.Element(_altinn + "runDefaultValidator");
        if (ReadBoolean(runDefaultValidatorElement) is not { } runDefaultValidator)
        {
            return null;
        }

        const string Setting = "<altinn:signatureConfig><altinn:runDefaultValidator>";

        // SigningTaskValidator reads the first data type with the id, DefaultTaskValidator every one.
        if (dataTypes.Find(d => d.Id == signatureDataTypeId) is not { } signatureDataType)
        {
            // SigningTaskValidator fails without the data type, so no instance leaves the task when it runs.
            const string DataTypeSetting = "<altinn:signatureConfig><altinn:signatureDataType>";
            var names = signatureDataTypeId.Length > 0 ? $"names '{signatureDataTypeId}', which" : "is empty, so it";
            return runDefaultValidator
                ? null
                : (
                    signatureDataTypeElement,
                    $"{DataTypeSetting} {names} is not the id of a data type in {MetadataPath}, and {Setting} is "
                        + "not true",
                    $"Set {DataTypeSetting} to the id of the data type the task keeps its signatures in"
                );
        }

        if (signatureDataType.MinCount is not { } minCount)
        {
            return null;
        }

        var minCountAppliesInTask = dataTypes.Exists(d =>
            d.Id == signatureDataTypeId && d.MinCount > 0 && d.TaskId == taskId
        );
        if (minCountAppliesInTask || (runDefaultValidator && minCount > 0))
        {
            return null;
        }

        var signatures = $"the data type '{signatureDataTypeId}'";
        const string SetMinCount = "the data type's minCount to the fewest signatures the task needs, 1 or more";
        var anchor = runDefaultValidatorElement ?? config;
        if (runDefaultValidator)
        {
            // Every signee must then sign, but only a minCount holds when the signee provider names no signees.
            var hasSigneeProvider = !string.IsNullOrEmpty(config.Element(_altinn + "signeeProviderId")?.Value);
            return (
                anchor,
                hasSigneeProvider
                    ? $"{signatures} has no minCount above 0, and the signee provider can name no signees"
                    : $"{signatures} has no minCount above 0",
                $"Set {SetMinCount}"
            );
        }

        if (minCount > 0)
        {
            return (
                anchor,
                $"{Setting} is not true, and the minCount of {signatures} applies only in a task that its taskId binds it to",
                $"Set {Setting} to true"
            );
        }

        return (
            anchor,
            $"{Setting} is not true, and {signatures} has no minCount above 0",
            $"Set {Setting} to true, and {SetMinCount}"
        );
    }

    /// <summary>
    /// The element's value as XmlSerializer reads a <c>bool</c>: false when the element is absent, and null when the
    /// app cannot read the value.
    /// </summary>
    private static bool? ReadBoolean(XElement? element)
    {
        if (element is null)
        {
            return false;
        }

        try
        {
            return XmlConvert.ToBoolean(element.Value);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// The file the app reads: the one at <paramref name="relativePath"/> in the project directory. The additional
    /// files hold every file in the config folder, which can include a copy of the file further down. When the
    /// project directory is not known, or the compiler spells the path another way, it is the file whose path ends
    /// with <paramref name="relativePath"/> and whose config folder holds every other such file. Null when there is
    /// none.
    /// </summary>
    private static AdditionalText? AppFile(
        ImmutableArray<AdditionalText> files,
        string? projectDirectory,
        string relativePath
    )
    {
        if (projectDirectory is not null)
        {
            var path = projectDirectory.Replace('\\', '/').TrimEnd('/') + "/" + relativePath;
            var file = files.FirstOrDefault(f =>
                string.Equals(f.Path.Replace('\\', '/'), path, StringComparison.OrdinalIgnoreCase)
            );
            if (file is not null)
            {
                return file;
            }
        }

        // A whole path segment, so that a file in a folder such as old-config is not taken for the app's.
        var matches = files
            .Select(f => (File: f, Path: "/" + f.Path.Replace('\\', '/')))
            .Where(m => m.Path.EndsWith("/" + relativePath, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Path.Length)
            .ToList();
        if (matches.Count == 0)
        {
            return null;
        }

        var configFolder = matches[0].Path.Substring(0, matches[0].Path.Length - relativePath.Length) + ConfigFolder;
        return matches.Skip(1).All(m => m.Path.StartsWith(configFolder, StringComparison.OrdinalIgnoreCase))
            ? matches[0].File
            : null;
    }

    /// <summary>
    /// The data types with a string id, in file order, or null when the file is not valid JSON with a
    /// <c>dataTypes</c> array.
    /// </summary>
    private static List<DataType>? ReadDataTypes(string content)
    {
        try
        {
            var metadata = JsonValue.Parse(content);
            if (
                metadata.Type != JsonType.Object
                || Property(metadata, "dataTypes") is not { Type: JsonType.Array } list
            )
            {
                return null;
            }

            var dataTypes = new List<DataType>();
            foreach (var item in list.GetArrayValues())
            {
                if (item.Type != JsonType.Object || Property(item, "id") is not { Type: JsonType.String } id)
                {
                    continue;
                }

                // Like AllowedContributorsHelper: the obsolete spelling wins when it lists anything.
                var contributors = Strings(Property(item, "allowedContributers"));
                if (contributors is null || contributors.Count == 0)
                {
                    contributors = Strings(Property(item, "allowedContributors"));
                }

                dataTypes.Add(
                    new DataType(
                        id.GetString(),
                        contributors is { Count: 1 } && contributors[0] == AppOwned,
                        Property(item, "taskId") is { Type: JsonType.String } taskId ? taskId.GetString() : null,
                        MinCount(Property(item, "minCount"))
                    )
                );
            }

            return dataTypes;
        }
        catch (NanoJsonException)
        {
            return null;
        }
    }

    /// <summary>The property as the runtime reads it: names match ignoring case, and the last of several wins.</summary>
    private static JsonValue? Property(JsonValue value, string name) =>
        value
            .GetObjectValues()
            .LastOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase))
            ?.Value;

    private static List<string?>? Strings(JsonValue? value) =>
        value?.Type == JsonType.Array
            ? value.GetArrayValues().Select(v => v.Type == JsonType.String ? v.GetString() : null).ToList()
            : null;

    /// <summary>0 when it is absent, and null for a value the count cannot be told from.</summary>
    private static int? MinCount(JsonValue? value)
    {
        if (value is null)
        {
            return 0;
        }

        if (value.Type != JsonType.Number)
        {
            return null;
        }

        var number = value.GetNumber();
        var isWhole = number >= int.MinValue && number <= int.MaxValue && Math.Floor(number) >= number;
        return isWhole ? (int)number : null;
    }

    /// <param name="Id">The data type's id.</param>
    /// <param name="AppOwned">Whether the contributor list the runtime uses is exactly <c>app:owned</c>.</param>
    /// <param name="TaskId">The task the data type is bound to, or null.</param>
    /// <param name="MinCount">0 when absent, and null when it is not a whole number.</param>
    private sealed record DataType(string Id, bool AppOwned, string? TaskId, int? MinCount);
}
