// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.Identity.Web.Sidecar.Configuration;

/// <summary>
/// Top-level configuration for the sidecar host. Bound from the
/// <c>Sidecar</c> configuration section.
/// </summary>
public class SidecarOptions
{
    /// <summary>
    /// Gets or sets the maximum serialized token-cache size in bytes. Defaults to 64 MiB.
    /// Must be greater than zero.
    /// </summary>
    public long TokenCacheSizeLimitBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>
    /// Gets or sets the process-wide token-acquisition request limit per second.
    /// Defaults to 1000. Must be greater than zero.
    /// </summary>
    public int TokenAcquisitionPermitLimit { get; set; } = 1000;

    /// <summary>
    /// Per-route gating for caller-supplied <c>optionsOverride.*</c> query
    /// parameters. When the corresponding flag is <c>false</c>, any
    /// <c>optionsOverride.*</c> parameters supplied by the caller are
    /// ignored on that route and a warning is logged.
    /// </summary>
    public AllowOverridesOptions AllowOverrides { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the sidecar's outbound
    /// <see cref="System.Net.Http.HttpClient"/> follows HTTP redirect (3xx) responses
    /// from downstream APIs. Defaults to <c>false</c>.
    /// </summary>
    public bool AllowOutboundRedirects { get; set; }

    /// <summary>
    /// Gets or sets the tunable inbound SHR PoP validation flags, bound from the
    /// <c>Sidecar:PopValidation</c> subsection. When the subsection is absent every flag keeps its
    /// secure default, so PoP validation runs with method/URI/path/timestamp binding on.
    /// </summary>
    public PopValidationOptions PopValidation { get; set; } = new();
}

/// <summary>
/// Per-route flags controlling whether the sidecar will honour
/// <c>optionsOverride.*</c> query parameters.
/// </summary>
public class AllowOverridesOptions
{
    /// <summary>
    /// Allow overrides on <c>GET /AuthorizationHeader/{apiName}</c>.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool GetAuthorizationHeader { get; set; } = true;

    /// <summary>
    /// Allow overrides on <c>GET /AuthorizationHeaderUnauthenticated/{apiName}</c>.
    /// Defaults to <c>false</c>.
    /// </summary>
    public bool GetAuthorizationHeaderUnauthenticated { get; set; }

    /// <summary>
    /// Allow overrides on <c>POST /DownstreamApi/{apiName}</c>.
    /// Defaults to <c>true</c>.
    /// </summary>
    public bool CallDownstreamApi { get; set; } = true;

    /// <summary>
    /// Allow overrides on <c>POST /DownstreamApiUnauthenticated/{apiName}</c>.
    /// Defaults to <c>false</c>.
    /// </summary>
    public bool CallDownstreamApiUnauthenticated { get; set; }
}
