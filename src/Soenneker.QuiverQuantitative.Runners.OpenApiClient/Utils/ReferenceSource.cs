using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Soenneker.Utils.Yaml.Abstract;

namespace Soenneker.QuiverQuantitative.Runners.OpenApiClient.Utils;

internal sealed class ReferenceSource(ILogger<ReferenceSource> logger, IConfiguration configuration, IYamlUtil yaml)
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        DefaultRequestHeaders =
        {
            { "User-Agent", "Soenneker.QuiverQuantitative/1.0 (+https://github.com/soenneker/soenneker.quiverquantitative.runners.openapiclient)" },
            { "Accept", "application/json, application/yaml, text/yaml, */*" }
        },
        Timeout = TimeSpan.FromSeconds(30),
        MaxResponseContentBufferSize = 5 * 1024 * 1024
    };

    internal async Task<JsonObject> Load(CancellationToken token)
    {
        var endpoint = new Uri(configuration["QuiverQuantitative:ClientGenerationUrl"] ?? "https://api.quiverquant.com/docs/openapi.json");
        return Parse(await Get(endpoint, token));
    }

    internal JsonObject Parse(string text)
    {
        // The official .json URL currently serves YAML.
        string input = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        string? json = input.StartsWith('{') ? input : yaml.YamlToJson(input);
        if (string.IsNullOrEmpty(json) || JsonNode.Parse(json) is not JsonObject spec)
            throw new InvalidDataException("Expected an OpenAPI object.");
        return spec;
    }

    private async Task<string> Get(Uri uri, CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            TimeSpan delay = TimeSpan.FromSeconds(Math.Pow(2, attempt) + Random.Shared.NextDouble());
            try
            {
                using HttpResponseMessage response = await Client.GetAsync(uri, token);
                if (response.Headers.RetryAfter is { } retry)
                    delay = retry.Delta ?? retry.Date - DateTimeOffset.UtcNow ?? delay;
                response.EnsureSuccessStatusCode();
                string text = await response.Content.ReadAsStringAsync(token);
                if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith('<'))
                    throw new InvalidDataException($"Incomplete documentation at {uri}.");
                return text;
            }
            catch (Exception e) when (attempt < 4 && !token.IsCancellationRequested && e is
                (HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError }
                or TaskCanceledException or InvalidDataException))
            {
                if (delay > TimeSpan.FromMinutes(2))
                    throw;
                logger.LogWarning(e, "Retrying {Page} after attempt {Attempt}", uri, attempt);
                await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1), token);
            }
        }
    }
}



