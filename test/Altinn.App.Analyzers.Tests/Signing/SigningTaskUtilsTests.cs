using System.Collections.Immutable;
using Altinn.App.Analyzers.Signing;
using Altinn.App.Analyzers.Tests.Fixtures;
using Microsoft.CodeAnalysis;

namespace Altinn.App.Analyzers.Tests.Signing;

public class SigningTaskUtilsTests
{
    private const string AppRoot = "/repo/App/";
    private const string ProcessPath = AppRoot + "config/process/process.bpmn";
    private const string MetadataPath = AppRoot + "config/applicationmetadata.json";

    private const string NotAppOwned = "ALTINNAPP1016";
    private const string RequiresNoSignature = "ALTINNAPP1031";

    private const string AppOwned = """ "allowedContributors": ["app:owned"] """;
    private const string RunDefaultValidator = "<altinn:runDefaultValidator>true</altinn:runDefaultValidator>";
    private const string SigneeProvider =
        "<altinn:signeeProviderId>founders</altinn:signeeProviderId><altinn:signeeStatesDataTypeId>signeeStates</altinn:signeeStatesDataTypeId>";

    [Fact]
    public void A_Signing_Task_Set_Up_As_The_Docs_Describe_Is_Valid()
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator + SigneeProvider));
        var metadata = Metadata(
            DataType("signatures", AppOwned, """ "minCount": 1 """),
            DataType("signeeStates", AppOwned)
        );

        Assert.Empty(Collect(process, metadata));
    }

    [Theory]
    // The default validator requires the minCount.
    [InlineData(RunDefaultValidator, """ "minCount": 1 """, null)]
    [InlineData(RunDefaultValidator + SigneeProvider, """ "minCount": 1 """, null)]
    [InlineData("<altinn:runDefaultValidator> 1 </altinn:runDefaultValidator>", """ "minCount": 1 """, null)]
    [InlineData(RunDefaultValidator, "", "the data type 'signatures' has no minCount above 0. An instance")]
    // It also requires every signee of a signee provider to sign, which holds only when the provider names one.
    [InlineData(
        RunDefaultValidator + SigneeProvider,
        "",
        "has no minCount above 0, and the signee provider can name no signees"
    )]
    // An empty signeeProviderId names no provider.
    [InlineData(
        RunDefaultValidator
            + "<altinn:signeeProviderId/><altinn:signeeStatesDataTypeId>signeeStates</altinn:signeeStatesDataTypeId>",
        "",
        "has no minCount above 0. An instance"
    )]
    // Without it, a minCount applies only in the task the data type's taskId names.
    [InlineData("", """ "minCount": 1, "taskId": "Task_Sign" """, null)]
    [InlineData("", """ "minCount": 1 """, "applies only in a task that its taskId binds it to")]
    [InlineData(
        "",
        """ "minCount": 1, "taskId": "Task_Other" """,
        "applies only in a task that its taskId binds it to"
    )]
    [InlineData("", "", "is not true, and the data type 'signatures' has no minCount above 0")]
    [InlineData("", """ "taskId": "Task_Sign" """, "is not true, and the data type 'signatures' has no minCount")]
    [InlineData(SigneeProvider, "", "is not true, and the data type 'signatures' has no minCount above 0")]
    public void A_Signing_Task_Needs_A_Validator_That_Requires_Signatures(
        string config,
        string dataType,
        string? expectedReason
    )
    {
        var process = Process(SigningTask("Task_Sign", config));
        var metadata = Metadata(DataType("signatures", AppOwned, dataType));

        var diagnostics = Collect(process, metadata);

        if (expectedReason is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(RequiresNoSignature, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains(expectedReason, diagnostic.GetMessage());
        Assert.Equal(ProcessPath, diagnostic.Location.GetLineSpan().Path);
    }

    [Theory]
    [InlineData("""["app:owned"]""", null, true)]
    [InlineData(null, null, false)]
    [InlineData("[]", null, false)]
    [InlineData("""["app:owned", "org:ttd"]""", null, false)]
    // The obsolete spelling is read first, and wins when it lists anything.
    [InlineData(null, """["app:owned"]""", true)]
    [InlineData("""["app:owned"]""", "[]", true)]
    [InlineData("""["app:owned"]""", """["org:ttd"]""", false)]
    public void Signatures_And_Signee_States_Need_An_App_Owned_Data_Type(
        string? allowedContributors,
        string? allowedContributers,
        bool appOwned
    )
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator + SigneeProvider));
        var contributors =
            (allowedContributors is null ? "" : $""" "allowedContributors": {allowedContributors} """)
            + (allowedContributors is null || allowedContributers is null ? "" : ",")
            + (allowedContributers is null ? "" : $""" "allowedContributers": {allowedContributers} """);
        var metadata = Metadata(
            DataType("signatures", contributors, """ "minCount": 1 """),
            DataType("signeeStates", contributors)
        );

        var diagnostics = Collect(process, metadata);

        if (appOwned)
        {
            Assert.Empty(diagnostics);
            return;
        }

        Assert.All(diagnostics, d => Assert.Equal(NotAppOwned, d.Id));
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(
            ["<altinn:signatureDataType", "<altinn:signeeStatesDataTypeId"],
            diagnostics.Select(d => Text(process, d))
        );
        Assert.StartsWith(
            "Task 'Task_Sign' keeps its signatures in the data type 'signatures', whose allowedContributors is not",
            diagnostics[0].GetMessage()
        );
    }

    [Theory]
    // A signature data type that is not in applicationmetadata.json is not this rule's to report.
    [InlineData("<altinn:signatureDataType>unknown</altinn:signatureDataType>" + RunDefaultValidator, "")]
    [InlineData("<altinn:signatureDataType>unknown</altinn:signatureDataType>", "")]
    [InlineData("<altinn:signatureDataType></altinn:signatureDataType>", "")]
    [InlineData(
        "<altinn:signatureDataType>signatures</altinn:signatureDataType><altinn:runDefaultValidator>yes</altinn:runDefaultValidator>",
        ""
    )]
    [InlineData("<altinn:signatureDataType>signatures</altinn:signatureDataType>", """ "minCount": "1" """)]
    public void A_Configuration_The_App_Fails_On_Is_Left_Alone(string config, string dataType)
    {
        var process = Process(
            Task("Task_Sign", "signing", $"<altinn:signatureConfig>{config}</altinn:signatureConfig>")
        );

        Assert.Empty(Collect(process, Metadata(DataType("signatures", AppOwned, dataType))));
    }

    [Theory]
    [InlineData("", "", "to true, and the data type's minCount to the fewest signatures the task needs, 1 or more.")]
    [InlineData(SigneeProvider, "", "to true, and the data type's minCount to the fewest signatures the task needs")]
    [InlineData(RunDefaultValidator + SigneeProvider, "", "Set the data type's minCount to the fewest signatures")]
    [InlineData("", """ "minCount": 1 """, "Set <altinn:signatureConfig><altinn:runDefaultValidator> to true.")]
    public void The_Fix_Is_What_The_Task_Lacks(string config, string dataType, string expectedFix)
    {
        var process = Process(SigningTask("Task_Sign", config));

        var diagnostic = Assert.Single(Collect(process, Metadata(DataType("signatures", AppOwned, dataType))));

        Assert.Contains(expectedFix, diagnostic.GetMessage());
        Assert.EndsWith(
            "Add ALTINNAPP1031 to <NoWarn> in the project file only if a validator of the app's own requires "
                + "the signatures of every signing task.",
            diagnostic.GetMessage()
        );
    }

    [Fact]
    public void Only_Signing_Tasks_Are_Checked()
    {
        var config =
            "<altinn:signatureConfig><altinn:signatureDataType>signatures</altinn:signatureDataType></altinn:signatureConfig>";
        var metadata = Metadata(DataType("signatures"));

        Assert.Empty(Collect(Process(Task("Task_Other", "myTask", config)), metadata));
        Assert.Equal(
            [RequiresNoSignature, NotAppOwned],
            Collect(Process(Task("Task_Sign", "signing", config)), metadata).Select(d => d.Id)
        );
    }

    [Fact]
    public void Only_The_Tasks_The_App_Runs_Are_Checked()
    {
        var metadata = Metadata(DataType("signatures"));
        var task = SigningTask("Task_Sign", "");
        var inSubProcess = Process("<bpmn:subProcess id=\"SubProcess_1\">\n" + task + "</bpmn:subProcess>\n");
        var inSecondProcess = Process("")
            .Replace(
                "</bpmn:definitions>",
                "<bpmn:process id=\"Process_2\">\n" + task + "</bpmn:process>\n</bpmn:definitions>"
            );
        var serviceTask = Process(task.Replace("bpmn:task", "bpmn:serviceTask"));

        Assert.Empty(Collect(inSubProcess, metadata));
        Assert.Empty(Collect(inSecondProcess, metadata));
        Assert.Equal([RequiresNoSignature, NotAppOwned], Collect(serviceTask, metadata).Select(d => d.Id));
    }

    [Fact]
    public void Files_That_Cannot_Be_Read_Report_Nothing()
    {
        var process = Process(SigningTask("Task_Sign", ""));
        var metadata = Metadata(DataType("signatures"));

        Assert.Empty(Collect("<not-xml", metadata));
        Assert.Empty(Collect(process, "{ not json"));
        Assert.Empty(Collect(process, """{ "id": "ttd/app" }"""));
    }

    [Fact]
    public void An_Element_That_Holds_Only_Whitespace_Is_Read_As_Empty()
    {
        var process = Process(
            SigningTask("Task_Sign", RunDefaultValidator + "<altinn:signeeProviderId>\n  </altinn:signeeProviderId>")
        );

        var diagnostic = Assert.Single(Collect(process, Metadata(DataType("signatures", AppOwned))));

        Assert.DoesNotContain("signee provider", diagnostic.GetMessage());
    }

    [Fact]
    public void Only_The_Files_In_The_Config_Folder_Are_Read()
    {
        var process = Process(SigningTask("Task_Sign", ""));
        var diagnostics = new List<Diagnostic>();

        SigningTaskUtils.CollectDiagnostics(
            ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText(ProcessPath, process),
                new InMemoryAdditionalText(MetadataPath, Metadata(DataType("signatures", AppOwned))),
                new InMemoryAdditionalText(AppRoot + "old-config/applicationmetadata.json", "{}"),
                new InMemoryAdditionalText(AppRoot + "old-config/process/process.bpmn", "<old />")
            ),
            CancellationToken.None,
            diagnostics
        );

        Assert.Single(diagnostics);
    }

    [Fact]
    public void A_File_Cut_Short_Anywhere_Reports_Nothing()
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator + SigneeProvider));
        var metadata = Metadata(
            DataType("signatures", AppOwned, """ "minCount": 1, "taskId": "Task_\"SignA" """),
            DataType("signeeStates", AppOwned)
        );
        Assert.Empty(Collect(process, metadata));

        for (var length = 0; length < metadata.Length; length++)
        {
            Assert.Empty(Collect(process, metadata.Substring(0, length)));
        }

        for (var length = 0; length < process.Length; length++)
        {
            Assert.Empty(Collect(process.Substring(0, length), metadata));
        }
    }

    private static List<Diagnostic> Collect(string process, string metadata)
    {
        var diagnostics = new List<Diagnostic>();
        SigningTaskUtils.CollectDiagnostics(
            ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText(ProcessPath, process),
                new InMemoryAdditionalText(MetadataPath, metadata)
            ),
            CancellationToken.None,
            diagnostics
        );
        return diagnostics;
    }

    /// <summary>The text a diagnostic in process.bpmn points at.</summary>
    private static string Text(string process, Diagnostic diagnostic) =>
        process.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length);

    /// <param name="properties">The data type's other properties; blank ones are left out.</param>
    private static string DataType(string id, params string[] properties) =>
        "{ "
        + string.Join(", ", new[] { $"\"id\": \"{id}\"" }.Concat(properties.Where(p => !string.IsNullOrWhiteSpace(p))))
        + " }";

    private static string Metadata(params string[] dataTypes) =>
        $$"""
            {
              "id": "ttd/app",
              "org": "ttd",
              "dataTypes": [
                {{string.Join(",\n    ", dataTypes)}}
              ]
            }
            """;

    /// <summary>A signing task that keeps its signatures in the data type <c>signatures</c>.</summary>
    private static string SigningTask(string id, string config) =>
        Task(
            id,
            "signing",
            $"<altinn:signatureConfig><altinn:signatureDataType>signatures</altinn:signatureDataType>{config}</altinn:signatureConfig>"
        );

    private static string Task(string id, string taskType, string config) =>
        $"""
                <bpmn:task id="{id}">
                  <bpmn:extensionElements>
                    <altinn:taskExtension>
                      <altinn:taskType>{taskType}</altinn:taskType>
                      {config}
                    </altinn:taskExtension>
                  </bpmn:extensionElements>
                </bpmn:task>

            """;

    private static string Process(string task) =>
        $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <bpmn:definitions xmlns:bpmn="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:altinn="http://altinn.no/process" id="Definitions_1">
              <bpmn:process id="Altinn_Process_Definition" isExecutable="true">
                <bpmn:startEvent id="StartEvent_1" />
            {task}    <bpmn:endEvent id="EndEvent_1" />
              </bpmn:process>
            </bpmn:definitions>
            """;
}
