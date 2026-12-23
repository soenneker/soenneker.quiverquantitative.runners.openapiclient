using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Soenneker.QuiverQuantitative.Runners.OpenApiClient.Utils;

internal static class ContractGuard
{
    // Changes that remove or reinterpret a previously shipped contract need review.
    internal static void Validate(JsonObject candidate, JsonObject? previous)
    {
        if (candidate["openapi"]?.GetValue<string>().StartsWith("3.", StringComparison.Ordinal) != true ||
            candidate["paths"] is not JsonObject { Count: > 0 } paths ||
            candidate["components"]?["schemas"] is not JsonObject { Count: > 0 } ||
            candidate["servers"] is not JsonArray { Count: > 0 } servers ||
            servers[0]?["url"]?.GetValue<string>().TrimEnd('/') != "https://api.quiverquant.com")
            throw new InvalidDataException("Incomplete or unexpected Quiver Quantitative OpenAPI document.");

        ValidateReferencesAndNormalizeDefaults(candidate);
        foreach ((string path, JsonNode? item) in paths)
        {
            if (item?["get"] is not JsonObject operation || operation["responses"]?["200"]?["content"]?["application/json"]?["schema"] == null)
                throw new InvalidDataException($"Missing GET response schema for {path}.");
            if (operation["parameters"] is not JsonArray parameters)
                continue;
            foreach (JsonNode? parameter in parameters)
            {
                // The provider marks compact dates as ISO dates. Preserve the documented wire representation.
                if (parameter?["in"]?.GetValue<string>() == "query" && parameter["schema"] is JsonObject schema &&
                    schema["format"]?.GetValue<string>() == "date" &&
                    parameter["description"]?.GetValue<string>().Contains("YYYYMMDD", StringComparison.OrdinalIgnoreCase) == true)
                {
                    schema.Remove("format");
                    schema["pattern"] = "^[0-9]{8}$";
                }
            }
        }

        if (previous != null)
            Preserve(previous, candidate, "#");
    }

    // The upstream schema sometimes uses numeric defaults for strings and quotes booleans.
    private static void ValidateReferencesAndNormalizeDefaults(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj["$ref"] is JsonValue reference && !reference.GetValue<string>().StartsWith("#/", StringComparison.Ordinal))
                throw new InvalidDataException("External references are not allowed during unattended regeneration.");

            if (obj["default"] is JsonValue value && obj["type"] is JsonValue type && type.TryGetValue(out string? kind))
            {
                if (kind == "string" && !value.TryGetValue<string>(out _))
                    obj.Remove("default");
                else if (kind == "boolean" && value.TryGetValue(out string? text) && bool.TryParse(text, out bool flag))
                    obj["default"] = flag;
            }

            foreach (var child in obj)
                ValidateReferencesAndNormalizeDefaults(child.Value);
        }
        else if (node is JsonArray array)
        {
            foreach (JsonNode? child in array)
                ValidateReferencesAndNormalizeDefaults(child);
        }
    }

    private static void Preserve(JsonNode? before, JsonNode? after, string path)
    {
        if (before is JsonObject obj && after is JsonObject current)
        {
            if (obj["in"] is JsonValue && !obj.ContainsKey("required") && current["required"]?.GetValue<bool>() == true)
                throw new InvalidDataException($"New required parameter at {path}.");
            if (obj["responses"] is JsonObject && !obj.ContainsKey("parameters") && current["parameters"] is JsonArray added &&
                added.Any(p => p?["required"]?.GetValue<bool>() == true))
                throw new InvalidDataException($"New required parameter at {path}.");
            foreach ((string key, JsonNode? value) in obj)
            {
                if (path == "#" && key is "info" or "tags" || key.StartsWith("x-", StringComparison.Ordinal) ||
                    key is "description" or "summary" or "example" && value is JsonValue || key == "tags" && value is JsonArray)
                    continue;
                if (!current.ContainsKey(key))
                    throw new InvalidDataException($"Missing contract member {path}/{key}.");
                Preserve(value, current[key], $"{path}/{key}");
            }
            return;
        }

        if (before is JsonArray oldArray && after is JsonArray newArray)
        {
            if (path.EndsWith("/parameters", StringComparison.Ordinal))
            {
                if (newArray.Any(p => p!["required"]?.GetValue<bool>() == true &&
                    !oldArray.Any(q => JsonNode.DeepEquals(q!["name"], p["name"]) && JsonNode.DeepEquals(q["in"], p["in"]))))
                    throw new InvalidDataException($"New required parameter at {path}.");

                foreach (JsonNode? parameter in oldArray)
                {
                    JsonNode? found = newArray.SingleOrDefault(p => JsonNode.DeepEquals(p!["name"], parameter!["name"]) &&
                        JsonNode.DeepEquals(p["in"], parameter["in"]));
                    Preserve(parameter, found, $"{path}/{parameter!["name"]}");
                }
                return;
            }
            if ((path.EndsWith("/enum", StringComparison.Ordinal) || path.EndsWith("/required", StringComparison.Ordinal)) && oldArray.All(x => newArray.Any(y => JsonNode.DeepEquals(x, y))))
                return;
        }

        if (!JsonNode.DeepEquals(before, after))
            throw new InvalidDataException($"Contract changed at {path}. Review before regenerating.");
    }
}





