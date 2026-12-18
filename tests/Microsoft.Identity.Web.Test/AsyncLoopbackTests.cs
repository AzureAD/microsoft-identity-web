// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using NSubstitute;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.Identity.Web.Test
{
    [CollectionDefinition(nameof(AsyncLoopbackTests), DisableParallelization = true)]
    public class AsyncLoopbackCollection
    {
    }

    [Collection(nameof(AsyncLoopbackTests))]
    public class AsyncLoopbackTests(ITestOutputHelper output)
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CallApiForAppAsync_CustomBoundProtocol_UsesExactCertificateOverTls(bool challengeRetry)
        {
            // Arrange
            using var serverCertificate = CreateLoopbackCertificate("localhost", server: true);
            using var firstCertificate = CreateLoopbackCertificate("first-client");
            using var secondCertificate = CreateLoopbackCertificate("second-client");
            const string claims = "{\"access_token\":{\"custom\":{\"essential\":true}}}";
            var received = new List<(string Header, string? Thumbprint)>();
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(20);
                options.Listen(IPAddress.Loopback, 0, listen =>
                    listen.UseHttps(https =>
                    {
                        https.HandshakeTimeout = TimeSpan.FromSeconds(20);
                        https.ServerCertificate = serverCertificate;
                        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                        https.ClientCertificateValidation = (certificate, _, _) =>
                            certificate.Thumbprint == firstCertificate.Thumbprint || certificate.Thumbprint == secondCertificate.Thumbprint;
                    }));
            });
            await using var server = builder.Build();
            server.Run(async context =>
                {
                    await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
                    var certificate = await context.Connection.GetClientCertificateAsync();
                    string header = context.Request.Headers.Authorization.ToString();
                    received.Add((header, certificate?.Thumbprint));
                    output.WriteLine($"TLS request {received.Count} received.");
                    var expectedCertificate = header == "CustomBound first-token" ? firstCertificate : secondCertificate;
                    if (certificate?.Thumbprint != expectedCertificate.Thumbprint)
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }

                    if (challengeRetry && received.Count == 1)
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate =
                            $"Bearer error=\"insufficient_claims\", claims=\"{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims))}\"";
                        return;
                    }

                    await context.Response.WriteAsync("accepted certificate/header pair");
                });
            output.WriteLine("Starting TLS listener.");
            await server.StartAsync();
            try
            {
                string address = Assert.Single(server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses);
                var provider = Substitute.For<IAuthorizationHeaderProvider2>();
                var acquisitions = new List<AuthorizationHeaderProviderOptions>();
                provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                    .Returns(call =>
                    {
                        var options = call.ArgAt<AuthorizationHeaderProviderOptions>(1);
                        acquisitions.Add(options);
                        var request = options.AcquireTokenOptions.GetHttpRequestMessage();
                        Assert.NotNull(request);
                        Assert.Equal(HttpMethod.Post, request.Method);
                        Assert.Equal("/resource", request.RequestUri!.AbsolutePath);
                        Assert.NotNull(request.Content);
                        bool first = acquisitions.Count == 1;
                        return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                            new AuthorizationHeaderInformation
                            {
                                AuthorizationHeaderValue = first ? "CustomBound first-token" : "CustomBound second-token",
                                BindingCertificate = first ? firstCertificate : secondCertificate,
                            });
                    });
                using var firstClient = CreateLoopbackClient(firstCertificate, serverCertificate);
                using var secondClient = CreateLoopbackClient(secondCertificate, serverCertificate);
                var certificateFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
                certificateFactory.GetHttpClient(firstCertificate).Returns(firstClient);
                certificateFactory.GetHttpClient(secondCertificate).Returns(secondClient);
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddHttpClient();
                services.AddDownstreamApi("api", options =>
                {
                    options.BaseUrl = address;
                    options.RelativePath = "resource";
                    options.HttpMethod = "POST";
                    options.ProtocolScheme = "CustomBound";
                    options.Scopes = new[] { "scope" };
                });
                services.AddSingleton<IAuthorizationHeaderProvider>(provider);
                services.AddSingleton<IMsalHttpClientFactory>(certificateFactory);
                using var container = services.BuildServiceProvider();
                var api = container.GetRequiredService<IDownstreamApi>();

                // Act
                if (!challengeRetry)
                {
                    using var firstContent = new StringContent("first-body");
                    output.WriteLine("Sending initial TLS request.");
                    using var firstResponse = await api.CallApiForAppAsync("api", content: firstContent);
                    Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
                }

                using var content = new StringContent("rotated-body");
                output.WriteLine(challengeRetry ? "Sending TLS request with claims retry." : "Sending rotated TLS request.");
                using var response = await api.CallApiForAppAsync("api", content: content);

                // Assert
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("accepted certificate/header pair", await response.Content.ReadAsStringAsync());
                Assert.Equal(new[]
                {
                    ("CustomBound first-token", (string?)firstCertificate.Thumbprint),
                    ("CustomBound second-token", (string?)secondCertificate.Thumbprint),
                }, received);
                Assert.Equal(2, acquisitions.Count);
                Assert.Null(acquisitions[0].AcquireTokenOptions.Claims);
                Assert.Equal(challengeRetry ? claims : null, acquisitions[1].AcquireTokenOptions.Claims);
                Assert.NotSame(acquisitions[0].AcquireTokenOptions, acquisitions[1].AcquireTokenOptions);
                Assert.NotSame(acquisitions[0].AcquireTokenOptions.GetHttpRequestMessage(),
                    acquisitions[1].AcquireTokenOptions.GetHttpRequestMessage());
                certificateFactory.Received(1).GetHttpClient(Arg.Is<X509Certificate2>(certificate => ReferenceEquals(certificate, firstCertificate)));
                certificateFactory.Received(1).GetHttpClient(Arg.Is<X509Certificate2>(certificate => ReferenceEquals(certificate, secondCertificate)));
            }
            finally
            {
                await server.StopAsync();
            }
        }

        [Fact]
        public async Task SendAsync_ClaimsRetry_DisposesUnreadChallengeBeforeReusingConstrainedClient()
        {
            // Arrange
            using var certificate = CreateLoopbackCertificate("claims-client");
            using var cancellation = new CancellationTokenSource();
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/resource";
            int connections = 0;
            async Task ServeChallengeAndSuccessAsync()
            {
                output.WriteLine("Waiting for initial connection.");
                using var firstConnection = await listener.AcceptTcpClientAsync(cancellation.Token);
                connections++;
                using var firstStream = firstConnection.GetStream();
                using var firstReader = new StreamReader(firstStream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (!string.IsNullOrEmpty(await firstReader.ReadLineAsync(cancellation.Token)))
                {
                }

                byte[] challenge = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 401 Unauthorized\r\nContent-Length: 1000000\r\n" +
                    "WWW-Authenticate: Bearer error=\"insufficient_claims\", claims=\"eyJhY2Nlc3NfdG9rZW4iOnt9fQ==\"\r\n\r\n");
                await firstStream.WriteAsync(challenge, cancellation.Token);
                await firstStream.FlushAsync(cancellation.Token);

                // Keep the first response body unread and its connection open until the retry arrives.
                output.WriteLine("Sent 401 headers; waiting for retry connection.");
                using var secondConnection = await listener.AcceptTcpClientAsync(cancellation.Token);
                output.WriteLine("Accepted retry connection; reading headers.");
                connections++;
                using var secondStream = secondConnection.GetStream();
                using var secondReader = new StreamReader(secondStream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (!string.IsNullOrEmpty(await secondReader.ReadLineAsync(cancellation.Token)))
                {
                }

                await secondStream.WriteAsync(
                    Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"), cancellation.Token);
                output.WriteLine("Sent retry response.");
            }

            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom token", BindingCertificate = certificate }));
            using var certificateClient = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                MaxConnectionsPerServer = 1,
                MaxResponseDrainSize = 0,
            });
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(certificate).Returns(certificateClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider,
                new MicrosoftIdentityMessageHandlerOptions { ProtocolScheme = "Custom", Scopes = { "scope" } },
                factory, Substitute.For<ILogger<MicrosoftIdentityMessageHandler>>()));

            cancellation.CancelAfter(TimeSpan.FromSeconds(20));
            Task server = ServeChallengeAndSuccessAsync();
            try
            {
                // Act
                using var response = await client.GetAsync(address, cancellation.Token);
                await server;

                // Assert
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("ok", await response.Content.ReadAsStringAsync(cancellation.Token));
                Assert.Equal(2, connections);
                factory.Received(2).GetHttpClient(certificate);
            }
            finally
            {
                await cancellation.CancelAsync();
                listener.Stop();
                try
                {
                    await server;
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        private static HttpClient CreateLoopbackClient(X509Certificate2 certificate, X509Certificate2 serverCertificate)
        {
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                ClientCertificateOptions = ClientCertificateOption.Manual,
                ServerCertificateCustomValidationCallback = (_, received, _, _) => received?.Thumbprint == serverCertificate.Thumbprint,
            };
            handler.ClientCertificates.Add(certificate);
            return new HttpClient(handler);
        }

        private static X509Certificate2 CreateLoopbackCertificate(string name, bool server = false)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new Oid(server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2") }, critical: true));
            if (server)
            {
                var names = new SubjectAlternativeNameBuilder();
                names.AddDnsName("localhost");
                names.AddIpAddress(IPAddress.Loopback);
                request.CertificateExtensions.Add(names.Build());
            }

            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
#if NET9_0_OR_GREATER
            return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
#else
            return new X509Certificate2(certificate.Export(X509ContentType.Pfx));
#endif
        }
    }
}
