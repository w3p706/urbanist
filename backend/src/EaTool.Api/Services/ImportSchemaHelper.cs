using System.Text;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using Json.Pointer;
using Json.Schema;

namespace EaTool.Api.Services;

internal static class ImportSchemaHelper
{
    public static JsonSchema LoadSchema(string schemaFileName)
    {
        var candidatePaths = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "schemas", schemaFileName),
            Path.Combine(Directory.GetCurrentDirectory(), "schemas", schemaFileName)
        };

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            candidatePaths.Add(Path.Combine(dir.FullName, "schemas", schemaFileName));
            dir = dir.Parent;
        }

        foreach (var path in candidatePaths.Distinct(StringComparer.Ordinal))
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                return JsonSchema.FromText(text);
            }
        }

        throw new FileNotFoundException(
            $"Could not locate schemas/{schemaFileName} in application base directory or parent directories.");
    }

    public static bool EvaluateSchema(
        JsonSchema schema,
        JsonNode rootNode,
        string schemaFileName,
        out List<ImportErrorDto> errors)
    {
        var evaluation = schema.Evaluate(rootNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });

        if (evaluation.IsValid)
        {
            errors = [];
            return true;
        }

        errors = ExtractSchemaErrors(evaluation, rootNode, schemaFileName);
        return false;
    }

    public static List<ImportErrorDto> ExtractSchemaErrors(
        EvaluationResults evaluation,
        JsonNode rootNode,
        string schemaFileName)
    {
        var result = new List<ImportErrorDto>();
        var seen = new HashSet<(string Path, string Message)>();

        void Collect(EvaluationResults node)
        {
            if (node.Errors is { Count: > 0 })
            {
                var jsonPath = PointerToJsonPath(node.InstanceLocation);
                var entityId = TryFindNearestEntityId(rootNode, node.InstanceLocation);

                foreach (var (keyword, message) in node.Errors)
                {
                    var formattedMessage = string.IsNullOrWhiteSpace(keyword)
                        ? message
                        : $"{keyword}: {message}";

                    if (seen.Add((jsonPath, formattedMessage)))
                    {
                        result.Add(new ImportErrorDto(jsonPath, entityId, formattedMessage));
                    }
                }
            }

            if (node.Details is not null)
            {
                foreach (var child in node.Details)
                {
                    Collect(child);
                }
            }
        }

        Collect(evaluation);

        if (result.Count == 0)
        {
            result.Add(new ImportErrorDto("$", null, $"JSON document does not conform to {schemaFileName}."));
        }

        return result;
    }

    public static List<ImportErrorDto> PrefixErrors(IEnumerable<ImportErrorDto> errors, string prefix)
    {
        return errors.Select(e =>
        {
            var prefixedPath = e.JsonPath == "$"
                ? prefix
                : e.JsonPath.StartsWith("$.", StringComparison.Ordinal)
                    ? $"{prefix}.{e.JsonPath[2..]}"
                    : e.JsonPath.StartsWith("$[", StringComparison.Ordinal)
                        ? $"{prefix}{e.JsonPath[1..]}"
                        : $"{prefix}.{e.JsonPath}";
            return e with { JsonPath = prefixedPath };
        }).ToList();
    }

    public static string PointerToJsonPath(JsonPointer pointer)
    {
        if (pointer.Count == 0)
        {
            return "$";
        }

        var sb = new StringBuilder("$");
        foreach (var text in pointer)
        {
            if (text.Length > 0 && text.All(char.IsDigit))
            {
                sb.Append('[').Append(text).Append(']');
            }
            else
            {
                sb.Append('.').Append(text);
            }
        }

        return sb.ToString();
    }

    public static string? TryFindNearestEntityId(JsonNode rootNode, JsonPointer pointer)
    {
        var pathNodes = new List<JsonNode>(pointer.Count);
        JsonNode? current = rootNode;

        foreach (var segment in pointer)
        {
            if (current is JsonObject obj && obj.TryGetPropertyValue(segment, out var nextObjNode) && nextObjNode is not null)
            {
                current = nextObjNode;
                pathNodes.Add(current);
            }
            else if (current is JsonArray arr && int.TryParse(segment, out var idx) && idx >= 0 && idx < arr.Count && arr[idx] is not null)
            {
                current = arr[idx]!;
                pathNodes.Add(current);
            }
            else
            {
                break;
            }
        }

        for (var i = pathNodes.Count - 1; i >= 0; i--)
        {
            if (pathNodes[i] is JsonObject obj &&
                obj.TryGetPropertyValue("id", out var idNode) &&
                idNode is JsonValue idVal &&
                idVal.TryGetValue<string>(out var idStr))
            {
                return idStr;
            }
        }

        return null;
    }
}
