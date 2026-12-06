// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeDownstreamApiRequest
{
    private readonly NativeAuthorizationHeaderRequest _acquisition;
    private readonly string? _body;
    private readonly string? _contentType;
    private readonly string? _accept;
    private readonly string? _relativePath;

    private NativeDownstreamApiRequest(NativeAuthorizationHeaderRequest acquisition, string? body, string? contentType, string? accept, string? relativePath)
    {
        _acquisition = acquisition;
        _body = body;
        _contentType = contentType;
        _accept = accept;
        _relativePath = relativePath;
    }

    internal Guid CorrelationId => _acquisition.CorrelationId;

    internal static unsafe NativeDownstreamApiRequest Read(
        NativeValidationResult* context, NativeDownstreamApiInput* input, byte* downstreamApiName, out Guid correlationId)
    {
        correlationId = Guid.NewGuid();
        if (input is null)
        {
            throw new ArgumentException("A downstream input is required.");
        }

        NativeDownstreamAuthorizationHeaderInput headerInput = default;
        headerInput.CorrelationId = input->CorrelationId;
        headerInput.Overrides = input->Overrides;
        NativeAuthorizationHeaderRequest acquisition = NativeAuthorizationHeaderRequest.Read(context, &headerInput, downstreamApiName, out correlationId);
        if (acquisition.DownstreamApiName is null)
        {
            throw new ArgumentException("A configured downstream service name is required.");
        }

        return new NativeDownstreamApiRequest(acquisition,
            NativeMarshalling.ReadText(input->InputBody),
            NativeMarshalling.ReadText(input->ContentType),
            NativeMarshalling.ReadText(input->AcceptHeader),
            NativeMarshalling.ReadText(input->Overrides.RelativePath));
    }

    internal async Task<IntPtr> CallAsync(NativeEnvironment environment)
    {
        var acquisitionContext = _acquisition.CreateAcquisitionContext(environment, allowAnonymous: true);
        if (acquisitionContext.TokenOptions.LongRunningWebApiSessionKey == AcquireTokenOptions.LongRunningWebApiSessionKeyAuto)
        {
            throw new ArgumentException("Allocate the OBO session using a header acquisition first; HTTP results cannot return a generated session key.");
        }

        DownstreamApiOptions options = acquisitionContext.DownstreamOptions;
        options.RelativePath = _relativePath ?? options.RelativePath;
        options.AcceptHeader = _accept ?? options.AcceptHeader;
        ValidateDestination(options);
        using HttpContent? content = _body is null ? null : new StringContent(_body, Encoding.UTF8);
        if (content is not null)
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(_contentType ?? options.ContentType ?? "application/json");
            content.Headers.ContentType.CharSet ??= "utf-8";
        }

        using var serviceScope = environment.Services.CreateScope();
        IDownstreamApi api = serviceScope.ServiceProvider.GetRequiredService<IDownstreamApi>();
        string? previous = NativeClientAssertionProvider.Assertion.Value;
        NativeClientAssertionProvider.Assertion.Value = _acquisition.SignedAssertion;
        try
        {
            using HttpResponseMessage response = await api.CallApiAsync(
                _acquisition.DownstreamApiName,
                effective =>
                {
                    effective.Scopes = options.Scopes;
                    effective.RequestAppToken = options.RequestAppToken;
                    effective.AcquireTokenOptions = acquisitionContext.TokenOptions;
                    effective.RelativePath = options.RelativePath;
                    effective.AcceptHeader = options.AcceptHeader;
                },
                acquisitionContext.User,
                content).ConfigureAwait(false);

            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (body.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidDataException("The downstream response contains an embedded NULL and cannot be represented by the zero-terminated text ABI.");
            }

            string? challenge = response.Headers.TryGetValues("WWW-Authenticate", out var values) ? string.Join(", ", values) : null;
            return NativeDownstreamApiOperation.Allocate((int)response.StatusCode, CorrelationId,
                response.IsSuccessStatusCode ? null : body, challenge, body);
        }
        finally
        {
            NativeClientAssertionProvider.Assertion.Value = previous;
        }
    }

    private static void ValidateDestination(DownstreamApiOptions options)
    {
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out Uri? origin)
            || origin.Scheme != Uri.UriSchemeHttps || origin.UserInfo.Length != 0 || origin.Fragment.Length != 0)
        {
            throw new ArgumentException("A downstream service requires an absolute HTTPS BaseUrl without userinfo or fragment.");
        }

        if (!Uri.TryCreate(origin, options.RelativePath ?? string.Empty, out Uri? requested)
            || requested.Scheme != Uri.UriSchemeHttps || requested.UserInfo.Length != 0 || requested.Fragment.Length != 0
            || !string.Equals(origin.IdnHost, requested.IdnHost, StringComparison.OrdinalIgnoreCase)
            || origin.Port != requested.Port
            || !Uri.TryCreate(options.GetApiUrl(), UriKind.Absolute, out Uri? destination)
            || destination.Scheme != Uri.UriSchemeHttps || destination.UserInfo.Length != 0 || destination.Fragment.Length != 0
            || !string.Equals(origin.IdnHost, destination.IdnHost, StringComparison.OrdinalIgnoreCase)
            || origin.Port != destination.Port)
        {
            throw new ArgumentException("The downstream path must remain on the configured HTTPS origin without userinfo or fragment.");
        }
    }
}
