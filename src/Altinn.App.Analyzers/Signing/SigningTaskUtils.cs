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
/// A signing task must not let an instance leave unsigned. Authorization does not keep it there: process next without
/// an action is allowed by the <c>write</c> right as well as <c>sign</c> (ProcessEngineAuthorizer), which is how the
/// user who sends the instance on does so once the signees have signed, and an <c>IUserActionAuthorizer</c> for the
/// sign action does not run for <c>write</c>. Only validation does, and of what the runtime validates by itself, two
/// things require a signature:
/// <list type="bullet">
/// <item>
/// SigningTaskValidator, which runs only when <c>runDefaultValidator</c> is true. It requires the <c>minCount</c> of
/// the signature data type, and a signature from every signee of a signee provider.
/// </item>
/// <item>
/// DefaultTaskValidator, which requires the <c>minCount</c> of a data type only in the task its <c>taskId</c> names.
/// </item>
/// </list>
/// </para>
/// <para>
/// And users must not read or change the signatures and signee states outside the app either. Storage, which users
/// can call themselves, does not enforce <c>allowedContributors</c>. It enforces a data type's
/// <c>actionRequiredToRead</c> and <c>actionRequiredToWrite</c>. The app reads and writes a data type that has one as
/// the service owner (SigningInstanceDataAccessorExtensions).
/// </para>
/// The process is read as the runtime deserializes it: the first <c>altinn:taskExtension</c> of a task and the first
/// <c>altinn:signatureConfig</c> in it. Data types are found by exact id, and the first one wins.
/// </summary>
public static class SigningTaskUtils
{
    private const string ProcessPath = "config/process/process.bpmn";
    private const string MetadataPath = "config/applicationmetadata.json";
    private const string SigningTaskType = "signing";
    private const string AppOwned = "app:owned";

    private static readonly XNamespace _bpmn = "http://www.omg.org/spec/BPMN/20100524/MODEL";
    private static readonly XNamespace _altinn = "http://altinn.no/process";

    /// <summary>The settings that name a data type the task keeps signing data in, and what it keeps there.</summary>
    private static readonly (string Setting, string What)[] _keptData =
    [
        ("signatureDataType", "its signatures"),
        ("signeeStatesDataTypeId", "its signee states"),
    ];

    /// <summary>
    /// Appends a diagnostic for every signing task that requires no signature, and for each data type a signing task
    /// keeps its signatures and signee states in that users can read or change.
    /// </summary>
    public static void CollectDiagnostics(
        ImmutableArray<AdditionalText> additionalFiles,
        CancellationToken token,
        List<Diagnostic> diagnostics
    )
    {
        // Without exactly one of each there is nothing to reason about; the app does not start then.
        if (
            Single(additionalFiles, ProcessPath) is not { } processFile
            || Single(additionalFiles, MetadataPath) is not { } metadataFile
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
            document = XDocument.Parse(processContent, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return;
        }

        foreach (
            var task in document.Descendants().Where(e => e.Name == _bpmn + "task" || e.Name == _bpmn + "serviceTask")
        )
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

                if (DescribeUnrestricted(dataType) is (var lacks, var consequence))
                {
                    Report(
                        Diagnostics.Signing.SigningDataTypeNotRestricted,
                        element,
                        taskId,
                        what,
                        dataType.Id,
                        lacks,
                        consequence
                    );
                }
            }
        }
    }

    /// <summary>
    /// Why nothing requires a signature in the task and how to fix it, or null when something does. A configuration
    /// the app cannot read is left alone.
    /// </summary>
    private static (XElement Anchor, string Reason, string Fix)? FindUnenforced(
        XElement config,
        string taskId,
        List<DataType> dataTypes
    )
    {
        // SigningTaskValidator reads the first data type with the id, DefaultTaskValidator every one.
        if (
            config.Element(_altinn + "signatureDataType")?.Value is not { } signatureDataTypeId
            || dataTypes.Find(d => d.Id == signatureDataTypeId) is not { MinCount: { } minCount }
        )
        {
            return null;
        }

        var runDefaultValidatorElement = config.Element(_altinn + "runDefaultValidator");
        if (ReadBoolean(runDefaultValidatorElement) is not { } runDefaultValidator)
        {
            return null;
        }

        // SigningProcessTask resolves signees only when both are set, and checks them for null only.
        var hasSignees =
            config.Element(_altinn + "signeeProviderId") is not null
            && config.Element(_altinn + "signeeStatesDataTypeId") is not null;
        var minCountAppliesInTask = dataTypes.Exists(d =>
            d.Id == signatureDataTypeId && d.MinCount > 0 && d.TaskId == taskId
        );
        if (minCountAppliesInTask || (runDefaultValidator && (minCount > 0 || hasSignees)))
        {
            return null;
        }

        var signatures = $"the data type '{signatureDataTypeId}'";
        const string Setting = "<altinn:signatureConfig><altinn:runDefaultValidator>";
        var anchor = runDefaultValidatorElement ?? config;
        if (runDefaultValidator)
        {
            return (
                anchor,
                $"{signatures} has no minCount above 0, and the task has no signee provider whose signees must sign",
                "Set the data type's minCount to the number of signatures the task needs"
            );
        }

        if (minCount > 0)
        {
            return (
                anchor,
                $"{Setting} is not true, and the minCount of {signatures} applies only in the task that its taskId names",
                $"Set {Setting} to true"
            );
        }

        return (
            anchor,
            $"{Setting} is not true, and {signatures} has no minCount above 0",
            hasSignees
                ? $"Set {Setting} to true, which requires every signee to sign"
                : $"Set {Setting} to true, and the data type's minCount to the number of signatures the task needs"
        );
    }

    /// <summary>
    /// Which required action the data type lacks and what users can do then, or null when it has both.
    /// </summary>
    private static (string Lacks, string Consequence)? DescribeUnrestricted(DataType dataType)
    {
        const string CanRead = "Everyone who can read the instance can then read that data";
        const string InStorage = "through the Storage API, where allowedContributors does not apply";
        return (dataType.RequiresActionToRead, dataType.RequiresActionToWrite) switch
        {
            (true, true) => null,
            (false, true) => ("no actionRequiredToRead", CanRead),
            (true, false) => (
                "no actionRequiredToWrite",
                $"A user who can write to the instance can then change that data {InStorage}"
            ),
            (false, false) => (
                "neither actionRequiredToRead nor actionRequiredToWrite",
                $"{CanRead}, and a user who can write to it can change that data {InStorage}"
            ),
        };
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

    private static AdditionalText? Single(ImmutableArray<AdditionalText> files, string relativePath)
    {
        var matches = files
            .Where(f => f.Path.Replace('\\', '/').EndsWith(relativePath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>
    /// The data types with a string id, in file order, or null when the file is not valid JSON with a
    /// <c>dataTypes</c> array. The runtime matches property names ignoring case.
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
                        MinCount(Property(item, "minCount")),
                        NamesAnAction(Property(item, "actionRequiredToRead")),
                        NamesAnAction(Property(item, "actionRequiredToWrite"))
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

    private static JsonValue? Property(JsonValue value, string name) =>
        value
            .GetObjectValues()
            .FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase))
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
        return number >= int.MinValue && number <= int.MaxValue && number == Math.Floor(number) ? (int)number : null;
    }

    /// <summary>Whether Storage requires an action: it skips the check for a value that is null or blank.</summary>
    private static bool NamesAnAction(JsonValue? value) =>
        value is { Type: JsonType.String } && !string.IsNullOrWhiteSpace(value.GetString());

    /// <param name="Id">The data type's id.</param>
    /// <param name="AppOwned">Whether the contributor list the runtime uses is exactly <c>app:owned</c>.</param>
    /// <param name="TaskId">The task the data type is bound to, or null.</param>
    /// <param name="MinCount">0 when absent, and null when it is not a whole number.</param>
    /// <param name="RequiresActionToRead">Whether <c>actionRequiredToRead</c> names an action.</param>
    /// <param name="RequiresActionToWrite">Whether <c>actionRequiredToWrite</c> names an action.</param>
    private sealed record DataType(
        string Id,
        bool AppOwned,
        string? TaskId,
        int? MinCount,
        bool RequiresActionToRead,
        bool RequiresActionToWrite
    );
}
