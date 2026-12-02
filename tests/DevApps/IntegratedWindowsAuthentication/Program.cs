// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("""
        Manual IdWeb Integrated Windows Authentication test (Microsoft Entra public cloud).
        Set AzureAd__TenantId and AzureAd__ClientId before running.
        Optional: Iwa__Username (current user's UPN hint), Iwa__ExpectedObjectId (Graph user ID).
        Requires Windows, a federated AD-backed user, a public-client-enabled app,
        pre-consented Graph User.Read permission, and access to the federation service.
        The app performs IWA, then calls Graph /me. No tokens are printed.
        See README.md for setup, expected failures, and exit codes.
        """);
    return 0;
}

if (args.Length != 0)
{
    Console.Error.WriteLine("Unknown arguments. Use --help for usage.");
    return 2;
}

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This manual test app requires Windows.");
    return 2;
}

TokenAcquirerFactory factory = TokenAcquirerFactory.GetDefaultInstance();
string? tenantId = factory.Configuration["AzureAd:TenantId"];
string? clientId = factory.Configuration["AzureAd:ClientId"];
string? username = factory.Configuration["Iwa:Username"];
string? expectedObjectId = factory.Configuration["Iwa:ExpectedObjectId"];

if (string.IsNullOrWhiteSpace(tenantId) || !Guid.TryParse(clientId, out _))
{
    Console.Error.WriteLine("Set AzureAd__TenantId and a valid AzureAd__ClientId. Use --help for usage.");
    return 2;
}

if (string.Equals(tenantId, "common", StringComparison.OrdinalIgnoreCase)
    || string.Equals(tenantId, "consumers", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Use a tenant ID, verified tenant domain, or organizations; not common or consumers.");
    return 2;
}

if (expectedObjectId is not null && !Guid.TryParse(expectedObjectId, out _))
{
    Console.Error.WriteLine("Iwa__ExpectedObjectId must be a user object ID (GUID), or unset.");
    return 2;
}

factory.Services.Configure<MicrosoftIdentityApplicationOptions>(options =>
{
    options.Instance = "https://login.microsoftonline.com/";
});
factory.Build();
ITokenAcquirer tokenAcquirer = factory.GetTokenAcquirer();
Guid correlationId = Guid.NewGuid();
AcquireTokenOptions acquisitionOptions = new AcquireTokenOptions
{
    CorrelationId = correlationId,
}.WithIntegratedWindowsAuthentication(username);

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
Console.WriteLine($"Performing IWA. Correlation ID: {correlationId}");

try
{
    AcquireTokenResult result = await tokenAcquirer.GetTokenForUserAsync(
        new[] { "https://graph.microsoft.com/User.Read" },
        acquisitionOptions,
        cancellationToken: timeout.Token);
    Console.WriteLine($"Token acquired; expires {result.ExpiresOn.ToString("O", CultureInfo.InvariantCulture)}.");

    using var httpClient = new HttpClient();
    using var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me?$select=id");
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
    using HttpResponseMessage response = await httpClient.SendAsync(request, timeout.Token);
    response.EnsureSuccessStatusCode();
    using Stream content = await response.Content.ReadAsStreamAsync(timeout.Token);
    using JsonDocument user = await JsonDocument.ParseAsync(content, cancellationToken: timeout.Token);
    if (!user.RootElement.TryGetProperty("id", out JsonElement id)
        || id.ValueKind != JsonValueKind.String
        || !Guid.TryParse(id.GetString(), out Guid actualObjectId))
    {
        Console.Error.WriteLine("Graph /me did not return a valid user object ID.");
        return 4;
    }

    if (expectedObjectId is not null && actualObjectId != Guid.Parse(expectedObjectId))
    {
        Console.Error.WriteLine("Graph /me returned a different user than Iwa__ExpectedObjectId.");
        return 4;
    }

    Console.WriteLine($"Graph /me succeeded for user object ID: {actualObjectId}");
    return 0;
}
catch (MicrosoftIdentityWebChallengeUserException)
{
    Console.Error.WriteLine("IWA requires user interaction. Check delegated consent and MFA/Conditional Access requirements. No interactive fallback was attempted.");
    return 3;
}
catch (MsalException exception)
{
    Console.Error.WriteLine($"MSAL authentication failed: {exception.ErrorCode}. Correlation ID: {exception.CorrelationId}");
    return 3;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("The authentication or Graph request was canceled or timed out.");
    return 3;
}
catch (HttpRequestException exception)
{
    Console.Error.WriteLine($"An HTTP request failed. Status: {exception.StatusCode}. Correlation ID: {correlationId}");
    return 4;
}
catch (JsonException)
{
    Console.Error.WriteLine("Graph /me returned invalid JSON.");
    return 4;
}
