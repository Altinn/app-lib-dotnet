using System.Reflection;
using Altinn.App.Api.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace Altinn.App.Api.Tests.OpenApi;

public class ProducesResponseTypeUniquenessTests
{
    // ApiExplorer on .NET 10 and earlier keeps only the last [ProducesResponseType] per status code,
    // so duplicates go unnoticed. From .NET 11 it keeps all of them, and Swashbuckle, which keys
    // responses by status code, throws and swagger.json returns 500 in every app.
    // This checks the attributes directly, so it fails on every target framework.
    [Fact]
    public void Actions_DeclareEachStatusCodeOnce()
    {
        var duplicates = typeof(ActionsController)
            .Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(controller =>
                controller
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .SelectMany(action =>
                        controller
                            .GetCustomAttributes<ProducesResponseTypeAttribute>()
                            .Concat(action.GetCustomAttributes<ProducesResponseTypeAttribute>())
                            .GroupBy(attribute => attribute.StatusCode)
                            .Where(group => group.Count() > 1)
                            .Select(group => $"{controller.Name}.{action.Name}: {group.Key}")
                    )
            )
            .ToList();

        Assert.Empty(duplicates);
    }
}
