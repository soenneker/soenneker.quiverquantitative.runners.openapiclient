using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Soenneker.QuiverQuantitative.Runners.OpenApiClient.Utils;

internal static partial class GeneratedRoutes
{
    [GeneratedRegex("base\\(requestAdapter, \"\\{\\+baseurl\\}([^\"]+)\"")]
    private static partial Regex Constructor();

    [GeneratedRegex(@"\{[^{}]+\}")]
    private static partial Regex PathVariable();

    [GeneratedRegex(@"[a-zA-Z_][a-zA-Z0-9_]*")]
    private static partial Regex QueryName();

    private static string Shape(string path) => PathVariable().Replace(path, "{}");

    internal static void Verify(string directory, JsonObject paths)
    {
        var missing = paths.ToDictionary(entry => Shape(entry.Key), entry => entry.Value!["get"]!, StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(directory, "*RequestBuilder.cs", SearchOption.AllDirectories))
        {
            string code = File.ReadAllText(file);
            if (!code.Contains("new RequestInformation(Method.GET,", StringComparison.Ordinal))
                continue;

            string template = Constructor().Match(code).Groups[1].Value;
            string path = template.Split("{?", 2)[0].Split('?', 2)[0];
            if (!missing.Remove(Shape(path), out JsonNode? operation))
                throw new InvalidDataException($"Unexpected generated route in {Path.GetFileName(file)}.");

            if (operation["parameters"] is not JsonArray parameters)
                continue;
            var names = QueryName().Matches(Uri.UnescapeDataString(template[path.Length..])).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
            foreach (JsonNode? parameter in parameters)
            {
                string name = parameter!["name"]!.GetValue<string>();
                if (parameter["in"]!.GetValue<string>() == "query" && !names.Contains(name))
                    throw new InvalidDataException($"Generated GET {path} is missing {name}.");
            }
        }
        if (missing.Count != 0)
            throw new InvalidDataException($"Missing routes: {string.Join(", ", missing.Keys)}");
    }
}
