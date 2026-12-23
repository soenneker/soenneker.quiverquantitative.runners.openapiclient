using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.QuiverQuantitative.Runners.OpenApiClient.Utils;
using Soenneker.Utils.Yaml.Registrars;

namespace Soenneker.QuiverQuantitative.Runners.OpenApiClient.Tests;

public sealed class QuiverQuantitativeOpenApiClientRunnerTests
{
    private const string Document = """
        openapi: 3.0.3
        servers:
          - url: https://api.quiverquant.com
        paths:
          /items:
            get:
              parameters:
                - name: start
                  in: query
                  description: YYYYMMDD
                  schema: {type: string, format: date}
              responses:
                '200':
                  content:
                    application/json:
                      schema: {type: array, items: {type: string}}
        components:
          schemas:
            Amount: {type: string, default: 0}
        """;

    [Test]
    public async Task AcceptsYamlAndJsonAndRejectsBreakingChanges()
    {
        await using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddYamlUtilAsSingleton().AddSingleton<ReferenceSource>().BuildServiceProvider();
        var source = services.GetRequiredService<ReferenceSource>();
        JsonObject baseline = source.Parse(Document);
        ContractGuard.Validate(baseline, null);
        await Assert.That(baseline["components"]!["schemas"]!["Amount"]!.AsObject().ContainsKey("default")).IsFalse();
        await Assert.That(baseline["paths"]!["/items"]!["get"]!["parameters"]![0]!["schema"]!["pattern"]!.ToString()).IsEqualTo("^[0-9]{8}$");

        JsonObject updated = source.Parse(baseline.ToJsonString());
        JsonObject paths = updated["paths"]!.AsObject();
        paths["/new"] = paths["/items"]!.DeepClone();
        ContractGuard.Validate(updated, baseline);
        paths["/items"]!["get"]!["parameters"]![0]!["required"] = true;
        await Assert.That(() => ContractGuard.Validate(updated, baseline)).Throws<InvalidDataException>();
        paths.Remove("/items");
        await Assert.That(() => ContractGuard.Validate(updated, baseline)).Throws<InvalidDataException>();
    }
}
