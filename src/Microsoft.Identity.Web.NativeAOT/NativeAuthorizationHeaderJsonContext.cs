// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Text.Json.Serialization;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web.NativeAOT;

[JsonSourceGenerationOptions(
    WriteIndented = false,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TokenAcquisitionMetadata))]
[JsonSerializable(typeof(TokenAcquisitionFailureDetails))]
internal sealed partial class NativeAuthorizationHeaderJsonContext : JsonSerializerContext
{
}
