using System.Collections.Immutable;
using System.Globalization;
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
    // The default validator fails without the data type, so no instance leaves the task.
    [InlineData("<altinn:signatureDataType>unknown</altinn:signatureDataType>" + RunDefaultValidator, "")]
    [InlineData("<altinn:signatureDataType></altinn:signatureDataType>" + RunDefaultValidator, "")]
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
    [InlineData("")]
    [InlineData("<altinn:runDefaultValidator>false</altinn:runDefaultValidator>")]
    public void A_Signature_Data_Type_That_Does_Not_Exist_Requires_No_Signature(string config)
    {
        var process = Process(
            Task(
                "Task_Sign",
                "signing",
                $"<altinn:signatureConfig><altinn:signatureDataType>signaturs</altinn:signatureDataType>{config}</altinn:signatureConfig>"
            )
        );

        var diagnostic = Assert.Single(
            Collect(process, Metadata(DataType("signatures", AppOwned, """ "minCount": 1 """)))
        );

        Assert.Equal(RequiresNoSignature, diagnostic.Id);
        Assert.Equal("<altinn:signatureDataType", Text(process, diagnostic));
        Assert.Contains(
            "<altinn:signatureConfig><altinn:signatureDataType> names 'signaturs', which is not the id of a data "
                + "type in config/applicationmetadata.json, and <altinn:signatureConfig><altinn:runDefaultValidator> "
                + "is not true. An instance can then leave the task unsigned. Set "
                + "<altinn:signatureConfig><altinn:signatureDataType> to the id of the data type the task keeps its "
                + "signatures in. Add ALTINNAPP1031",
            diagnostic.GetMessage()
        );
    }

    [Theory]
    [InlineData("<altinn:signatureDataType></altinn:signatureDataType>")]
    [InlineData("<altinn:signatureDataType/>")]
    [InlineData("<altinn:signatureDataType>\n  </altinn:signatureDataType>")]
    public void An_Empty_Signature_Data_Type_Requires_No_Signature(string config)
    {
        var process = Process(
            Task("Task_Sign", "signing", $"<altinn:signatureConfig>{config}</altinn:signatureConfig>")
        );

        var diagnostic = Assert.Single(Collect(process, Metadata(DataType("signatures", AppOwned))));

        Assert.Equal(RequiresNoSignature, diagnostic.Id);
        Assert.Contains(
            "<altinn:signatureConfig><altinn:signatureDataType> is empty, so it is not the id of a data type in "
                + "config/applicationmetadata.json, and <altinn:signatureConfig><altinn:runDefaultValidator> is not "
                + "true. An instance",
            diagnostic.GetMessage()
        );
    }

    [Theory]
    [InlineData(""" "minCount": 1, "MinCount": 0 """, AppOwned, RequiresNoSignature)]
    [InlineData(""" "minCount": 0, "MINCOUNT": 1 """, AppOwned, null)]
    [InlineData(
        """ "minCount": 1 """,
        """ "allowedContributors": ["app:owned"], "AllowedContributors": [] """,
        NotAppOwned
    )]
    [InlineData(""" "minCount": 1 """, """ "AllowedContributors": [], "allowedContributors": ["app:owned"] """, null)]
    public void Of_Two_Properties_With_The_Same_Name_The_Last_Is_Read(
        string minCount,
        string contributors,
        string? expected
    )
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator));

        var diagnostics = Collect(process, Metadata(DataType("signatures", contributors, minCount)));

        string[] expectedIds = expected is null ? [] : [expected];
        Assert.Equal(expectedIds, diagnostics.Select(d => d.Id));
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
    public void A_Process_File_With_A_Document_Type_Is_Read_Without_It()
    {
        var process = Process(SigningTask("Task_Sign", ""))
            .Replace(
                "<bpmn:definitions",
                """<!DOCTYPE definitions SYSTEM "http://localhost:1/none.dtd">""" + "\n<bpmn:definitions"
            );

        Assert.Single(Collect(process, Metadata(DataType("signatures", AppOwned))));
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

    [Theory]
    [InlineData(AppRoot)]
    [InlineData(@"\repo\App")]
    [InlineData(null)]
    public void Only_The_Files_In_The_Config_Folder_Are_Read(string? projectDirectory)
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
            projectDirectory,
            CancellationToken.None,
            diagnostics
        );

        Assert.Single(diagnostics);
    }

    [Theory]
    [InlineData(AppRoot)]
    // The compiler can spell the project directory another way than the build does, such as through a link.
    [InlineData("/private" + AppRoot)]
    [InlineData(null)]
    public void Copies_Further_Down_In_The_Config_Folder_Are_Not_The_Apps_Files(string? projectDirectory)
    {
        var process = Process(SigningTask("Task_Sign", ""));
        var diagnostics = new List<Diagnostic>();

        SigningTaskUtils.CollectDiagnostics(
            ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText(AppRoot + "config/backup/config/applicationmetadata.json", "{}"),
                new InMemoryAdditionalText(AppRoot + "config/backup/config/process/process.bpmn", "<old />"),
                new InMemoryAdditionalText(ProcessPath, process),
                new InMemoryAdditionalText(MetadataPath, Metadata(DataType("signatures", AppOwned))),
                new InMemoryAdditionalText(MetadataPath, Metadata(DataType("signatures", AppOwned)))
            ),
            projectDirectory,
            CancellationToken.None,
            diagnostics
        );

        Assert.Equal(ProcessPath, Assert.Single(diagnostics).Location.GetLineSpan().Path);
    }

    [Fact]
    public void Files_Of_Two_Config_Folders_Report_Nothing_When_The_Project_Directory_Is_Not_Known()
    {
        var process = Process(SigningTask("Task_Sign", ""));
        var metadata = Metadata(DataType("signatures", AppOwned));
        var diagnostics = new List<Diagnostic>();

        SigningTaskUtils.CollectDiagnostics(
            ImmutableArray.Create<AdditionalText>(
                new InMemoryAdditionalText(ProcessPath, process),
                new InMemoryAdditionalText(MetadataPath, metadata),
                new InMemoryAdditionalText("/repo/Other/config/process/process.bpmn", process),
                new InMemoryAdditionalText("/repo/Other/config/applicationmetadata.json", metadata)
            ),
            null,
            CancellationToken.None,
            diagnostics
        );

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void A_File_Cut_Short_Anywhere_Reports_Nothing()
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator + SigneeProvider));
        var metadata = Metadata(
            DataType("signatures", AppOwned, """ "minCount": 1, "taskId": "Task_\"Sign\u0041" """),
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

    [Fact]
    public void A_Fractional_MinCount_Is_Read_The_Same_In_Every_Culture()
    {
        var process = Process(SigningTask("Task_Sign", RunDefaultValidator));
        var metadata = Metadata(
            DataType("signatures", """ "minCount": 1 """),
            DataType("other", """ "minCount": 1.5 """)
        );
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("nb-NO");

            Assert.Equal(NotAppOwned, Assert.Single(Collect(process, metadata)).Id);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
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
            AppRoot,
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
