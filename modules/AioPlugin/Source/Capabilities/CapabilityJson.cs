using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AioMcp.Plugins.CodeIntelligence.Capabilities
{
    /// <summary>Small JSON argument readers shared by code intelligence capabilities.</summary>
    internal static class CapabilityJson
    {
        internal static string GetRequiredString(JsonElement arguments, string name)
        {
            var value = GetOptionalString(arguments, name);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"Argument '{name}' is required and must be a non-empty string.");
            }

            return value;
        }

        internal static string? GetOptionalString(JsonElement arguments, string name)
        {
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        internal static int? GetOptionalInt(JsonElement arguments, string name)
        {
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
            {
                throw new ArgumentException($"Argument '{name}' must be a 32-bit integer.");
            }

            return result;
        }

        internal static bool GetOptionalBool(JsonElement arguments, string name, bool defaultValue)
        {
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return defaultValue;
            }

            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new ArgumentException($"Argument '{name}' must be a boolean.");
            }

            return value.GetBoolean();
        }

        internal static List<string> GetOptionalStringList(JsonElement arguments, params string[] names)
        {
            var result = new List<string>();
            foreach (var name in names)
            {
                if (!arguments.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.String)
                {
                    var item = value.GetString();
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        result.Add(item);
                    }
                }
                else if (value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var element in value.EnumerateArray())
                    {
                        if (element.ValueKind == JsonValueKind.String)
                        {
                            var item = element.GetString();
                            if (!string.IsNullOrWhiteSpace(item))
                            {
                                result.Add(item);
                            }
                        }
                    }
                }
                else
                {
                    throw new ArgumentException($"Argument '{name}' must be a string or an array of strings.");
                }
            }

            return result;
        }
    }
}
