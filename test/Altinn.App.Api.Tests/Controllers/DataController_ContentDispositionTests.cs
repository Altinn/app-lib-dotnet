using System.Net;
using Altinn.App.Api.Tests.Data;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit.Abstractions;

namespace Altinn.App.Api.Tests.Controllers;

public class DataController_ContentDispositionTests : ApiTestBase, IClassFixture<WebApplicationFactory<Program>>
{
    private const string Org = "tdd";
    private const string App = "contributer-restriction";
    private const int InstanceOwnerPartyId = 500600;

    // The test instance has its own folder so that tests in other classes, which prepare and delete their
    // instances in parallel, do not interfere.
    private static readonly Guid _instanceGuid = new("4e8d2b7a-0c15-4d39-a6f3-9b1e5c7d2a68");
    private const string HtmlWithoutFilename = "1b7c9e20-3d4f-4a61-8c52-7e0f9a1d3b84";
    private const string HtmlWithFilename = "2c8d0f31-4e50-4b72-9d63-8f1a0b2e4c95";
    private const string FormData = "3d9e1042-5f61-4c83-ae74-9a2b1c3f5da6";

    public DataController_ContentDispositionTests(
        WebApplicationFactory<Program> factory,
        ITestOutputHelper outputHelper
    )
        : base(factory, outputHelper) { }

    [Fact]
    public async Task GetBinaryData_WithoutFilename_SendsContentDispositionAttachment()
    {
        using HttpResponseMessage response = await Get(HtmlWithoutFilename);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        response.Content.Headers.ContentDisposition.Should().NotBeNull();
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        response.Content.Headers.ContentDisposition.FileName.Should().BeNull();
    }

    [Fact]
    public async Task GetBinaryData_WithFilename_SendsContentDispositionAttachmentWithFilename()
    {
        using HttpResponseMessage response = await Get(HtmlWithFilename);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        response.Content.Headers.ContentDisposition.Should().NotBeNull();
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        response.Content.Headers.ContentDisposition.FileName.Should().Be("page.html");
    }

    [Fact]
    public async Task GetFormData_HasNoContentDisposition()
    {
        using HttpResponseMessage response = await Get(FormData);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        response.Content.Headers.ContentDisposition.Should().BeNull();
    }

    private async Task<HttpResponseMessage> Get(string dataElementId)
    {
        TestData.PrepareInstance(Org, App, InstanceOwnerPartyId, _instanceGuid);
        HttpClient client = GetRootedUserClient(Org, App, 1337, InstanceOwnerPartyId);

        return await client.GetAsync(
            $"/{Org}/{App}/instances/{InstanceOwnerPartyId}/{_instanceGuid}/data/{dataElementId}"
        );
    }
}
