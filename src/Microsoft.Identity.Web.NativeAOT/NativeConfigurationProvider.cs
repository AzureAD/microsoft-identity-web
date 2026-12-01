// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Identity.Web.NativeAOT;

internal static class NativeConfigurationProvider
{
    internal static IConfigurationRoot Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json,
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Configuration must be a JSON object.");
        }

        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Flatten(document.RootElement, string.Empty, values);
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static void Flatten(JsonElement element, string path, Dictionary<string, string?> values)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            JsonProperty[] properties = element.EnumerateObject()
                .GroupBy(property => property.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.Last()).ToArray();
            if (properties.Length == 0 && path.Length != 0)
            {
                values[path] = "{}";
            }

            foreach (JsonProperty property in properties)
            {
                Flatten(property.Value, path.Length == 0 ? property.Name : ConfigurationPath.Combine(path, property.Name), values);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement entry in element.EnumerateArray())
            {
                Flatten(entry, ConfigurationPath.Combine(path, index.ToString(CultureInfo.InvariantCulture)), values);
                index++;
            }
        }
        else
        {
            values[path] = element.ToString();
        }
    }
}
