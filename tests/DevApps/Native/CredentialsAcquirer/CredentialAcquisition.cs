// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using Microsoft.IdentityModel.JsonWebTokens;

namespace CredentialsAcquirer;

internal enum InputKind { UserToken, Certificate, ClientAssertion }

internal static class CredentialAcquisition
{
    internal static async Task<string> AcquireAsync(IConfiguration configuration, InputKind kind,
        string? frontendClientId, string? apiScope, string? certificatePath, string? scope, string? redirectUri)
    {
        var application = configuration.GetSection("AzureAd").Get<MicrosoftIdentityApplicationOptions>()
            ?? throw new ArgumentException("The AzureAd configuration is required.");
        if (string.IsNullOrWhiteSpace(application.ClientId) || string.IsNullOrWhiteSpace(application.TenantId)
            || string.IsNullOrWhiteSpace(application.Instance))
        {
            throw new ArgumentException("Configure AzureAd.ClientId, TenantId and Instance.");
        }

        CertificateDescription[] certificates = certificatePath is not null
            ? [CertificateDescription.FromBase64Encoded(Convert.ToBase64String(
                await File.ReadAllBytesAsync(Path.GetFullPath(certificatePath))))]
            : configuration.GetSection("AzureAd:ClientCredentials").Get<CertificateDescription[]>()
                ?? throw new ArgumentException("Supply --certificate-path or configure AzureAd.ClientCredentials.");
        foreach (var description in certificates)
        {
            description.X509KeyStorageFlags = X509KeyStorageFlags.Exportable |
                (OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet);
        }
        using X509Certificate2 certificate = await DefaultCertificateLoader.LoadFirstCertificateAsync(certificates)
            ?? throw new InvalidOperationException("No configured certificate could be loaded.");
        if (!certificate.HasPrivateKey || certificate.NotBefore > DateTime.Now || certificate.NotAfter <= DateTime.Now)
        {
            throw new InvalidOperationException("The configured certificate needs a valid private key.");
        }
        if (kind == InputKind.UserToken)
        {
            if (string.IsNullOrWhiteSpace(frontendClientId) || string.IsNullOrWhiteSpace(apiScope)
                || string.IsNullOrWhiteSpace(redirectUri))
            {
                throw new ArgumentException("Supply a frontend client ID, delegated API scope and loopback callback.");
            }
            string token = await UserTokenAcquisition.AcquireAsync(application.Instance, application.TenantId, frontendClientId,
                apiScope, redirectUri, certificate);
            CheckUserToken(token, application.ClientId, apiScope);
            return token;
        }
        if (kind == InputKind.Certificate)
        {
            try
            {
                return Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
            }
            catch (CryptographicException exception)
            {
                throw new InvalidOperationException(
                    "Cannot export the certificate. An accessible, exportable private key is required.",
                    exception);
            }
        }

        var credential = certificates.First(description => ReferenceEquals(description.Certificate, certificate));
        var capture = new AssertionCaptureHandler(application.ClientId, new HttpClientHandler());
        using var client = new HttpClient(capture);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(configuration);
        services.Configure<MicrosoftIdentityApplicationOptions>(options =>
        {
            configuration.GetSection("AzureAd").Bind(options);
            options.ClientCredentials = [credential];
        });
        services.AddTokenAcquisition();
        services.AddHttpClient();
        services.AddInMemoryTokenCaches();
        services.AddSingleton<IMsalHttpClientFactory>(new CapturingClientFactory(client));
        using var provider = services.BuildServiceProvider();
        using var serviceScope = provider.CreateScope();
        var acquisition = serviceScope.ServiceProvider.GetRequiredService<ITokenAcquisition>();
        if (string.IsNullOrWhiteSpace(scope)) { throw new ArgumentException("Supply an application-token scope."); }
        _ = await acquisition.GetAccessTokenForAppAsync(scope,
            tokenAcquisitionOptions: new TokenAcquisitionOptions { ForceRefresh = true });
        return capture.Assertion
            ?? throw new InvalidOperationException("Managed IdWeb did not send a certificate-signed client assertion.");
    }

    internal static void CheckUserToken(string token, string clientId, string apiScope)
    {
        var jwt = new JsonWebToken(token);
        int separator = apiScope.LastIndexOf('/');
        string apiAudience = separator > 0 ? apiScope[..separator] : apiScope;
        if (apiAudience.StartsWith("api://", StringComparison.Ordinal)
            && Guid.TryParse(apiAudience[6..], out Guid resourceClientId))
        {
            clientId = resourceClientId.ToString();
        }
        if (jwt.IsEncrypted || jwt.ValidTo <= DateTime.UtcNow || !jwt.Claims.Any(claim => claim.Type == "scp")
            || !jwt.Audiences.Any(audience => audience == clientId || audience == apiAudience))
        {
            throw new ArgumentException("Sign-in must return an unexpired delegated access token for the configured API.");
        }
    }

    private sealed class CapturingClientFactory(HttpClient client) : IMsalHttpClientFactory
    {
        public HttpClient GetHttpClient() => client;
    }

    private sealed class AssertionCaptureHandler(string clientId, HttpMessageHandler transport) : DelegatingHandler(transport)
    {
        internal string? Assertion { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? assertion = null;
            if (request.Method == HttpMethod.Post && request.Content is not null)
            {
                string form = await request.Content.ReadAsStringAsync(cancellationToken);
                var values = form.Split('&').Select(part => part.Split('=', 2))
                    .Where(part => part.Length == 2)
                    .ToDictionary(part => WebUtility.UrlDecode(part[0]), part => WebUtility.UrlDecode(part[1]));
                if (values.TryGetValue("client_id", out string? id) && id == clientId)
                {
                    values.TryGetValue("client_assertion", out assertion);
                }
            }
            var response = await base.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode && assertion is not null) { Assertion = assertion; }
            return response;
        }
    }
}
