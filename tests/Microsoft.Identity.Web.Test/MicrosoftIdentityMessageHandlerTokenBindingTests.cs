// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.Identity.Web.Test.Common.Mocks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class MicrosoftIdentityMessageHandlerTokenBindingTests
    {
        private readonly ILogger<MicrosoftIdentityMessageHandler> _mockLogger;

        public MicrosoftIdentityMessageHandlerTokenBindingTests()
        {
            _mockLogger = Substitute.For<ILogger<MicrosoftIdentityMessageHandler>>();
        }

        [Fact]
        public void GetIdWebAuthenticationInfo_NullResponse_ThrowsArgumentNullException()
        {
            // Arrange
            HttpResponseMessage response = null!;

            // Act
            var exception = Assert.Throws<ArgumentNullException>(() => response.GetIdWebAuthenticationInfo());

            // Assert
            Assert.Equal("response", exception.ParamName);
        }

        [Fact]
        public void GetIdWebAuthenticationInfo_UntrackedResponse_ReturnsNull()
        {
            // Arrange
            using var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.TryAddWithoutValidation("X-Mtls-Certificate-Thumbprint", "server-value");

            // Act
            HttpResponseAuthenticationInfo? info = response.GetIdWebAuthenticationInfo();

            // Assert
            Assert.Null(info);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetAuthenticationInfo_RepeatedRegistration_PreservesFirstInformation(bool sameInstance)
        {
            // Arrange
            using var response = new HttpResponseMessage(HttpStatusCode.OK);
            var first = new HttpResponseAuthenticationInfo(null, new TokenAcquisitionMetadata());
            var second = sameInstance ? first : new HttpResponseAuthenticationInfo(null, new TokenAcquisitionMetadata());

            // Act
            HttpResponseMessageAuthenticationExtensions.SetAuthenticationInfo(response, first);
            HttpResponseMessageAuthenticationExtensions.SetAuthenticationInfo(response, second);

            // Assert
            Assert.Same(first, response.GetIdWebAuthenticationInfo());
        }

        [Fact]
        public async Task SendAsync_NestedBearerHandlers_PreservesInnerHandlerMetadata()
        {
            // Arrange
            var outerMetadata = new TokenAcquisitionMetadata { DurationTotalInMs = 1 };
            var innerMetadata = new TokenAcquisitionMetadata { DurationTotalInMs = 2 };
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(
                    new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer outer", Metadata = outerMetadata }),
                    new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer inner", Metadata = innerMetadata }));
            var options = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" } };
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider, options, factory, _mockLogger)
            {
                InnerHandler = new MicrosoftIdentityMessageHandler(provider, options, factory, _mockLogger)
                {
                    InnerHandler = new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
                },
            });

            // Act
            using var response = await client.GetAsync("https://api.example.com/data");

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Same(innerMetadata, response.GetIdWebAuthenticationInfo()?.TokenAcquisitionMetadata);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        public async Task SendAsync_DefaultProvider_FlowsMsalAcquisitionMetadata(bool bound, bool appToken, bool cacheHit)
        {
            // Arrange
            using var bindingCertificate = CreateTestCertificate();
            using var acquisitionCertificate = CreateCustomProtocolCertificate();
            string? acquisitionThumbprint = cacheHit ? null : acquisitionCertificate.GetCertHashString(HashAlgorithmName.SHA256);
            var msalMetadata = new AuthenticationResultMetadata(cacheHit ? TokenSource.Cache : TokenSource.IdentityProvider)
            {
                DurationTotalInMs = 42,
            };
            var result = new AuthenticationResult(
                "token", false, null, DateTimeOffset.UtcNow.AddHours(1),
                DateTimeOffset.UtcNow.AddHours(2), "tenant", null, null,
                new[] { "scope" }, Guid.NewGuid(), msalMetadata)
            {
                CertificateThumbprint256 = acquisitionThumbprint,
                BindingCertificate = bound ? bindingCertificate : null,
            };
            var tokenAcquisition = Substitute.For<ITokenAcquisition>();
            tokenAcquisition.GetAuthenticationResultForAppAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TokenAcquisitionOptions>())
                .Returns(result);
            tokenAcquisition.GetAuthenticationResultForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<string>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<TokenAcquisitionOptions>())
                .Returns(result);
            using var mtlsClient = new HttpClient(new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)));
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(bindingCertificate).Returns(mtlsClient);
            using var handler = new MicrosoftIdentityMessageHandler(
                new DefaultAuthorizationHeaderProvider(tokenAcquisition),
                new MicrosoftIdentityMessageHandlerOptions
                {
                    Scopes = { "scope" },
                    RequestAppToken = appToken,
                    ProtocolScheme = bound ? "MTLS_POP" : "Bearer",
                },
                factory, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            };
            using var client = new HttpClient(handler);

            // Act
            using var response = await client.GetAsync("https://api.example.com/data");

            // Assert
            Assert.Equal(bound ? HttpStatusCode.BadRequest : HttpStatusCode.OK, response.StatusCode);
            var info = response.GetIdWebAuthenticationInfo();
            Assert.NotNull(info);
            Assert.Equal(bound ? bindingCertificate.GetCertHashString(HashAlgorithmName.SHA256) : null, info.MtlsCertificateThumbprint256);
            Assert.NotNull(info.TokenAcquisitionMetadata);
            Assert.Equal(acquisitionThumbprint, info.TokenAcquisitionMetadata.CertificateThumbprint256);
            Assert.Equal(cacheHit ? AcquiredTokenSource.Cache : AcquiredTokenSource.IdentityProvider, info.TokenAcquisitionMetadata.TokenSource);
            Assert.Equal(42, info.TokenAcquisitionMetadata.DurationTotalInMs);
            Assert.Equal(result.ExpiresOn, info.TokenAcquisitionMetadata.ExpiresOn);
        }

        [Theory]
        [InlineData(HttpStatusCode.OK)]
        [InlineData(HttpStatusCode.Unauthorized)]
        public async Task SendAsync_MtlsCertificateRotation_RecordsEachResponsesCertificate(HttpStatusCode finalStatus)
        {
            // Arrange
            using var firstCertificate = CreateTestCertificate();
            using var secondCertificate = CreateCustomProtocolCertificate();
            string firstThumbprint = firstCertificate.GetCertHashString(HashAlgorithmName.SHA256);
            string secondThumbprint = secondCertificate.GetCertHashString(HashAlgorithmName.SHA256);
            var credentialsProvider = Substitute.For<ICredentialsProvider>();
            credentialsProvider.GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>())
                .Returns(
                    new CredentialDescription { SourceType = CredentialSource.Certificate, Certificate = firstCertificate },
                    new CredentialDescription { SourceType = CredentialSource.Certificate, Certificate = secondCertificate });
            using var firstResponse = new HttpResponseMessage(HttpStatusCode.Unauthorized);
            using var secondResponse = new HttpResponseMessage(finalStatus);
            using var firstClient = new HttpClient(new CapturingTestHandler(_ => firstResponse));
            using var secondClient = new HttpClient(new CapturingTestHandler(_ => secondResponse));
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(firstCertificate).Returns(firstClient);
            factory.GetHttpClient(secondCertificate).Returns(secondClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(
                Substitute.For<IAuthorizationHeaderProvider>(),
                new MicrosoftIdentityMessageHandlerOptions
                {
                    ProtocolScheme = "MTLS",
                    BaseUrl = "https://api.example.com",
                },
                factory, credentialsProvider, _mockLogger));

            // Act
            using var response = await client.GetAsync("https://api.example.com/data");
            response.RequestMessage = null;
            firstCertificate.Dispose();
            secondCertificate.Dispose();

            // Assert
            Assert.Same(secondResponse, response);
            Assert.Equal(finalStatus, response.StatusCode);
            Assert.Equal(firstThumbprint, firstResponse.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
            var info = response.GetIdWebAuthenticationInfo();
            Assert.NotNull(info);
            Assert.Null(info.TokenAcquisitionMetadata);
            Assert.Equal(secondThumbprint, info.MtlsCertificateThumbprint256);
            Assert.Matches("^[0-9A-F]{64}$", info.MtlsCertificateThumbprint256);
            Assert.Same(info, response.GetIdWebAuthenticationInfo());
        }

        [Fact]
        public async Task SendAsync_ConcurrentBoundRequests_KeepIndependentThumbprints()
        {
            // Arrange
            using var firstCertificate = CreateTestCertificate();
            using var secondCertificate = CreateCustomProtocolCertificate();
            var firstMetadata = new TokenAcquisitionMetadata { DurationTotalInMs = 1 };
            var secondMetadata = new TokenAcquisitionMetadata { DurationTotalInMs = 2 };
            var firstAcquisitionStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirstAcquisition = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(async call =>
                {
                    bool isFirst = call.ArgAt<IEnumerable<string>>(0).Single() == "first";
                    if (isFirst)
                    {
                        firstAcquisitionStarted.SetResult(true);
                        await releaseFirstAcquisition.Task.WaitAsync(call.ArgAt<CancellationToken>(3));
                    }

                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation
                        {
                            AuthorizationHeaderValue = "Custom token",
                            BindingCertificate = isFirst ? firstCertificate : secondCertificate,
                            Metadata = isFirst ? firstMetadata : secondMetadata,
                        });
                });
            using var transportClient = new HttpClient(new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(Arg.Any<X509Certificate2>()).Returns(transportClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider, null, factory, _mockLogger));
            using var firstRequest = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/first")
                .WithAuthenticationOptions(new MicrosoftIdentityMessageHandlerOptions { Scopes = { "first" } });
            using var secondRequest = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/second")
                .WithAuthenticationOptions(new MicrosoftIdentityMessageHandlerOptions { Scopes = { "second" } });

            // Act
            Task<HttpResponseMessage> firstSend = client.SendAsync(firstRequest);
            await firstAcquisitionStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var secondResponse = await client.SendAsync(secondRequest);
            releaseFirstAcquisition.SetResult(true);
            using var firstResponse = await firstSend;

            // Assert
            Assert.Equal(firstCertificate.GetCertHashString(HashAlgorithmName.SHA256), firstResponse.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
            Assert.Equal(secondCertificate.GetCertHashString(HashAlgorithmName.SHA256), secondResponse.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
            Assert.Same(firstMetadata, firstResponse.GetIdWebAuthenticationInfo()?.TokenAcquisitionMetadata);
            Assert.Same(secondMetadata, secondResponse.GetIdWebAuthenticationInfo()?.TokenAcquisitionMetadata);
        }

        [Fact]
        public async Task SendAsync_ClaimsRetry_DisposesUnreadChallengeBeforeReusingConstrainedClient()
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            using var cancellation = new CancellationTokenSource();
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/resource";
            int connections = 0;
            async Task ServeChallengeAndSuccessAsync()
            {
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
                using var secondConnection = await listener.AcceptTcpClientAsync(cancellation.Token);
                connections++;
                using var secondStream = secondConnection.GetStream();
                using var secondReader = new StreamReader(secondStream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (!string.IsNullOrEmpty(await secondReader.ReadLineAsync(cancellation.Token)))
                {
                }

                await secondStream.WriteAsync(
                    Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"), cancellation.Token);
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
                factory, _mockLogger));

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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SendAsync_BoundResponse_OuterCallerControlsBuffering(bool headersOnly)
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom token", BindingCertificate = certificate }));
            using var content = new TrackingResponseContent();
            using var transportClient = new HttpClient(new CapturingTestHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = content }))
            {
                MaxResponseContentBufferSize = 1024 * 1024,
            };
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(certificate).Returns(transportClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider,
                new MicrosoftIdentityMessageHandlerOptions { ProtocolScheme = "Custom", Scopes = { "scope" } },
                factory, _mockLogger));
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/");

            // Act
            using var response = await client.SendAsync(request,
                headersOnly ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead);

            // Assert
            Assert.Equal(headersOnly ? 0 : 1, content.SerializationCount);
            Assert.Equal(1024 * 1024 + 1, (await response.Content.ReadAsByteArrayAsync()).Length);
        }

        [Theory]
        [InlineData("/resource")]
        [InlineData("//resource")]
        public async Task SendAsync_BoundClone_PreservesExplicitRequestMetadata(string path)
        {
            // Arrange
            string requestUri = $"https://api.example.com{path}?caller=query";
            using var certificate = CreateTestCertificate();
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom token", BindingCertificate = certificate }));
            var optionKey = new HttpRequestOptionsKey<object>("custom-context");
            var optionValue = new object();
            using var transportClient = new HttpClient(new CapturingTestHandler(sent =>
            {
                Assert.Equal(requestUri, sent.RequestUri!.OriginalString);
                Assert.Equal(HttpVersion.Version20, sent.Version);
                Assert.Equal(HttpVersionPolicy.RequestVersionExact, sent.VersionPolicy);
                Assert.Equal("caller.example.com", sent.Headers.Host);
                Assert.Equal("session=caller", Assert.Single(sent.Headers.GetValues("Cookie")));
                Assert.Equal("caller-value", Assert.Single(sent.Headers.GetValues("X-Caller")));
                Assert.True(sent.Options.TryGetValue(optionKey, out var value));
                Assert.Same(optionValue, value);
                Assert.Equal("Custom token", sent.Headers.Authorization?.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(certificate).Returns(transportClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider,
                new MicrosoftIdentityMessageHandlerOptions { ProtocolScheme = "Custom", Scopes = { "scope" } },
                factory, _mockLogger));
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Content = new StringContent("caller-body"),
            };
            request.Headers.Host = "caller.example.com";
            request.Headers.TryAddWithoutValidation("Cookie", "session=caller");
            request.Headers.TryAddWithoutValidation("X-Caller", "caller-value");
            request.Headers.TryAddWithoutValidation("Authorization", "Stale token");
            request.Options.Set(optionKey, optionValue);

            // Act
            using var response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            factory.Received(1).GetHttpClient(certificate);
        }

        [Fact]
        public async Task SendAsync_BoundUploadClone_CancelsBeforeTransport()
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom token", BindingCertificate = certificate }));
            int sendCount = 0;
            using var transportClient = new HttpClient(new CapturingTestHandler(_ =>
            {
                sendCount++;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(certificate).Returns(transportClient);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider,
                new MicrosoftIdentityMessageHandlerOptions { ProtocolScheme = "Custom", Scopes = { "scope" } },
                factory, _mockLogger));
            using var content = new GatedUploadContent();
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/") { Content = content };
            using var cancellation = new CancellationTokenSource();

            // Act
            Task<HttpResponseMessage> send = client.SendAsync(request, cancellation.Token);
            try
            {
                await content.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await cancellation.CancelAsync();

                // Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Equal(0, sendCount);
            }
            finally
            {
                content.Release.TrySetResult(true);
                try
                {
                    using var response = await send;
                }
                catch (OperationCanceledException)
                {
                }
            }
        }

        [Theory]
        [InlineData("CustomBound", true)]
        [InlineData("MTLS_POP", true)]
        [InlineData("Bearer", true)]
        [InlineData("CustomCertificate", false)]
        public async Task SendAsync_RichProvider_UsesReturnedCertificateForAnyScheme(
            string protocolScheme,
            bool includeHeader)
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            var provider = Substitute.For<IAuthorizationHeaderProvider2, IBoundAuthorizationHeaderProvider>();
            var information = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = includeHeader ? $"{protocolScheme} rich-token" : null,
                BindingCertificate = certificate,
            };
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(information));
            string? capturedHeader = null;
            using var mtlsClient = new HttpClient(new CapturingTestHandler(request =>
            {
                capturedHeader = request.Headers.Authorization?.ToString();
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(certificate).Returns(mtlsClient);
            var innerHandler = new CapturingTestHandler(_ => throw new InvalidOperationException("Unbound transport was used."));
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = protocolScheme,
                Scopes = { "api://test/.default" },
                RequestAppToken = true,
            };
            using var handler = new MicrosoftIdentityMessageHandler(provider, options, mtlsFactory, _mockLogger)
            {
                InnerHandler = innerHandler,
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(information.AuthorizationHeaderValue, capturedHeader);
            Assert.Equal(certificate.GetCertHashString(HashAlgorithmName.SHA256), response.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
            mtlsFactory.Received(1).GetHttpClient(certificate);
            await provider.Received(1).CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(),
                Arg.Is<AuthorizationHeaderProviderOptions>(o => o.ProtocolScheme == protocolScheme && o.RequestAppToken),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
            await provider.DidNotReceive().CreateAuthorizationHeaderAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
            await ((IBoundAuthorizationHeaderProvider)provider).DidNotReceive().CreateBoundAuthorizationHeaderAsync(
                Arg.Any<DownstreamApiOptions>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task SendAsync_UnboundRichResult_UsesInnerPipelineWithoutMtlsFactory()
        {
            // Arrange
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer rich-token" }));
            string? capturedHeader = null;
            using var handler = new MicrosoftIdentityMessageHandler(provider, new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "scope" },
            }, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(request =>
                {
                    capturedHeader = request.Headers.Authorization?.ToString();
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Bearer rich-token", capturedHeader);
            Assert.Null(response.GetIdWebAuthenticationInfo());
            await provider.DidNotReceive().CreateAuthorizationHeaderAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task SendAsync_RichFailure_PreservesDiagnosticsWithoutLegacyFallback()
        {
            // Arrange
            var cause = new InvalidOperationException("acquisition failure");
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderError("custom_failure", "custom failure", cause)));
            using var handler = new MicrosoftIdentityMessageHandler(provider, new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "scope" },
                ProtocolScheme = "CustomBound",
            }, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => throw new InvalidOperationException("Transport must not be used.")),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var exception = await Assert.ThrowsAsync<MicrosoftIdentityAuthenticationException>(
                () => invoker.SendAsync(request, CancellationToken.None));

            // Assert
            Assert.Contains("custom failure", exception.Message, StringComparison.Ordinal);
            Assert.Same(cause, exception.InnerException);
            await provider.DidNotReceive().CreateAuthorizationHeaderAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task SendAsync_EmptyRichArtifacts_DoesNotSendAnUnauthenticatedRequest()
        {
            // Arrange
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation()));
            using var handler = new MicrosoftIdentityMessageHandler(provider, new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "scope" },
                ProtocolScheme = "CustomBound",
            }, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => throw new InvalidOperationException("Unbound transport was used.")),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var exception = await Assert.ThrowsAsync<MicrosoftIdentityAuthenticationException>(
                () => invoker.SendAsync(request, CancellationToken.None));

            // Assert
            Assert.Contains("neither a header nor a binding certificate", exception.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("/data")]
        [InlineData("//resource")]
        public async Task SendAsync_RichClaimsRetry_UsesNewHeadersBindingCertificate(string path)
        {
            // Arrange
            string requestUri = $"https://api.example.com{path}?request=query";
            using var firstCertificate = CreateTestCertificate();
            using var secondCertificate = CreateCustomProtocolCertificate();
            const string claims = "{\"access_token\":{\"custom\":{\"essential\":true}}}";
            var firstMetadata = new TokenAcquisitionMetadata
            {
                CertificateThumbprint256 = firstCertificate.GetCertHashString(HashAlgorithmName.SHA256),
            };
            var secondMetadata = new TokenAcquisitionMetadata { TokenSource = AcquiredTokenSource.Cache };
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            var capturedClaims = new List<string?>();
            var capturedOptions = new List<AuthorizationHeaderProviderOptions>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var acquisitionOptions = call.ArgAt<AuthorizationHeaderProviderOptions>(1);
                    var outgoingRequest = acquisitionOptions.AcquireTokenOptions.GetHttpRequestMessage();
                    Assert.NotNull(outgoingRequest);
                    Assert.Equal("POST", acquisitionOptions.HttpMethod);
                    Assert.Equal(requestUri, outgoingRequest.RequestUri!.OriginalString);
                    if (path == "/data")
                    {
                        Assert.Equal(requestUri, acquisitionOptions.GetApiUrl());
                    }
                    Assert.Equal("request=query", outgoingRequest.RequestUri.Query.TrimStart('?'));
                    Assert.Equal("prepared", Assert.Single(outgoingRequest.Headers.GetValues("X-Caller")));
                    Assert.NotNull(outgoingRequest.Content);
                    capturedOptions.Add(acquisitionOptions);
                    capturedClaims.Add(acquisitionOptions.AcquireTokenOptions.Claims);
                    var isRetry = capturedClaims.Count == 2;
                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation
                        {
                            AuthorizationHeaderValue = isRetry ? "CustomBound second-token" : "CustomBound first-token",
                            BindingCertificate = isRetry ? secondCertificate : firstCertificate,
                            Metadata = isRetry ? secondMetadata : firstMetadata,
                        });
                });
            var observedHeaders = new List<string?>();
            using var firstClient = new HttpClient(new CapturingTestHandler(request =>
            {
                observedHeaders.Add(request.Headers.Authorization?.ToString());
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                response.Headers.TryAddWithoutValidation(
                    "WWW-Authenticate",
                    $"Bearer error=\"insufficient_claims\", claims=\"{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims))}\"");
                return response;
            }));
            using var secondClient = new HttpClient(new CapturingTestHandler(request =>
            {
                observedHeaders.Add(request.Headers.Authorization?.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(firstCertificate).Returns(firstClient);
            mtlsFactory.GetHttpClient(secondCertificate).Returns(secondClient);
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "scope" },
                ProtocolScheme = "CustomBound",
                RequestAppToken = true,
                BaseUrl = "https://unused.example.com/",
                RelativePath = "unused",
            };
            options.AcquireTokenOptions.ExtraParameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["caller"] = "value",
            };
            using var handler = new MicrosoftIdentityMessageHandler(provider, options, mtlsFactory, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => throw new InvalidOperationException("Unbound transport was used.")),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = new StringContent("request-body"),
            };
            request.Headers.Add("X-Caller", "prepared");

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new string?[] { null, claims }, capturedClaims);
            Assert.Equal(new[] { "CustomBound first-token", "CustomBound second-token" }, observedHeaders);
            Assert.Same(secondMetadata, response.GetIdWebAuthenticationInfo()?.TokenAcquisitionMetadata);
            Assert.Null(response.GetIdWebAuthenticationInfo()?.TokenAcquisitionMetadata?.CertificateThumbprint256);
            Assert.Equal(secondCertificate.GetCertHashString(HashAlgorithmName.SHA256), response.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
            Assert.NotSame(capturedOptions[0].AcquireTokenOptions, capturedOptions[1].AcquireTokenOptions);
            Assert.Same(request, capturedOptions[0].AcquireTokenOptions.GetHttpRequestMessage());
            var retryRequest = capturedOptions[1].AcquireTokenOptions.GetHttpRequestMessage();
            Assert.NotNull(retryRequest);
            Assert.NotSame(request, retryRequest);
            Assert.Equal(request.RequestUri, retryRequest.RequestUri);
            Assert.Equal(requestUri, retryRequest.RequestUri!.OriginalString);
            Assert.Null(options.AcquireTokenOptions.GetHttpRequestMessage());
            Assert.Null(options.AcquireTokenOptions.Claims);
            Assert.Equal("Get", options.HttpMethod, ignoreCase: true);
            Assert.Equal("https://unused.example.com/", options.BaseUrl);
            Assert.Equal("unused", options.RelativePath);
            Assert.Single(options.AcquireTokenOptions.ExtraParameters);
            Assert.Equal("value", capturedOptions[0].AcquireTokenOptions.ExtraParameters!["caller"]);
            mtlsFactory.Received(1).GetHttpClient(firstCertificate);
            mtlsFactory.Received(1).GetHttpClient(secondCertificate);
        }

        [Fact]
        public async Task SendAsync_LongRunningSessionKey_DoesNotChangeHandlerDefaults()
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            var defaults = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" } };
            defaults.AcquireTokenOptions.LongRunningWebApiSessionKey = auto;
            var alias = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" }, AcquireTokenOptions = defaults.AcquireTokenOptions };
            var provider = Substitute.For<IAuthorizationHeaderProvider>();
            var keys = new List<string?>();
            provider.CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var acquireOptions = call.ArgAt<AuthorizationHeaderProviderOptions>(1).AcquireTokenOptions;
                    keys.Add(acquireOptions.LongRunningWebApiSessionKey);
                    acquireOptions.LongRunningWebApiSessionKey = $"key-{keys.Count}";
                    return "Bearer token";
                });
            using var handler = new MicrosoftIdentityMessageHandler(provider, defaults, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var first = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/first");
            using var second = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/second").WithAuthenticationOptions(alias);
            using var third = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/third").WithAuthenticationOptions(defaults);

            // Act
            using var firstResponse = await invoker.SendAsync(first, CancellationToken.None);
            using var secondResponse = await invoker.SendAsync(second, CancellationToken.None);
            using var thirdResponse = await invoker.SendAsync(third, CancellationToken.None);

            // Assert
            Assert.Equal(new[] { auto, auto, auto }, keys);
            Assert.Equal(auto, defaults.AcquireTokenOptions.LongRunningWebApiSessionKey);
            Assert.Null(defaults.AcquireTokenOptions.GetHttpRequestMessage());
        }

        [Theory]
        [InlineData("legacy")]
        [InlineData("rich")]
        [InlineData("legacy-bound")]
        public async Task SendAsync_LongRunningSessionKey_PublishesForCallerReuseWithoutCopyingRequestContext(string route)
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            const string generatedKey = "allocated-session";
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "scope" },
                ProtocolScheme = route == "legacy-bound" ? "MTLS_POP" : "Bearer",
                BaseUrl = "https://unused.example.com/",
            };
            options.AcquireTokenOptions.LongRunningWebApiSessionKey = auto;
            options.AcquireTokenOptions.ExtraParameters = new Dictionary<string, object> { ["caller"] = "value" };
            var keys = new List<string?>();
            var outgoingRequests = new List<HttpRequestMessage?>();
            string Acquire(AuthorizationHeaderProviderOptions acquisitionOptions)
            {
                var acquireOptions = acquisitionOptions.AcquireTokenOptions;
                keys.Add(acquireOptions.LongRunningWebApiSessionKey);
                outgoingRequests.Add(acquireOptions.GetHttpRequestMessage());
                acquireOptions.ExtraParameters!["isolated"] = true;
                acquireOptions.Claims = "provider-claims";
                acquireOptions.ForceRefresh = true;
                if (acquireOptions.LongRunningWebApiSessionKey == auto)
                {
                    acquireOptions.LongRunningWebApiSessionKey = generatedKey;
                }

                return "Bearer token";
            }

            OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError> AcquireInformation(AuthorizationHeaderProviderOptions acquisitionOptions)
                => new(new AuthorizationHeaderInformation { AuthorizationHeaderValue = Acquire(acquisitionOptions) });

            IAuthorizationHeaderProvider provider;
            if (route == "rich")
            {
                var richProvider = Substitute.For<IAuthorizationHeaderProvider2>();
                richProvider.CreateAuthorizationHeaderInformationAsync(
                        Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                        Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                    .Returns(call => AcquireInformation(call.ArgAt<AuthorizationHeaderProviderOptions>(1)));
                provider = richProvider;
            }
            else if (route == "legacy-bound")
            {
                provider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
                ((IBoundAuthorizationHeaderProvider)provider).CreateBoundAuthorizationHeaderAsync(
                        Arg.Any<DownstreamApiOptions>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                    .Returns(call => AcquireInformation(call.ArgAt<DownstreamApiOptions>(0)));
            }
            else
            {
                provider = Substitute.For<IAuthorizationHeaderProvider>();
                provider.CreateAuthorizationHeaderAsync(
                        Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                        Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                    .Returns(call => Acquire(call.ArgAt<AuthorizationHeaderProviderOptions>(1)));
            }

            using var handler = new MicrosoftIdentityMessageHandler(provider, logger: _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var first = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com//first?query=value").WithAuthenticationOptions(options);
            using var second = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/second").WithAuthenticationOptions(options);

            // Act
            using var firstResponse = await invoker.SendAsync(first, CancellationToken.None);
            using var secondResponse = await invoker.SendAsync(second, CancellationToken.None);

            // Assert
            Assert.Equal(new[] { auto, generatedKey }, keys);
            Assert.Collection(outgoingRequests, request => Assert.Same(first, request), request => Assert.Same(second, request));
            Assert.Equal(generatedKey, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
            Assert.Null(options.AcquireTokenOptions.GetHttpRequestMessage());
            Assert.Null(options.AcquireTokenOptions.Claims);
            Assert.False(options.AcquireTokenOptions.ForceRefresh);
            Assert.Single(options.AcquireTokenOptions.ExtraParameters);
            Assert.Equal("https://unused.example.com/", options.BaseUrl);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task SendAsync_LongRunningSessionKey_SharesAllocatedKeyOnlyWithinClaimsRetry(bool callerOwned, bool retryOnly)
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            const string generatedKey = "allocated-session";
            const string claims = "{\"access_token\":{}}";
            var options = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" } };
            options.AcquireTokenOptions.LongRunningWebApiSessionKey = auto;
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            var keys = new List<string?>();
            var requests = new List<HttpRequestMessage?>();
            var requestedClaims = new List<string?>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var acquireOptions = call.ArgAt<AuthorizationHeaderProviderOptions>(1).AcquireTokenOptions;
                    keys.Add(acquireOptions.LongRunningWebApiSessionKey);
                    requests.Add(acquireOptions.GetHttpRequestMessage());
                    requestedClaims.Add(acquireOptions.Claims);
                    if (acquireOptions.LongRunningWebApiSessionKey == auto && (!retryOnly || keys.Count == 2))
                    {
                        acquireOptions.LongRunningWebApiSessionKey = generatedKey;
                    }

                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer token" });
                });
            using var handler = new MicrosoftIdentityMessageHandler(provider, callerOwned ? null : options, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ =>
                {
                    if (keys.Count == 1)
                    {
                        var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                        challenge.Headers.TryAddWithoutValidation(
                            "WWW-Authenticate", "Bearer error=\"insufficient_claims\", claims=\"eyJhY2Nlc3NfdG9rZW4iOnt9fQ==\"");
                        return challenge;
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK);
                }),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/data");
            if (callerOwned)
            {
                request.WithAuthenticationOptions(options);
            }

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new[] { auto, retryOnly ? auto : generatedKey }, keys);
            Assert.Equal(new[] { null, claims }, requestedClaims);
            Assert.Same(request, requests[0]);
            Assert.NotSame(request, requests[1]);
            Assert.Equal(request.RequestUri, requests[1]?.RequestUri);
            Assert.Equal(callerOwned ? generatedKey : auto, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
            Assert.Null(options.AcquireTokenOptions.GetHttpRequestMessage());
            Assert.Null(options.AcquireTokenOptions.Claims);
            Assert.False(options.AcquireTokenOptions.ForceRefresh);
        }

        [Theory]
        [InlineData("rejected")]
        [InlineData("empty")]
        [InlineData("throwing")]
        [InlineData("send-failure")]
        public async Task SendAsync_LongRunningSessionKey_PublishesOnlyAfterSuccessfulAcquisition(string outcome)
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            const string generatedKey = "allocated-session";
            var options = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" } };
            options.AcquireTokenOptions.LongRunningWebApiSessionKey = auto;
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    call.ArgAt<AuthorizationHeaderProviderOptions>(1).AcquireTokenOptions.LongRunningWebApiSessionKey = generatedKey;
                    return outcome switch
                    {
                        "rejected" => new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                            new AuthorizationHeaderError("rejected", "Provider rejected acquisition")),
                        "empty" => new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(new AuthorizationHeaderInformation()),
                        "throwing" => throw new InvalidOperationException("Provider threw during acquisition"),
                        _ => new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                            new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer token" }),
                    };
                });
            using var handler = new MicrosoftIdentityMessageHandler(provider, logger: _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ =>
                {
                    Assert.Equal(generatedKey, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
                    throw new HttpRequestException("Transport failed");
                }),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data").WithAuthenticationOptions(options);

            // Act and Assert
            if (outcome == "send-failure")
            {
                await Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(request, CancellationToken.None));
                Assert.Equal(generatedKey, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
            }
            else
            {
                await Assert.ThrowsAsync<MicrosoftIdentityAuthenticationException>(() => invoker.SendAsync(request, CancellationToken.None));
                Assert.Equal(auto, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SendAsync_LongRunningSessionKey_LegacyBoundEmptyArtifactsDoNotPublishOrCarryKey(bool callerOwned)
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            var options = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" }, ProtocolScheme = "MTLS_POP" };
            options.AcquireTokenOptions.LongRunningWebApiSessionKey = auto;
            var provider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var acquisitionKeys = new List<string?>();
            var transportKeys = new List<string?>();
            var transportHeaders = new List<string?>();
            ((IBoundAuthorizationHeaderProvider)provider).CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var acquireOptions = call.ArgAt<DownstreamApiOptions>(0).AcquireTokenOptions;
                    acquisitionKeys.Add(acquireOptions.LongRunningWebApiSessionKey);
                    var information = new AuthorizationHeaderInformation();
                    if (acquisitionKeys.Count == 1)
                    {
                        acquireOptions.LongRunningWebApiSessionKey = "unused-session";
                    }
                    else
                    {
                        information.AuthorizationHeaderValue = "Bearer retry-token";
                    }

                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(information);
                });
            using var handler = new MicrosoftIdentityMessageHandler(provider, callerOwned ? null : options, _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(sent =>
                {
                    transportKeys.Add(options.AcquireTokenOptions.LongRunningWebApiSessionKey);
                    transportHeaders.Add(sent.Headers.Authorization?.ToString());
                    if (transportKeys.Count == 1)
                    {
                        var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                        challenge.Headers.TryAddWithoutValidation(
                            "WWW-Authenticate", "Bearer error=\"insufficient_claims\", claims=\"eyJhY2Nlc3NfdG9rZW4iOnt9fQ==\"");
                        return challenge;
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK);
                }),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");
            if (callerOwned)
            {
                request.WithAuthenticationOptions(options);
            }

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new[] { null, "Bearer retry-token" }, transportHeaders);
            Assert.Equal(new[] { auto, auto }, transportKeys);
            Assert.Equal(new[] { auto, auto }, acquisitionKeys);
            Assert.Equal(auto, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
        }

        [Theory]
        [InlineData(null, "provider-replacement")]
        [InlineData("explicit-key", "provider-replacement")]
        [InlineData("auto", null)]
        [InlineData("auto", "")]
        [InlineData("auto", " ")]
        [InlineData("auto", "auto")]
        public async Task SendAsync_LongRunningSessionKey_PublishesOnlyConcreteAutoReplacement(string? initialKey, string? replacementKey)
        {
            // Arrange
            string auto = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
            initialKey = initialKey == "auto" ? auto : initialKey;
            replacementKey = replacementKey == "auto" ? auto : replacementKey;
            var options = new MicrosoftIdentityMessageHandlerOptions { Scopes = { "scope" } };
            options.AcquireTokenOptions.LongRunningWebApiSessionKey = initialKey;
            var provider = Substitute.For<IAuthorizationHeaderProvider>();
            provider.CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    call.ArgAt<AuthorizationHeaderProviderOptions>(1).AcquireTokenOptions.LongRunningWebApiSessionKey = replacementKey;
                    return "Bearer token";
                });
            using var handler = new MicrosoftIdentityMessageHandler(provider, logger: _mockLogger)
            {
                InnerHandler = new CapturingTestHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            };
            using var invoker = new HttpMessageInvoker(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data").WithAuthenticationOptions(options);

            // Act
            using var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(initialKey, options.AcquireTokenOptions.LongRunningWebApiSessionKey);
        }

        [Fact]
        public void Constructor_WithMtlsFactory_CreatesInstance()
        {
            // Arrange
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            // Act
            var handler = new MicrosoftIdentityMessageHandler(
                mockHeaderProvider, options, mockMtlsFactory, _mockLogger);

            // Assert
            Assert.NotNull(handler);
        }

        [Fact]
        public void Constructor_WithNullMtlsFactory_CreatesInstance()
        {
            // Arrange
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();

            // Act
            var handler = new MicrosoftIdentityMessageHandler(
                mockHeaderProvider, defaultOptions: null, mtlsHttpClientFactory: null, _mockLogger);

            // Assert
            Assert.NotNull(handler);
        }

        [Fact]
        public void Constructor_WithMtlsFactory_NullHeaderProvider_ThrowsArgumentNullException()
        {
            // Arrange
            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() =>
                new MicrosoftIdentityMessageHandler(null!, null, mockMtlsFactory, _mockLogger));
        }

        [Fact]
        public void OriginalConstructor_ChainsToNewConstructor()
        {
            // Arrange
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" }
            };

            // Act - Use original constructor (without mtlsFactory)
            var handler = new MicrosoftIdentityMessageHandler(mockHeaderProvider, options, _mockLogger);

            // Assert
            Assert.NotNull(handler);
        }

        [Theory]
        [InlineData("MTLS_POP")]
        [InlineData("mtls_pop")]
        [InlineData("Mtls_Pop")]
        public async Task SendAsync_WithMtlsPopProtocolScheme_UsesBoundProvider(string protocolScheme)
        {
            // Arrange
            var testCertificate = CreateTestCertificate();
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP test-bound-token",
                BindingCertificate = testCertificate
            };

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var mockMtlsHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };
            var mockMtlsClient = new HttpClient(mockMtlsHandler);

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mockMtlsFactory.GetHttpClient(testCertificate).Returns(mockMtlsClient);

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = protocolScheme,
                RequestAppToken = true
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);

            // Need an inner handler for DelegatingHandler to work (even if we bypass it for mTLS)
            handler.InnerHandler = new MockHttpMessageHandler
            {
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            // Verify bound provider was called
            await ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .Received(1)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Is<DownstreamApiOptions>(o =>
                        o.ProtocolScheme != null &&
                        o.ProtocolScheme.Equals("MTLS_POP", StringComparison.OrdinalIgnoreCase) &&
                        o.RequestAppToken == true &&
                        o.Scopes != null && o.Scopes.Contains("api://test/.default")),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

            // Verify regular CreateAuthorizationHeaderAsync was NOT called
            await ((IAuthorizationHeaderProvider)mockBoundProvider)
                .DidNotReceive()
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

            // Verify mTLS factory was used
            mockMtlsFactory.Received(1).GetHttpClient(testCertificate);

            // Verify that the overload that doesn't use IHttpClientFactory was used.
            mockMtlsFactory.DidNotReceive().GetHttpClient();

            // Verify authorization header was set on the request
            Assert.Equal("MTLS_POP test-bound-token", mockMtlsHandler.ActualRequestMessage.Headers.GetValues("Authorization").First());
            Assert.Equal(testCertificate.GetCertHashString(HashAlgorithmName.SHA256), response.GetIdWebAuthenticationInfo()?.MtlsCertificateThumbprint256);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Bearer")]
        public async Task SendAsync_WithNonMtlsProtocolScheme_UsesRegularProvider(string? protocolScheme)
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            ((IAuthorizationHeaderProvider)mockBoundProvider)
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns("Bearer regular-token");

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" }
            };

            if (protocolScheme is not null)
            {
                options.ProtocolScheme = protocolScheme;
            }

            var innerHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = innerHandler;

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            // Verify regular provider was called
            await ((IAuthorizationHeaderProvider)mockBoundProvider)
                .Received(1)
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

            // Verify bound provider was NOT called
            await ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .DidNotReceive()
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

            // Verify mTLS factory was NOT used
            mockMtlsFactory.DidNotReceive().GetHttpClient(Arg.Any<X509Certificate2>());
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_ProviderNotBound_UsesRegularPath()
        {
            // Arrange - Provider does NOT implement IBoundAuthorizationHeaderProvider
            var mockRegularProvider = Substitute.For<IAuthorizationHeaderProvider>();

            mockRegularProvider
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns("Bearer fallback-token");

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            var innerHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockRegularProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = innerHandler;

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert - Falls back to regular path since provider doesn't implement IBoundAuthorizationHeaderProvider
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            await mockRegularProvider
                .Received(1)
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_NullBindingCertificate_UsesBaseSendAsync()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP token-no-cert",
                BindingCertificate = null // No binding certificate returned
            };

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            var innerHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = innerHandler;

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert - Sends through base handler pipeline, not mTLS factory
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            mockMtlsFactory.DidNotReceive().GetHttpClient(Arg.Any<X509Certificate2>());
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_BoundProviderFailure_ThrowsAuthenticationException()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                new AuthorizationHeaderError("token_acquisition_failed", "Failed to acquire token"));

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = new MockHttpMessageHandler
            {
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act & Assert
            var exception = await Assert.ThrowsAsync<MicrosoftIdentityAuthenticationException>(
                () => invoker.SendAsync(request, CancellationToken.None));

            Assert.Contains("mTLS PoP", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_BoundProviderException_WrapsInAuthenticationException()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .ThrowsAsync(new InvalidOperationException("Certificate not found"));

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = new MockHttpMessageHandler
            {
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act & Assert
            var exception = await Assert.ThrowsAsync<MicrosoftIdentityAuthenticationException>(
                () => invoker.SendAsync(request, CancellationToken.None));

            Assert.IsType<InvalidOperationException>(exception.InnerException);
            Assert.Equal("Certificate not found", exception.InnerException.Message);
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_PerRequestOptions_OverridesDefault()
        {
            // Arrange
            var testCertificate = CreateTestCertificate();
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            // Setup regular provider for default options
            ((IAuthorizationHeaderProvider)mockBoundProvider)
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns("Bearer regular-token");

            // Setup bound provider for per-request mTLS PoP options
            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP per-request-token",
                BindingCertificate = testCertificate
            };
            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var mockMtlsHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };
            var mockMtlsClient = new HttpClient(mockMtlsHandler);

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mockMtlsFactory.GetHttpClient(testCertificate).Returns(mockMtlsClient);

            // Default options: regular Bearer
            var defaultOptions = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" }
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, defaultOptions, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            using var invoker = new HttpMessageInvoker(handler);

            // Per-request options: mTLS PoP
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data")
                .WithAuthenticationOptions(new MicrosoftIdentityMessageHandlerOptions
                {
                    Scopes = { "api://test/.default" },
                    ProtocolScheme = "MTLS_POP",
                    RequestAppToken = true
                });

            // Act
            var response = await invoker.SendAsync(request, CancellationToken.None);

            // Assert - mTLS PoP path was used via per-request options
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            await ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .Received(1)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

            mockMtlsFactory.Received(1).GetHttpClient(testCertificate);
        }

        [Fact]
        public async Task SendAsync_WithMtlsPop_DownstreamApiOptionsHaveCorrectProperties()
        {
            // Arrange
            var testCertificate = CreateTestCertificate();
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();

            DownstreamApiOptions? capturedOptions = null;

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP captured-token",
                BindingCertificate = testCertificate
            };
            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Do<DownstreamApiOptions>(o => capturedOptions = o),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var mockMtlsClient = new HttpClient(new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            });

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mockMtlsFactory.GetHttpClient(testCertificate).Returns(mockMtlsClient);

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/read", "api://test/write" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true,
                BaseUrl = "https://api.example.com",
                RelativePath = "api/data"
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockBoundProvider, options, mockMtlsFactory, _mockLogger);
            handler.InnerHandler = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
            };

            using var invoker = new HttpMessageInvoker(handler);
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");

            // Act
            await invoker.SendAsync(request, CancellationToken.None);

            // Assert - Verify the DownstreamApiOptions were properly constructed
            Assert.NotNull(capturedOptions);
            Assert.Equal("MTLS_POP", capturedOptions!.ProtocolScheme);
            Assert.True(capturedOptions.RequestAppToken);
            Assert.NotNull(capturedOptions.Scopes);
            Assert.Contains("api://test/read", (IEnumerable<string>)capturedOptions.Scopes!);
            Assert.Contains("api://test/write", (IEnumerable<string>)capturedOptions.Scopes!);
            Assert.Equal("https://api.example.com", capturedOptions.BaseUrl);
            Assert.Equal("data", capturedOptions.RelativePath);
            Assert.Equal(request.RequestUri!.ToString(), capturedOptions.GetApiUrl());
        }

        [Fact]
        public void ExtensionMethods_AddMicrosoftIdentityMessageHandler_RegistersWithMtlsFactory()
        {
            // Arrange
            var services = new ServiceCollection();
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            services.AddSingleton(mockHeaderProvider);

            var builder = services.AddHttpClient("MtlsPopClient");

            // Act
            builder.AddMicrosoftIdentityMessageHandler(options =>
            {
                options.Scopes.Add("api://test/.default");
                options.ProtocolScheme = "MTLS_POP";
                options.RequestAppToken = true;
            });

            // Assert - Build the service provider and create a client (ensures no DI errors)
            var serviceProvider = services.BuildServiceProvider();
            var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
            var client = httpClientFactory.CreateClient("MtlsPopClient");

            Assert.NotNull(client);
        }

        [Fact]
        public void ExtensionMethods_Parameterless_RegistersWithMtlsFactory()
        {
            // Arrange
            var services = new ServiceCollection();
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            services.AddSingleton(mockHeaderProvider);

            var builder = services.AddHttpClient("FlexibleClient");

            // Act
            builder.AddMicrosoftIdentityMessageHandler();

            // Assert
            var serviceProvider = services.BuildServiceProvider();
            var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
            var client = httpClientFactory.CreateClient("FlexibleClient");

            Assert.NotNull(client);
        }

        [Fact]
        public void ExtensionMethods_WithOptionsInstance_RegistersWithMtlsFactory()
        {
            // Arrange
            var services = new ServiceCollection();
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            services.AddSingleton(mockHeaderProvider);

            var builder = services.AddHttpClient("MtlsClient");
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                Scopes = { "api://test/.default" },
                ProtocolScheme = "MTLS_POP",
                RequestAppToken = true
            };

            // Act
            builder.AddMicrosoftIdentityMessageHandler(options);

            // Assert
            var serviceProvider = services.BuildServiceProvider();
            var httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
            var client = httpClientFactory.CreateClient("MtlsClient");

            Assert.NotNull(client);
        }

        /// <summary>
        /// Ensures that the http request is not resent on retry, but rather cloned.
        /// </summary>
        /// <returns>Task for tracking.</returns>
        [Fact]
        public async Task SendAsync_CertificateFailureRetry_ClonesRequest()
        {
            // Arrange
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider>();
            var mockCredentialsProvider = Substitute.For<ICredentialsProvider>();

            using var cert = CreateTestCertificate();
            var credentialDescription = new CredentialDescription
            {
                SourceType = CredentialSource.Certificate,
                Certificate = cert,
            };

            mockCredentialsProvider
                .GetCredentialAsync(Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>())
                .Returns(credentialDescription);

            var capturedRequests = new List<HttpRequestMessage>();
            var mtlsHandler = new CapturingTestHandler(req =>
            {
                capturedRequests.Add(req);
                // First send: auth failure that should trigger the retry path.
                // Retry send: success.
                return capturedRequests.Count == 1
                    ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                    : new HttpResponseMessage(HttpStatusCode.OK);
            });
            var mtlsClient = new HttpClient(mtlsHandler);

            // The dispatch path for ProtocolScheme = "MTLS" requires an mTLS factory; the captured
            // requests therefore flow through this factory's client rather than the base pipeline.
            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mockMtlsFactory.GetHttpClient(cert).Returns(mtlsClient);

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = "MTLS",
                BaseUrl = "https://test.example",
                RelativePath = "/api",
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockHeaderProvider,
                options,
                mtlsHttpClientFactory: mockMtlsFactory,
                credentialsProvider: mockCredentialsProvider,
                _mockLogger);

            using var client = new HttpClient(handler);

            // Act
            var response = await client.GetAsync("https://test.example/api");

            // Assert: retry happened and the recovered response is returned.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, capturedRequests.Count);

            // The retry must use a freshly-cloned HttpRequestMessage, not the original
            // (which has already been sent through the pipeline).
            Assert.NotSame(capturedRequests[0], capturedRequests[1]);

            // Both successful and failed certificate usage notifications must fire.
            mockCredentialsProvider.Received().NotifyCertificateUsed(
                Arg.Any<CredentialSourceLoaderParameters?>(),
                credentialDescription,
                cert,
                false,
                Arg.Any<Exception?>());
            mockCredentialsProvider.Received().NotifyCertificateUsed(
                Arg.Any<CredentialSourceLoaderParameters?>(),
                credentialDescription,
                cert,
                true,
                null);

            // Verify that the overload that uses IHttpClientFactory was not used.
            mockMtlsFactory.DidNotReceive().GetHttpClient();
        }

        /// <summary>
        /// On a persistent 401 in pure-mTLS mode, the WWW-Authenticate claims-challenge retry in
        /// <c>SendAsync</c> must NOT compose with the internal cert-failure retry. There is no token
        /// to refresh with the challenge claims, and the internal retry has already re-acquired the
        /// credential, so a third send would just burn another <c>GetCredentialAsync</c> call.
        /// </summary>
        [Fact]
        public async Task SendAsync_MtlsOnly_PersistentUnauthorizedWithClaims_DoesNotComposeRetries()
        {
            // Arrange
            var mockHeaderProvider = Substitute.For<IAuthorizationHeaderProvider2>();
            var mockCredentialsProvider = Substitute.For<ICredentialsProvider>();

            using var cert = CreateTestCertificate();
            var credentialDescription = new CredentialDescription
            {
                SourceType = CredentialSource.Certificate,
                Certificate = cert,
            };

            mockCredentialsProvider
                .GetCredentialAsync(Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>())
                .Returns(credentialDescription);

            var capturedRequests = new List<HttpRequestMessage>();
            var mtlsHandler = new CapturingTestHandler(req =>
            {
                capturedRequests.Add(req);
                // Always return 401 with a WWW-Authenticate claims challenge. If the outer retry
                // were not gated, this would trigger a third send.
                var resp = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                resp.Headers.TryAddWithoutValidation(
                    "WWW-Authenticate",
                    "Bearer error=\"insufficient_claims\", claims=\"eyJhY2Nlc3NfdG9rZW4iOnt9fQ==\"");
                return resp;
            });
            var mtlsClient = new HttpClient(mtlsHandler);

            var mockMtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mockMtlsFactory.GetHttpClient(cert).Returns(mtlsClient);

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = "MTLS",
                BaseUrl = "https://test.example",
                RelativePath = "/api",
            };

            var handler = new MicrosoftIdentityMessageHandler(
                mockHeaderProvider,
                options,
                mtlsHttpClientFactory: mockMtlsFactory,
                credentialsProvider: mockCredentialsProvider,
                _mockLogger);

            using var client = new HttpClient(handler);

            // Act
            var response = await client.GetAsync("https://test.example/api");

            // Assert: exactly two sends fire (initial + internal cert-failure retry).
            // The outer claims-challenge retry must be skipped for pure mTLS.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(2, capturedRequests.Count);

            // GetCredentialAsync must be invoked exactly twice (once per send), not three times.
            await mockCredentialsProvider.Received(2).GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(),
                Arg.Any<CancellationToken>());
            await mockHeaderProvider.DidNotReceive().CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData(HttpStatusCode.Unauthorized, false, 1)]
        [InlineData(HttpStatusCode.InternalServerError, true, 2)]
        [InlineData(HttpStatusCode.Unauthorized, true, 2)]
        public async Task SendAsync_MtlsOnly_CustomRetryPolicyControlsBoundedRetries(
            HttpStatusCode statusCode, bool shouldRetry, int expectedAttempts)
        {
            // Arrange
            var headerProvider = Substitute.For<IAuthorizationHeaderProvider>();
            var credentialsProvider = Substitute.For<ICredentialsProvider>();
            var retryPolicy = Substitute.For<IAuthenticationRetryPolicy>();
            using var certificate = CreateTestCertificate();
            var credential = new CredentialDescription
            {
                SourceType = CredentialSource.Certificate,
                Certificate = certificate
            };
            credentialsProvider.GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>())
                .Returns(credential);

            var retryContexts = new List<AuthenticationRetryContext>();
            retryPolicy.ShouldRetry(Arg.Any<AuthenticationRetryContext>()).Returns(call =>
            {
                retryContexts.Add(call.Arg<AuthenticationRetryContext>());
                return shouldRetry;
            });

            var responses = new List<HttpResponseMessage>();
            using var mtlsClient = new HttpClient(new CapturingTestHandler(_ =>
            {
                var response = new HttpResponseMessage(statusCode);
                responses.Add(response);
                return response;
            }));
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(certificate).Returns(mtlsClient);
            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = Constants.MtlsProtocolScheme,
                BaseUrl = "https://test.example",
                RelativePath = "/api"
            };
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(
                headerProvider, options, mtlsFactory, credentialsProvider, retryPolicy, _mockLogger));

            // Act
            using var result = await client.GetAsync("https://test.example/api");

            // Assert
            Assert.Equal(statusCode, result.StatusCode);
            Assert.Equal(expectedAttempts, responses.Count);
            Assert.Equal(expectedAttempts, retryContexts.Count);
            for (int i = 0; i < retryContexts.Count; i++)
            {
                Assert.Same(certificate, retryContexts[i].Certificate);
                Assert.Same(credential, retryContexts[i].CredentialDescription);
                Assert.Same(responses[i], retryContexts[i].Response);
                Assert.Null(retryContexts[i].ThrownException);
                Assert.Equal(Constants.MtlsProtocolScheme, retryContexts[i].CredentialSourceLoaderParameters!.Protocol);
                Assert.Equal("https://test.example/api", retryContexts[i].CredentialSourceLoaderParameters!.ApiUrl);
            }

            await credentialsProvider.Received(expectedAttempts).GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>());
            credentialsProvider.Received(shouldRetry ? expectedAttempts : 0).NotifyCertificateUsed(
                Arg.Any<CredentialSourceLoaderParameters?>(), credential, certificate, false, Arg.Any<Exception?>());
        }

        [Theory]
        [InlineData("Parameterless", false)]
        [InlineData("Options", false)]
        [InlineData("Delegate", false)]
        [InlineData("Configuration", false)]
        [InlineData("LegacyConfiguration", false)]
        [InlineData("Parameterless", true)]
        [InlineData("Options", true)]
        [InlineData("Delegate", true)]
        [InlineData("Configuration", true)]
        [InlineData("LegacyConfiguration", true)]
        public async Task ExtensionMethods_MtlsOnly_UseRegisteredRetryPolicy(string overload, bool shouldRetry)
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddSingleton(Substitute.For<IAuthorizationHeaderProvider>());
            var retryPolicy = Substitute.For<IAuthenticationRetryPolicy>();
            retryPolicy.ShouldRetry(Arg.Any<AuthenticationRetryContext>()).Returns(shouldRetry);
            services.AddSingleton<IAuthenticationRetryPolicy>(retryPolicy);

            using var certificate = CreateTestCertificate();
            var credential = new CredentialDescription
            {
                SourceType = CredentialSource.Certificate,
                Certificate = certificate
            };
            var credentialsProvider = Substitute.For<ICredentialsProvider>();
            credentialsProvider.GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>())
                .Returns(credential);
            services.AddSingleton<ICredentialsProvider>(credentialsProvider);

            int attempts = 0;
            HttpStatusCode statusCode = shouldRetry ? HttpStatusCode.InternalServerError : HttpStatusCode.Forbidden;
            using var mtlsClient = new HttpClient(new CapturingTestHandler(_ =>
            {
                attempts++;
                return new HttpResponseMessage(statusCode);
            }));
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(certificate).Returns(mtlsClient);
            services.AddSingleton<IMsalMtlsHttpClientFactory>(mtlsFactory);

            var options = new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = Constants.MtlsProtocolScheme,
                BaseUrl = "https://test.example",
                RelativePath = "/api"
            };
            var builder = services.AddHttpClient("RetryPolicyClient");
            switch (overload)
            {
                case "Parameterless":
                    builder.AddMicrosoftIdentityMessageHandler();
                    break;
                case "Options":
                    builder.AddMicrosoftIdentityMessageHandler(options);
                    break;
                case "Delegate":
                    builder.AddMicrosoftIdentityMessageHandler(o =>
                    {
                        o.ProtocolScheme = options.ProtocolScheme;
                        o.BaseUrl = options.BaseUrl;
                        o.RelativePath = options.RelativePath;
                    });
                    break;
                case "Configuration":
                case "LegacyConfiguration":
                    var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        [nameof(options.ProtocolScheme)] = options.ProtocolScheme,
                        [nameof(options.BaseUrl)] = options.BaseUrl,
                        [nameof(options.RelativePath)] = options.RelativePath
                    }).Build();
                    if (overload == "Configuration")
                    {
                        builder.AddMicrosoftIdentityMessageHandler(configuration);
                    }
                    else
                    {
                        builder.AddMicrosoftIdentityMessageHandler(configuration, "RetryPolicy");
                    }
                    break;
                default:
                    throw new ArgumentException("Unknown builder overload", nameof(overload));
            }

            using var serviceProvider = services.BuildServiceProvider();
            using var client = serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("RetryPolicyClient");
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://test.example/api");
            if (overload == "Parameterless")
            {
                request.WithAuthenticationOptions(options);
            }

            // Act
            using var response = await client.SendAsync(request);

            // Assert
            int expectedAttempts = shouldRetry ? 2 : 1;
            Assert.Equal(statusCode, response.StatusCode);
            Assert.Equal(expectedAttempts, attempts);
            retryPolicy.Received(expectedAttempts).ShouldRetry(Arg.Any<AuthenticationRetryContext>());
            await credentialsProvider.Received(expectedAttempts).GetCredentialAsync(
                Arg.Any<CredentialSourceLoaderParameters?>(), Arg.Any<CancellationToken>());
        }

        private sealed class TrackingResponseContent : HttpContent
        {
            public int SerializationCount { get; private set; }

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            {
                SerializationCount++;
                byte[] bytes = new byte[1024 * 1024 + 1];
                await stream.WriteAsync(bytes, 0, bytes.Length);
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private sealed class GatedUploadContent : HttpContent
        {
            public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
                => SerializeToStreamAsync(stream, context, CancellationToken.None);

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
            {
                Started.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private sealed class CapturingTestHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

            public CapturingTestHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_responder(request));
            }
        }

        private static X509Certificate2 CreateCustomProtocolCertificate()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=CustomProtocolRotation", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        }

        private static X509Certificate2 CreateTestCertificate()
        {
            var bytes = Convert.FromBase64String(TestConstants.CertificateX5c);

#if NET9_0_OR_GREATER
            return X509CertificateLoader.LoadCertificate(bytes);
#else
#pragma warning disable SYSLIB0057
            return new X509Certificate2(bytes);
#pragma warning restore SYSLIB0057
#endif
        }
    }
}
