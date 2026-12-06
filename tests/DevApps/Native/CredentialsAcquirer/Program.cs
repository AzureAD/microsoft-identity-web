// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.ComponentModel;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CredentialsAcquirer;
using Microsoft.Extensions.Configuration;
using Microsoft.Identity.Client;

Console.OutputEncoding = new UTF8Encoding(false);
if (args.Length == 0 || args is ["--help"])
{
    Console.WriteLine("""
        CredentialsAcquirer --config <appsettings.json> <mode>
          --user-token --frontend-client-id <web app ID> --api-scope <delegated API scope>
            --redirect-uri <registered loopback callback> --certificate-path <passwordless PFX>
          --certificate --certificate-path <passwordless PFX>
          --client-assertion --certificate-path <passwordless PFX> --scope <resource/.default>
        Prints only the requested value to stdout. Capture it; do not log or redirect it to a file.
        """);
    return 0;
}

try
{
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    InputKind? kind = null;
    for (int index = 0; index < args.Length; index++)
    {
        if (args[index] is "--user-token" or "--certificate" or "--client-assertion")
        {
            if (kind is not null) { throw new ArgumentException("Specify exactly one input mode."); }
            kind = args[index] switch
            {
                "--user-token" => InputKind.UserToken,
                "--certificate" => InputKind.Certificate,
                _ => InputKind.ClientAssertion
            };
        }
        else if (args[index] is "--config" or "--frontend-client-id" or "--api-scope" or "--certificate-path" or "--scope" or "--redirect-uri"
            && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            string option = args[index++];
            if (!options.TryAdd(option, args[index]))
            {
                throw new ArgumentException($"Duplicate option: {option}");
            }
        }
        else
        {
            throw new ArgumentException("Unknown option or missing option value. Use --help.");
        }
    }

    if (options.Values.Any(value => value.Contains('\n', StringComparison.Ordinal) || value.Contains('\r', StringComparison.Ordinal)))
    {
        throw new ArgumentException("Option values cannot contain line breaks.");
    }
    if (!options.TryGetValue("--config", out string? configPath) || kind is null)
    {
        throw new ArgumentException("Supply --config and exactly one input mode.");
    }

    IConfigurationRoot configuration = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(configPath)).Build();
    options.TryGetValue("--frontend-client-id", out string? frontendClientId);
    options.TryGetValue("--api-scope", out string? apiScope);
    frontendClientId ??= configuration["CredentialsAcquirer:FrontendClientId"];
    apiScope ??= configuration["CredentialsAcquirer:ApiScope"];
    options.TryGetValue("--redirect-uri", out string? redirectUri);
    redirectUri ??= configuration["CredentialsAcquirer:RedirectUri"];
    if (kind == InputKind.UserToken && (string.IsNullOrWhiteSpace(frontendClientId)
        || string.IsNullOrWhiteSpace(apiScope) || string.IsNullOrWhiteSpace(redirectUri)))
    {
        throw new ArgumentException("Supply --frontend-client-id, --api-scope and --redirect-uri, or configure CredentialsAcquirer.");
    }

    options.TryGetValue("--certificate-path", out string? certificatePath);
    options.TryGetValue("--scope", out string? scope);
    scope ??= configuration["CredentialsAcquirer:Scope"];
    if (kind == InputKind.ClientAssertion && string.IsNullOrWhiteSpace(scope))
    {
        throw new ArgumentException("Supply --scope or configure CredentialsAcquirer:Scope.");
    }
    Console.WriteLine(await CredentialAcquisition.AcquireAsync(configuration, kind.Value,
        frontendClientId, apiScope, certificatePath, scope, redirectUri));
    return 0;
}
catch (MsalException exception)
{
    Console.Error.WriteLine($"Token acquisition failed ({exception.ErrorCode}). Check registrations, certificate, scopes and consent.");
    return 1;
}
catch (AuthenticationException)
{
    Console.Error.WriteLine("Authentication failed. Check the frontend identity, callback and API permission.");
    return 1;
}
catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
    or IOException or UnauthorizedAccessException or CryptographicException or JsonException
    or TimeoutException or OperationCanceledException or Win32Exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
