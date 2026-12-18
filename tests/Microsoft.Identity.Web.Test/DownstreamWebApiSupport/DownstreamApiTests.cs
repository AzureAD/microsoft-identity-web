// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.Identity.Web.Test.Common.Mocks;
using Microsoft.Identity.Web.Test.Resource;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Tests
{
    [CollectionDefinition("LoopbackTests", DisableParallelization = true)]
    public class LoopbackTestsCollection
    {
    }

    [Collection("LoopbackTests")]
    public class DownstreamApiTests
    {
        private readonly IAuthorizationHeaderProvider _authorizationHeaderProvider;
        private readonly IAuthorizationHeaderProvider _authorizationHeaderProviderSaml;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IOptionsMonitor<DownstreamApiOptions> _namedDownstreamApiOptions;
        private readonly ILogger<DownstreamApi> _logger;
        private readonly ICredentialsProvider _provider;
        private readonly DownstreamApi _input;
        private readonly DownstreamApi _inputSaml;

        public DownstreamApiTests()
        {
            _authorizationHeaderProvider = new MyAuthorizationHeaderProvider();
            _authorizationHeaderProviderSaml = new MySamlAuthorizationHeaderProvider();
            _httpClientFactory = new HttpClientFactoryTest();
            _namedDownstreamApiOptions = new MyMonitor();
            var loggerFactory = new LoggerFactory();
            _logger = loggerFactory.CreateLogger<DownstreamApi>();
            _provider = new CredentialsProvider(loggerFactory.CreateLogger<CredentialsProvider>(), new DefaultCredentialsLoader(), [], null);

            _input = new DownstreamApi(
             _authorizationHeaderProvider,
             _namedDownstreamApiOptions,
             _httpClientFactory,
             _logger,
             msalHttpClientFactory: null,
             credentialsProvider: _provider);

            _inputSaml = new DownstreamApi(
             _authorizationHeaderProviderSaml,
             _namedDownstreamApiOptions,
             _httpClientFactory,
             _logger,
             msalHttpClientFactory: null,
             credentialsProvider: _provider);
        }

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
                    using var firstResponse = await api.CallApiForAppAsync("api", content: firstContent);
                    Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
                }

                using var content = new StringContent("rotated-body");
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
        public async Task CallApiInternalAsync_CustomCertificateClient_UsesExplicitLargeResponseLimit()
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            byte[] body = new byte[1024 * 1024 + 1];
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom token", BindingCertificate = certificate }));
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            using var client = new HttpClient(new FixedResponseHandler(response))
            {
                MaxResponseContentBufferSize = 2 * 1024 * 1024,
            };
            var factory = Substitute.For<IMsalMtlsHttpClientFactory>();
            factory.GetHttpClient(certificate).Returns(client);
            var api = new DownstreamApi(provider, _namedDownstreamApiOptions, _httpClientFactory, _logger,
                msalHttpClientFactory: factory);

            // Act
            using var result = await api.CallApiInternalAsync("api", new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com/",
                ProtocolScheme = "Custom",
                Scopes = new[] { "scope" },
            }, appToken: true);

            // Assert
            Assert.Equal(body.Length, (await result.Content.ReadAsByteArrayAsync()).Length);
            factory.Received(1).GetHttpClient(certificate);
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

        private sealed class FixedResponseHandler(HttpResponseMessage response) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(response);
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MergeOptions_WithAgentIdentityOverride_PreservesComparersAndConfiguration(bool useHttpMethodOverride)
        {
            // Arrange
            var configuredExtraParameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["Configured"] = "value"
            };
            var configuredOptions = new DownstreamApiOptions
            {
                ExtraHeaderParameters = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Configured"] = "header"
                },
                ExtraQueryParameters = new SortedList<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Configured"] = "query"
                },
                AcquireTokenOptions = new AcquireTokenOptions
                {
                    ExtraParameters = configuredExtraParameters
                }
            };
            var optionsMonitor = Substitute.For<IOptionsMonitor<DownstreamApiOptions>>();
            optionsMonitor.Get("api").Returns(configuredOptions);
            var downstreamApi = new DownstreamApi(
                _authorizationHeaderProvider,
                optionsMonitor,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            // Act
            DownstreamApiOptions mergedOptions = useHttpMethodOverride
                ? downstreamApi.MergeOptions("api", options => options.WithAgentIdentity("request-agent"), HttpMethod.Post)
                : downstreamApi.MergeOptions("api", options => options.WithAgentIdentity("request-agent"));

            // Assert
            Assert.Same(configuredExtraParameters, configuredOptions.AcquireTokenOptions.ExtraParameters);
            Assert.Single(configuredExtraParameters);
            Assert.False(configuredExtraParameters.ContainsKey(Constants.FmiPathForClientAssertion));
            Dictionary<string, object> requestExtraParameters =
                Assert.IsType<Dictionary<string, object>>(mergedOptions.AcquireTokenOptions.ExtraParameters);
            Assert.Same(StringComparer.OrdinalIgnoreCase, requestExtraParameters.Comparer);
            Assert.Equal("value", requestExtraParameters["CONFIGURED"]);
            Assert.True(requestExtraParameters.ContainsKey(Constants.FmiPathForClientAssertion));
            Assert.Equal("header", mergedOptions.ExtraHeaderParameters!["CONFIGURED"]);
            Assert.Equal("query", mergedOptions.ExtraQueryParameters!["CONFIGURED"]);
            mergedOptions.ExtraHeaderParameters["CONFIGURED"] = "request-header";
            mergedOptions.ExtraQueryParameters["CONFIGURED"] = "request-query";
            Assert.Single(mergedOptions.ExtraHeaderParameters);
            Assert.Single(mergedOptions.ExtraQueryParameters);
            Assert.Equal("header", configuredOptions.ExtraHeaderParameters["Configured"]);
            Assert.Equal("query", configuredOptions.ExtraQueryParameters["Configured"]);
        }

        [Theory]
        [InlineData("CustomBound", true)]
        [InlineData("MTLS_POP", true)]
        [InlineData("Bearer", true)]
        [InlineData("CustomCertificate", false)]
        public async Task CallApiInternalAsync_RichProvider_UsesReturnedCertificateForAnyScheme(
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
            var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["key"] = "value" });
            HttpRequestMessage? capturedRequest = null;
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    capturedRequest = call.ArgAt<AuthorizationHeaderProviderOptions>(1)
                        .AcquireTokenOptions.GetHttpRequestMessage();
                    Assert.NotNull(capturedRequest);
                    Assert.Same(content, capturedRequest.Content);
                    Assert.Null(capturedRequest.Headers.Authorization);
                    var acquisitionOptions = call.ArgAt<AuthorizationHeaderProviderOptions>(1);
                    Assert.Equal(capturedRequest.Method.Method, acquisitionOptions.HttpMethod);
                    Assert.Equal(capturedRequest.RequestUri!.ToString(), acquisitionOptions.GetApiUrl());
                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(information);
                });
            var transport = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Put,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") },
            };
            using var client = new HttpClient(transport);
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(certificate).Returns(client);
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger, _provider, mtlsFactory);
            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com/data",
                Scopes = ["api://test/.default"],
                ProtocolScheme = protocolScheme,
                HttpMethod = "POST",
                OnBeforeAuthHeaderCreation = request =>
                {
                    request.Headers.Add("X-Prepared", "true");
                    request.Method = HttpMethod.Put;
                    request.RequestUri = new Uri("https://api.example.com/finalized?request=query");
                },
            };

            // Act
            using var response = await downstreamApi.CallApiInternalAsync(
                "custom-api", options, true, content: content, cancellationToken: CancellationToken.None);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Same(capturedRequest, transport.ActualRequestMessage);
            Assert.True(transport.ActualRequestMessage.Headers.Contains("X-Prepared"));
            Assert.Equal(information.AuthorizationHeaderValue, transport.ActualRequestMessage.Headers.Authorization?.ToString());
            mtlsFactory.Received(1).GetHttpClient(certificate);
            ordinaryFactory.DidNotReceive().CreateClient(Arg.Any<string>());
            await provider.DidNotReceive().CreateAuthorizationHeaderAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
            await ((IBoundAuthorizationHeaderProvider)provider).DidNotReceive().CreateBoundAuthorizationHeaderAsync(
                Arg.Any<DownstreamApiOptions>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task CallApiInternalAsync_UnboundRichResult_UsesNamedClient()
        {
            // Arrange
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Bearer rich-token" }));
            var transport = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") },
            };
            using var client = new HttpClient(transport);
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            ordinaryFactory.CreateClient("custom-api").Returns(client);
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger, _provider, mtlsFactory);

            // Act
            using var response = await downstreamApi.CallApiInternalAsync(
                "custom-api",
                new DownstreamApiOptions { BaseUrl = "https://api.example.com", Scopes = ["scope"] },
                false);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Bearer rich-token", transport.ActualRequestMessage.Headers.Authorization?.ToString());
            ordinaryFactory.Received(1).CreateClient("custom-api");
            mtlsFactory.DidNotReceive().GetHttpClient(Arg.Any<X509Certificate2>());
        }

        [Fact]
        public async Task CallApiInternalAsync_RichFailure_DoesNotFallBackToStringProvider()
        {
            // Arrange
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            var cause = new InvalidOperationException("acquisition failure");
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderError("custom_failure", "custom failure", cause)));
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger);

            // Act
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                downstreamApi.CallApiInternalAsync(
                    null,
                    new DownstreamApiOptions
                    {
                        BaseUrl = "https://api.example.com",
                        Scopes = ["scope"],
                        ProtocolScheme = "CustomBound",
                    },
                    true));

            // Assert
            Assert.Contains("custom failure", exception.Message, StringComparison.Ordinal);
            Assert.Same(cause, exception.InnerException);
            ordinaryFactory.DidNotReceive().CreateClient(Arg.Any<string>());
            await provider.DidNotReceive().CreateAuthorizationHeaderAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task CallApiInternalAsync_BindingCertificateWithoutMtlsFactory_UsesNamedClient()
        {
            // Arrange
            using var certificate = CreateTestCertificate();
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation
                    {
                        AuthorizationHeaderValue = "CustomBound token",
                        BindingCertificate = certificate,
                    }));
            var transport = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") },
            };
            using var client = new HttpClient(transport);
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            ordinaryFactory.CreateClient("custom-api").Returns(client);
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger,
                Substitute.For<IMsalHttpClientFactory>());

            // Act
            using var response = await downstreamApi.CallApiInternalAsync(
                "custom-api",
                new DownstreamApiOptions
                {
                    BaseUrl = "https://api.example.com",
                    Scopes = ["scope"],
                    ProtocolScheme = "CustomBound",
                },
                true);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("CustomBound token", transport.ActualRequestMessage.Headers.Authorization?.ToString());
            ordinaryFactory.Received(1).CreateClient("custom-api");
        }

        [Fact]
        public async Task CallApiInternalAsync_EmptyRichArtifacts_DoesNotSendAnUnauthenticatedRequest()
        {
            // Arrange
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation()));
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger);

            // Act
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                downstreamApi.CallApiInternalAsync(
                    null,
                    new DownstreamApiOptions
                    {
                        BaseUrl = "https://api.example.com",
                        Scopes = ["scope"],
                        ProtocolScheme = "CustomBound",
                    },
                    true));

            // Assert
            Assert.Contains("neither a header nor a binding certificate", exception.Message, StringComparison.Ordinal);
            ordinaryFactory.DidNotReceive().CreateClient(Arg.Any<string>());
        }

        [Fact]
        public async Task CallApiInternalAsync_ClaimsRetry_UsesNewHeadersBindingCertificate()
        {
            // Arrange
            using var firstCertificate = CreateTestCertificate();
            using var secondCertificate = CreateCustomProtocolCertificate();
            const string claims = "{\"access_token\":{\"custom\":{\"essential\":true}}}";
            var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("challenge") };
            challenge.Headers.TryAddWithoutValidation(
                "WWW-Authenticate",
                $"Bearer error=\"insufficient_claims\", claims=\"{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims))}\"");
            var firstTransport = new MockHttpMessageHandler { ExpectedMethod = HttpMethod.Get, ResponseMessage = challenge };
            var secondTransport = new MockHttpMessageHandler
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") },
            };
            using var firstClient = new HttpClient(firstTransport);
            using var secondClient = new HttpClient(secondTransport);
            var mtlsFactory = Substitute.For<IMsalMtlsHttpClientFactory>();
            mtlsFactory.GetHttpClient(firstCertificate).Returns(firstClient);
            mtlsFactory.GetHttpClient(secondCertificate).Returns(secondClient);
            var provider = Substitute.For<IAuthorizationHeaderProvider2>();
            var capturedClaims = new List<string?>();
            provider.CreateAuthorizationHeaderInformationAsync(
                    Arg.Any<IEnumerable<string>>(), Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    capturedClaims.Add(call.ArgAt<AuthorizationHeaderProviderOptions>(1).AcquireTokenOptions.Claims);
                    var isRetry = capturedClaims.Count == 2;
                    return new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                        new AuthorizationHeaderInformation
                        {
                            AuthorizationHeaderValue = isRetry ? "CustomBound second-token" : "CustomBound first-token",
                            BindingCertificate = isRetry ? secondCertificate : firstCertificate,
                        });
                });
            var ordinaryFactory = Substitute.For<IHttpClientFactory>();
            var downstreamApi = new DownstreamApi(
                provider, _namedDownstreamApiOptions, ordinaryFactory, _logger, _provider, mtlsFactory);

            // Act
            using var response = await downstreamApi.CallApiInternalAsync(
                null,
                new DownstreamApiOptions
                {
                    BaseUrl = "https://api.example.com",
                    Scopes = ["scope"],
                    ProtocolScheme = "CustomBound",
                },
                true);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new string?[] { null, claims }, capturedClaims);
            Assert.Equal("CustomBound first-token", firstTransport.ActualRequestMessage.Headers.Authorization?.ToString());
            Assert.Equal("CustomBound second-token", secondTransport.ActualRequestMessage.Headers.Authorization?.ToString());
            mtlsFactory.Received(1).GetHttpClient(firstCertificate);
            mtlsFactory.Received(1).GetHttpClient(secondCertificate);
            ordinaryFactory.DidNotReceive().CreateClient(Arg.Any<string>());
        }

        [Fact]
        public async Task UpdateRequestAsync_WithContent_AddsContentToRequestAsync()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions();

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.Equal(content, httpRequestMessage.Content);
            Assert.Equal("application/json", httpRequestMessage.Headers.Accept.Single().MediaType);
            Assert.Equal("text/plain", httpRequestMessage.Content?.Headers.ContentType?.MediaType);
            Assert.Equal(options.AcquireTokenOptions.ExtraQueryParameters, DownstreamApi.CallerSDKDetails);
        }


        [Fact]
        public async Task UpdateRequestAsync_AddsToExtraQP()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions() {
                AcquireTokenOptions = new AcquireTokenOptions() {
                    ExtraQueryParameters = new Dictionary<string, string>()
                    {
                        { "n1", "v1" },
                        { "n2", "v2" },
                        { "caller-sdk-id", "bogus" } // value will be overwritten by the SDK
                    }
                } };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.Equal(content, httpRequestMessage.Content);
            Assert.Equal("application/json", httpRequestMessage.Headers.Accept.Single().MediaType);
            Assert.Equal("text/plain", httpRequestMessage.Content?.Headers.ContentType?.MediaType);
            Assert.Equal("v1", options.AcquireTokenOptions.ExtraQueryParameters["n1"]);
            Assert.Equal("v2", options.AcquireTokenOptions.ExtraQueryParameters["n2"]);
            Assert.Equal(
                DownstreamApi.CallerSDKDetails["caller-sdk-id"],
                options.AcquireTokenOptions.ExtraQueryParameters["caller-sdk-id"] );
            Assert.Equal(
                DownstreamApi.CallerSDKDetails["caller-sdk-ver"],
                options.AcquireTokenOptions.ExtraQueryParameters["caller-sdk-ver"]);

        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]

        public async Task UpdateRequestAsync_WithScopes_AddsAuthorizationHeaderToRequestAsync(bool appToken)
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1", "scope2"],
                BaseUrl = "https://localhost:44321/WeatherForecast"
            };
            var user = new ClaimsPrincipal();

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, appToken, user, CancellationToken.None);

            // Assert
            Assert.True(httpRequestMessage.Headers.Contains("Authorization"));
            Assert.Equal("ey", httpRequestMessage.Headers.Authorization?.Parameter);
            Assert.Equal("Bearer", httpRequestMessage.Headers.Authorization?.Scheme);
            Assert.Equal("application/json", httpRequestMessage.Headers.Accept.Single().MediaType);
            Assert.Equal(options.AcquireTokenOptions.ExtraQueryParameters, DownstreamApi.CallerSDKDetails);
        }

        [Fact]
        public async Task UpdateRequestAsync_WithScopes_FlowsFinalRequestToAuthorizationHeaderProviderAsync()
        {
            // Arrange
            var authorizationHeaderProvider = new CapturingAuthorizationHeaderProvider();
            var downstreamApi = new DownstreamApi(
                authorizationHeaderProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com/path");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1"],
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { "X-From-Options", "header-value" }
                },
                ExtraQueryParameters = new Dictionary<string, string>
                {
                    { "fromOptions", "query-value" }
                },
                OnBeforeAuthHeaderCreation = request =>
                {
                    request.Headers.TryAddWithoutValidation("X-From-OnBefore", "customized");
                }
            };

            // Act
            await downstreamApi.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, new ClaimsPrincipal(), CancellationToken.None);

            // Assert
            Assert.Same(httpRequestMessage, authorizationHeaderProvider.CapturedRequest);
            Assert.Same(content, authorizationHeaderProvider.CapturedRequest!.Content);
            Assert.Contains("fromOptions=query-value", authorizationHeaderProvider.CapturedRequest.RequestUri!.Query, StringComparison.Ordinal);
            Assert.True(authorizationHeaderProvider.CapturedRequest.Headers.Contains("X-From-Options"));
            Assert.True(authorizationHeaderProvider.CapturedRequest.Headers.Contains("X-From-OnBefore"));
            Assert.False(authorizationHeaderProvider.AuthorizationHeaderPresentWhenCaptured);
            Assert.True(httpRequestMessage.Headers.Contains("Authorization"));
        }

        [Fact]
        // Regression test for CustomizeHttpRequestMessage timing: it must run after the authorization header is set
        // (its documented contract), so a callback that reads the Authorization header observes it. #3902 had moved
        // it before header creation, so such callbacks saw null.
        public async Task UpdateRequestAsync_CustomizeHttpRequestMessage_SeesAuthorizationHeaderAsync()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://localhost:44352");
            var content = new StringContent("test content");
            string? authorizationHeaderSeenByCustomizer = null;
            var options = new DownstreamApiOptions
            {
                Scopes = ["api://a021aff4-57ad-453a-bae8-e4192e5860f3/.default"],
                BaseUrl = "https://localhost:44352",
                RelativePath = "/WeatherForecast",
                RequestAppToken = true,
                CustomizeHttpRequestMessage = request => authorizationHeaderSeenByCustomizer = request.Headers.Authorization?.Parameter,
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, appToken: true, new ClaimsPrincipal(), CancellationToken.None);

            // Assert - the customizer runs after the header is set, so it observes the Authorization header.
            Assert.Equal("ey", authorizationHeaderSeenByCustomizer);
        }

        [Fact]
        // Validates the authorization-header lifecycle hooks. OnBeforeAuthHeaderCreation runs before the header is
        // created (so it can shape the request that request-binding protocols such as SHR q/h/b sign) and therefore
        // sees no Authorization header. OnAfterAuthHeaderCreation and the pre-existing CustomizeHttpRequestMessage
        // (kept for backwards compatibility) run after the header is attached and both observe it.
        public async Task UpdateRequestAsync_AuthHeaderLifecycleHooks_RunAtDocumentedTimesAsync()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://localhost:44352");
            var content = new StringContent("test content");
            string? headerSeenByOnBefore = "sentinel";
            string? headerSeenByOnAfter = null;
            string? headerSeenByCustomize = null;
            var options = new DownstreamApiOptions
            {
                Scopes = ["api://a021aff4-57ad-453a-bae8-e4192e5860f3/.default"],
                BaseUrl = "https://localhost:44352",
                RelativePath = "/WeatherForecast",
                RequestAppToken = true,
                OnBeforeAuthHeaderCreation = request => headerSeenByOnBefore = request.Headers.Authorization?.Parameter,
                OnAfterAuthHeaderCreation = request => headerSeenByOnAfter = request.Headers.Authorization?.Parameter,
                CustomizeHttpRequestMessage = request => headerSeenByCustomize = request.Headers.Authorization?.Parameter,
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, appToken: true, new ClaimsPrincipal(), CancellationToken.None);

            // Assert - OnBefore ran (sentinel overwritten) and saw no header; OnAfter and CustomizeHttpRequestMessage saw it.
            Assert.Null(headerSeenByOnBefore);
            Assert.Equal("ey", headerSeenByOnAfter);
            Assert.Equal("ey", headerSeenByCustomize);
        }

        [Fact]
        // Without request-binding (no SHR options configured), the bearer flow still creates and attaches the
        // Authorization header.
        public async Task UpdateRequestAsync_WithoutShr_CreatesAuthorizationHeaderAsync()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com/path");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1"],
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, new ClaimsPrincipal(), CancellationToken.None);

            // Assert - the Authorization header is created and attached.
            Assert.True(httpRequestMessage.Headers.Contains("Authorization"));
            Assert.Equal("ey", httpRequestMessage.Headers.Authorization?.Parameter);
        }

        [Fact]
        // With request-binding (SHR) configured, the Authorization header is still created and attached. The request
        // shaped by OnBeforeAuthHeaderCreation is flowed to the provider before signing (so SHR q/h/b can bind it),
        // and the header is added afterwards.
        public async Task UpdateRequestAsync_WithShr_CreatesAuthorizationHeaderAsync()
        {
            // Arrange
            var authorizationHeaderProvider = new CapturingAuthorizationHeaderProvider();
            var downstreamApi = new DownstreamApi(
                authorizationHeaderProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com/path");
            var content = new StringContent("signed-body");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1"],
                OnBeforeAuthHeaderCreation = request => request.Headers.TryAddWithoutValidation("X-Bound-Header", "hvalue"),
            };
            // Simulate a request-binding (SHR) caller: WithShrOptions stashes the SHR options in ExtraParameters.
            options.AcquireTokenOptions.ExtraParameters = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["SignedHttpRequestCreationParametersOptions"] = new object(),
            };

            // Act
            await downstreamApi.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, new ClaimsPrincipal(), CancellationToken.None);

            // Assert - the OnBefore-shaped request reached the provider before signing (Authorization not yet present),
            // and the Authorization header is created and attached to the final request.
            Assert.NotNull(authorizationHeaderProvider.CapturedRequest);
            Assert.True(authorizationHeaderProvider.CapturedRequest!.Headers.Contains("X-Bound-Header"));
            Assert.False(authorizationHeaderProvider.AuthorizationHeaderPresentWhenCaptured);
            Assert.True(httpRequestMessage.Headers.Contains("Authorization"));
        }

        [Theory]
        [InlineData("Authorization")]
        [InlineData("Cookie")]
        [InlineData("Host")]
        [InlineData("X-Original-URL")]
        [InlineData("X-MS-CLIENT-PRINCIPAL")]
        public async Task UpdateRequestAsync_ReservedExtraHeaderParameters_AreSkippedInFlowedRequestAsync(string reservedHeaderName)
        {
            // Arrange
            var authorizationHeaderProvider = new CapturingAuthorizationHeaderProvider();
            var downstreamApi = new DownstreamApi(
                authorizationHeaderProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://example.com/path");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1"],
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { reservedHeaderName, "caller-supplied-value" },
                    { "X-Allowed", "allowed-value" }
                }
            };

            // Act
            await downstreamApi.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, new ClaimsPrincipal(), CancellationToken.None);

            // Assert
            Assert.Same(httpRequestMessage, authorizationHeaderProvider.CapturedRequest);

            // Reserved names must not be flowed on the captured request, even in the new pre-signing position.
            Assert.False(
                authorizationHeaderProvider.CapturedRequest!.Headers.TryGetValues(reservedHeaderName, out var capturedValues)
                    && capturedValues.Any(v => v == "caller-supplied-value"),
                $"Reserved header '{reservedHeaderName}' from ExtraHeaderParameters should not be flowed to the authorization header provider.");

            // Non-reserved ExtraHeaderParameters entries should still flow through in the same call.
            Assert.True(authorizationHeaderProvider.CapturedRequest.Headers.Contains("X-Allowed"));

            // The final request must not contain a caller-supplied value for the reserved header either;
            // for Authorization specifically, the SDK-produced header is the only one that should be present.
            if (string.Equals(reservedHeaderName, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                var authorizationValues = httpRequestMessage.Headers.GetValues("Authorization").ToList();
                Assert.Single(authorizationValues);
                Assert.DoesNotContain("caller-supplied-value", authorizationValues[0], StringComparison.Ordinal);
            }
            else
            {
                Assert.False(
                    httpRequestMessage.Headers.TryGetValues(reservedHeaderName, out var finalValues)
                        && finalValues.Any(v => v == "caller-supplied-value"),
                    $"Reserved header '{reservedHeaderName}' from ExtraHeaderParameters should not be present on the final request.");
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]

        public async Task UpdateRequestAsync_WithScopes_AddsSamlAuthorizationHeaderToRequestAsync(bool appToken)
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1", "scope2"],
                BaseUrl = "https://localhost:44321/WeatherForecast"
            };
            var user = new ClaimsPrincipal();

            // Act
            await _inputSaml.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, appToken, user, CancellationToken.None);

            // Assert
            Assert.True(httpRequestMessage.Headers.Contains("Authorization"));
            Assert.Equal("http://schemas.microsoft.com/dsts/saml2-bearer ey", httpRequestMessage.Headers.GetValues("Authorization").FirstOrDefault());
            Assert.Equal("application/json", httpRequestMessage.Headers.Accept.Single().MediaType);
            Assert.Equal(options.AcquireTokenOptions.ExtraQueryParameters, DownstreamApi.CallerSDKDetails);
        }

        [Fact]
        public async Task UpdateRequestAsync_ExtraHeaderParameters_CallerProvidedAuthorization_IsIgnored()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                Scopes = ["scope1"],
                BaseUrl = "https://localhost:44321/WeatherForecast",
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { "Authorization", "Bearer caller-supplied" }
                }
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, new ClaimsPrincipal(), CancellationToken.None);

            // Assert
            Assert.Single(httpRequestMessage.Headers.GetValues("Authorization"));
            Assert.Equal("ey", httpRequestMessage.Headers.Authorization?.Parameter);
            Assert.Equal("Bearer", httpRequestMessage.Headers.Authorization?.Scheme);
        }

        [Theory]
        [InlineData("Authorization")]
        [InlineData("authorization")]
        [InlineData("Cookie")]
        [InlineData("Host")]
        [InlineData("X-Original-URL")]
        [InlineData("X-MS-CLIENT-PRINCIPAL")]
        [InlineData("X-MS-CLIENT-PRINCIPAL-ID")]
        [InlineData("X-MS-CLIENT-PRINCIPAL-NAME")]
        [InlineData("X-MS-CLIENT-PRINCIPAL-IDP")]
        public async Task UpdateRequestAsync_ExtraHeaderParameters_ReservedNames_AreIgnored(string headerName)
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { headerName, "caller-supplied-value" }
                }
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.False(httpRequestMessage.Headers.Contains(headerName));
        }

        [Theory]
        [InlineData("X-Forwarded-For")]
        [InlineData("X-Forwarded-Host")]
        [InlineData("X-Forwarded-Proto")]
        [InlineData("x-forwarded-for")]
        [InlineData("X-MS-TOKEN-AAD-ID-TOKEN")]
        [InlineData("X-MS-TOKEN-AAD-ACCESS-TOKEN")]
        [InlineData("x-ms-token-aad-refresh-token")]
        [InlineData("X-MS-TOKEN-EXAMPLE-ACCESS-TOKEN")]
        [InlineData("x-ms-token-example-refresh-token")]
        public async Task UpdateRequestAsync_ExtraHeaderParameters_ReservedPrefixes_AreIgnored(string headerName)
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { headerName, "caller-supplied-value" }
                }
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.False(httpRequestMessage.Headers.Contains(headerName));
        }

        [Fact]
        public async Task UpdateRequestAsync_ExtraHeaderParameters_DuplicateOfLibrarySetHeader_IsIgnored()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                AcceptHeader = "application/json",
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { "Accept", "text/xml" }
                }
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.Single(httpRequestMessage.Headers.Accept);
            Assert.Equal("application/json", httpRequestMessage.Headers.Accept.Single().MediaType);
        }

        [Fact]
        public async Task UpdateRequestAsync_ExtraHeaderParameters_AllowedHeader_IsForwarded()
        {
            // Arrange
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com");
            var content = new StringContent("test content");
            var options = new DownstreamApiOptions
            {
                ExtraHeaderParameters = new Dictionary<string, string>
                {
                    { "X-Custom-Tracking", "trace-id-123" }
                }
            };

            // Act
            await _input.UpdateRequestWithCertificateAsync(httpRequestMessage, content, options, false, null, CancellationToken.None);

            // Assert
            Assert.True(httpRequestMessage.Headers.Contains("X-Custom-Tracking"));
            Assert.Equal("trace-id-123", httpRequestMessage.Headers.GetValues("X-Custom-Tracking").Single());
        }

        [Fact]
        public void SerializeInput_ReturnsCorrectHttpContent()
        {
            // Arrange
            var options = new DownstreamApiOptions
            {
                Serializer = (obj) => new StringContent(JsonSerializer.Serialize(obj), Encoding.UTF8, "application/json")
            };

            // Act
            var result = DownstreamApi.SerializeInput(_input, options);

            // Assert
            Assert.NotNull(result);
            Assert.IsType<StringContent>(result);
            Assert.Equal("application/json", result.Headers.ContentType?.MediaType);
        }

        private readonly DownstreamApiOptions _options = new();

        [Fact]
        public void SerializeInput_WithHttpContent_ReturnsSameContent()
        {
            // Arrange
            var content = new StringContent("test");

            // Act
            var result = DownstreamApi.SerializeInput(content, _options);

            // Assert
            Assert.Equal(content, result);
        }

        [Fact]
        public async Task SerializeInput_WithSerializer_ReturnsSerializedContentAsync()
        {
            // Arrange
            var input = new Person();
            _options.Serializer = o => new StringContent("serialized");

            // Act
            var httpContent = DownstreamApi.SerializeInput(input, _options);
            var result = await httpContent?.ReadAsStringAsync()!;

            // Assert
            Assert.Equal("serialized", result);
        }

        [Fact]
        public async Task SerializeInput_WithStringAndContentType_ReturnsStringContentAsync()
        {
            // Arrange
            var input = "test";
            _options.ContentType = "text/plain";

            // Act
            var httpContent = DownstreamApi.SerializeInput(input, _options);
            var result = await httpContent?.ReadAsStringAsync()!;

            // Assert
            Assert.IsType<StringContent>(httpContent);
            Assert.Equal(input, result);
        }

        [Fact]
        public async Task SerializeInput_WithByteArray_ReturnsByteArrayContentAsync()
        {
            // Arrange
            var input = new byte[] { 1, 2, 3 };

            // Act
            var httpContent = DownstreamApi.SerializeInput(input, _options);
            var result = await httpContent?.ReadAsByteArrayAsync()!;

            // Assert
            Assert.IsType<ByteArrayContent>(httpContent);
            Assert.Equal(input, result);
        }

        [Fact]
        public async Task SerializeInput_WithStream_ReturnsStreamContentAsync()
        {
            // Arrange
            var input = new MemoryStream(Encoding.UTF8.GetBytes("test"));

            // Act
            var httpContent = DownstreamApi.SerializeInput(input, _options);
            var result = await httpContent?.ReadAsStreamAsync()!;

            // Assert
            Assert.IsType<StreamContent>(httpContent);
            Assert.Equal("test", await new StreamReader(result).ReadToEndAsync());
        }

        [Fact]
        public void SerializeInput_WithNull_ReturnsNull()
        {
            // Arrange
            object? input = null;

            // Act
            var result = DownstreamApi.SerializeInput(input, _options);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public async Task DeserializeOutput_ThrowsHttpRequestException_WhenResponseIsNotSuccessfulAsync()
        {
            // Arrange
            var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
            var options = new DownstreamApiOptions();

            // Act and Assert
            await Assert.ThrowsAsync<HttpRequestException>(() => DownstreamApi.DeserializeOutputAsync<HttpContent>(response, options));
        }

        [Fact]
        public async Task DeserializeOutput_ReturnsDefault_WhenContentIsNullAsync()
        {
            // Arrange
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = null
            };
            var options = new DownstreamApiOptions();

            // Act
            var result = await DownstreamApi.DeserializeOutputAsync<HttpContent>(response, options);

            // Assert
            Assert.Empty(result!.Headers);
        }

        [Fact]
        public async Task DeserializeOutput_ReturnsContent_WhenOutputTypeIsHttpContentAsync()
        {
            // Arrange
            var content = new StringContent("test");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content
            };
            var options = new DownstreamApiOptions();

            // Act
            var result = await DownstreamApi.DeserializeOutputAsync<HttpContent>(response, options);

            // Assert
            Assert.Equal(content, result);
        }

        [Fact]
        public async Task DeserializeOutput_ReturnsDeserializedContent_WhenDeserializerIsProvidedAsync()
        {
            // Arrange
            var content = new StringContent("{\"Name\":\"John\",\"Age\":30}", Encoding.UTF8, "application/json");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content
            };
            var options = new DownstreamApiOptions
            {
                Deserializer = c => JsonSerializer.Deserialize<Person>(c!.ReadAsStringAsync().Result)
            };

            // Act
            var result = await DownstreamApi.DeserializeOutputAsync<Person>(response, options);

            // Assert
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("John", result?.Name);
            Assert.Equal(30, result?.Age);
        }

        [Fact]
        public async Task DeserializeOutput_ReturnsDeserializedContentAsync()
        {
            // Arrange
            var content = new StringContent("{\"Name\":\"John\",\"Age\":30}", Encoding.UTF8, "application/json");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content
            };
            var options = new DownstreamApiOptions();

            // Act
            var result = await DownstreamApi.DeserializeOutputAsync<Person>(response, options);

            // Assert
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("John", result?.Name);
            Assert.Equal(30, result?.Age);
        }

#if NET8_0_OR_GREATER
        [Fact]
        public async Task SerializeInput_WithSerializer_ReturnsSerializedContent_WhenJsonTypeInfoProvidedAsync()
        {
            // Arrange
            var input = new Person();
            _options.Serializer = o => new StringContent("serialized");

            // Act
            var httpContent = DownstreamApi.SerializeInput(input, _options, CustomJsonContext.Default.Person);
            string result = await httpContent?.ReadAsStringAsync()!;

            // Assert
            Assert.Equal("serialized", result);
        }

        [Fact]
        public async Task DeserializeOutput_ReturnsDeserializedContent_WhenJsonTypeInfoProvidedAsync()
        {
            // Arrange
            var content = new StringContent("{\"Name\":\"John\",\"Age\":30}", Encoding.UTF8, "application/json");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content
            };
            var options = new DownstreamApiOptions();

            // Act
            var result = await DownstreamApi.DeserializeOutputAsync<Person>(response, options, CustomJsonContext.Default.Person);

            // Assert
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("John", result?.Name);
            Assert.Equal(30, result?.Age);
        }
#endif

        [Fact]
        public async Task DeserializeOutput_ThrowsNotSupportedException_WhenContentTypeIsNotSupportedAsync()
        {
            // Arrange
            var content = new StringContent("test", Encoding.UTF8, "application/xml");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content
            };
            var options = new DownstreamApiOptions();

            // Act and Assert
            await Assert.ThrowsAsync<NotSupportedException>(() => DownstreamApi.DeserializeOutputAsync<string>(response, options));
        }

        [Fact]
        public async Task ReadErrorResponseContentAsync_ReturnsFullContent_WhenContentLengthIsBelowThresholdAsync()
        {
            // Arrange
            var errorContent = "Error message";
            var response = new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(errorContent)
            };

            // Act
            var result = await DownstreamApi.ReadErrorResponseContentAsync(response);

            // Assert
            Assert.Equal(errorContent, result);
        }

        [Fact]
        public async Task ReadErrorResponseContentAsync_ReturnsTruncatedContent_WhenContentLengthExceedsThresholdAsync()
        {
            // Arrange
            var longErrorContent = new string('a', 5000); // 5000 characters, exceeds 4096 threshold
            var response = new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(longErrorContent)
            };

            // Act
            var result = await DownstreamApi.ReadErrorResponseContentAsync(response);

            // Assert
            // When Content-Length header is set and exceeds threshold, we get a message about the size
            Assert.True(
                result.Contains("[Error response too large:", StringComparison.Ordinal) ||
                result.EndsWith("... (truncated)", StringComparison.Ordinal),
                "Error response should be limited in size");
            Assert.True(result.Length <= 4096 + "... (truncated)".Length);
        }

        [Fact]
        public async Task ReadErrorResponseContentAsync_ReturnsMessage_WhenContentLengthHeaderExceedsThresholdAsync()
        {
            // Arrange
            var response = new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(new string('a', 5000))
            };
            // Ensure Content-Length header is set
            _ = response.Content.Headers.ContentLength;

            // Act
            var result = await DownstreamApi.ReadErrorResponseContentAsync(response);

            // Assert
            // When Content-Length is known and exceeds threshold, we should either skip reading or truncate
            Assert.NotNull(result);
            // Either we get the truncation message about size, or the actual content is truncated
            Assert.True(
                result.Contains("[Error response too large:", StringComparison.Ordinal) ||
                result.EndsWith("... (truncated)", StringComparison.Ordinal) ||
                result.Length <= 4096 + "... (truncated)".Length,
                "Error response should be limited in size");
        }

        [Fact]
        public void DownstreamApi_Constructor_WithBoundProvider_AcceptsIMsalMtlsHttpClientFactory()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var mockMtlsHttpClientFactory = Substitute.For<IHttpClientFactory, IMsalMtlsHttpClientFactory>();

            // Act & Assert - Should not throw
            var downstreamApi = new DownstreamApi(
                mockBoundProvider,
                _namedDownstreamApiOptions,
                mockMtlsHttpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            Assert.NotNull(downstreamApi);
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("Bearer", false)]
        [InlineData("mtls_pop", true)]
        [InlineData("Mtls_Pop", true)]
        [InlineData("MTLS_POP", true)]
        public async Task UpdateRequestAsync_WithAuthorizationHeaderBoundProvider_CallsCorrectInterface(string? ProtocolScheme, bool shouldCallAuthorizationHeaderProvider2)
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var testCertificate = Substitute.For<X509Certificate2>();

            var downstreamApi = new DownstreamApi(
                mockBoundProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var options = new DownstreamApiOptions
            {
                Scopes = new[] { "https://api.example.com/.default" },
            };

            if (ProtocolScheme != null)
            {
                options.ProtocolScheme = ProtocolScheme;
            }

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP test-token",
                BindingCertificate = testCertificate
            };

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IAuthorizationHeaderProvider)mockBoundProvider)
                .CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<AuthorizationHeaderProviderOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns("Bearer test-token");

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com");

            // Act
            var result = await downstreamApi.UpdateRequestWithCertificateAsync(
                httpRequestMessage,
                null,
                options,
                false,
                null,
                CancellationToken.None);

            // Assert
            if (shouldCallAuthorizationHeaderProvider2)
            {
                await ((IBoundAuthorizationHeaderProvider)mockBoundProvider).Received(1).CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

                await mockBoundProvider.DidNotReceive().CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

                Assert.NotNull(result.HeaderInfo);
                Assert.Equal("MTLS_POP test-token", result.HeaderInfo.AuthorizationHeaderValue);
                Assert.Equal(testCertificate, result.HeaderInfo.BindingCertificate);
                Assert.Equal("MTLS_POP test-token", httpRequestMessage.Headers.Authorization?.ToString());
            }
            else
            {
                await ((IBoundAuthorizationHeaderProvider)mockBoundProvider).DidNotReceive().CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

                await mockBoundProvider.Received(1).CreateAuthorizationHeaderAsync(
                    Arg.Any<IEnumerable<string>>(),
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>());

                Assert.Null(result.HeaderInfo);
                Assert.Equal("Bearer test-token", httpRequestMessage.Headers.Authorization?.ToString());
            }
        }

        [Fact]
        public async Task UpdateRequestAsync_WithRegularAuthorizationHeaderProvider_FallsBackCorrectly()
        {
            // Arrange - Using the existing regular provider from the constructor
            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com");
            var options = new DownstreamApiOptions
            {
                Scopes = new[] { "https://api.example.com/.default" }
            };

            // Act
            var result = await _input.UpdateRequestWithCertificateAsync(
                httpRequestMessage,
                null,
                options,
                false,
                null,
                CancellationToken.None);

            // Assert
            Assert.Null(result.HeaderInfo); // Regular provider doesn't return AuthorizationHeaderInformation
            Assert.Equal("Bearer ey", httpRequestMessage.Headers.Authorization?.ToString());
        }

        [Fact]
        public async Task CallApiInternalAsync_WithRegularAuthorizationHeaderProvider_UsesRegularHttpClientFactory()
        {
            // Arrange
            var mockHttpClientFactory = Substitute.For<IHttpClientFactory>();
            var mockHandler = new MockHttpMessageHandler()
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };
            var mockHttpClient = new HttpClient(mockHandler);

            mockHttpClientFactory.CreateClient(Arg.Any<string>()).Returns(mockHttpClient);

            var downstreamApi = new DownstreamApi(
                _authorizationHeaderProvider, // Regular provider
                _namedDownstreamApiOptions,
                mockHttpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com",
                Scopes = new[] { "https://api.example.com/.default" },
                HttpMethod = "GET"
            };

            // Act
            await downstreamApi.CallApiInternalAsync(null, options, false, null, null, CancellationToken.None);

            // Assert
            mockHttpClientFactory.Received(1).CreateClient(Arg.Any<string>());

            // Note: HttpClient is disposed by DownstreamApi, no manual disposal needed
        }

        [Fact]
        public async Task CallApiInternalAsync_WithAuthorizationHeaderBoundProviderAndWithBindingCertificate_UsesMtlsHttpClientFactory()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var mockMtlsHttpClientFactory = Substitute.For<IHttpClientFactory, IMsalHttpClientFactory, IMsalMtlsHttpClientFactory>();
            var testCertificate = CreateTestCertificate();

            var mockHandler = new MockHttpMessageHandler()
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };

            // Create HttpClient with our mock handler
            var mockMtlsHttpClient = new HttpClient(mockHandler);

            var downstreamApi = new DownstreamApi(
                mockBoundProvider,
                _namedDownstreamApiOptions,
                mockMtlsHttpClientFactory,
                _logger,
                _provider,
                (IMsalHttpClientFactory)mockMtlsHttpClientFactory);

            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com",
                Scopes = new[] { "https://api.example.com/.default" },
                HttpMethod = "GET",
                ProtocolScheme = "MTLS_POP"
            };

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP test-token",
                BindingCertificate = testCertificate
            };

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            // Setup mTLS HTTP client factory to return our pre-configured HttpClient
            ((IMsalMtlsHttpClientFactory)mockMtlsHttpClientFactory)
                .GetHttpClient(testCertificate)
                .Returns(mockMtlsHttpClient);

            // Act
            await downstreamApi.CallApiInternalAsync(null, options, false, null, null, CancellationToken.None);

            // Assert - Verify mTLS HTTP client factory was used
            var _ = ((IMsalMtlsHttpClientFactory)mockMtlsHttpClientFactory).Received(1).GetHttpClient(testCertificate);

            // Verify regular HTTP client factory was NOT used
            ((IHttpClientFactory)mockMtlsHttpClientFactory).DidNotReceive().CreateClient(Arg.Any<string>());
        }

        [Fact]
        public async Task CallApiInternalAsync_WithAuthorizationHeaderBoundProviderButWithoutBindingCertificate_UsesRegularHttpClientFactory()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var mockMtlsHttpClientFactory = Substitute.For<IHttpClientFactory, IMsalHttpClientFactory, IMsalMtlsHttpClientFactory>();

            var mockHandler = new MockHttpMessageHandler()
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };
            var mockRegularHttpClient = new HttpClient(mockHandler);

            var downstreamApi = new DownstreamApi(
                mockBoundProvider,
                _namedDownstreamApiOptions,
                mockMtlsHttpClientFactory,
                _logger,
                _provider,
                (IMsalHttpClientFactory)mockMtlsHttpClientFactory);

            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com",
                Scopes = new[] { "https://api.example.com/.default" },
                HttpMethod = "GET",
                ProtocolScheme = "MTLS_POP"
            };

            var authHeaderInfo = new AuthorizationHeaderInformation
            {
                AuthorizationHeaderValue = "MTLS_POP test-token",
                BindingCertificate = null // No binding certificate
            };

            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(authHeaderInfo);

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            // Setup regular HTTP client factory to return our mocked HttpClient
            ((IHttpClientFactory)mockMtlsHttpClientFactory)
                .CreateClient(Arg.Any<string>())
                .Returns(mockRegularHttpClient);

            // Act
            await downstreamApi.CallApiInternalAsync(null, options, false, null, null, CancellationToken.None);

            // Assert - Verify regular HTTP client factory was used
            ((IHttpClientFactory)mockMtlsHttpClientFactory).Received(1).CreateClient(Arg.Any<string>());

            // Verify mTLS HTTP client factory was NOT used
            ((IMsalMtlsHttpClientFactory)mockMtlsHttpClientFactory).DidNotReceive().GetHttpClient(Arg.Any<X509Certificate2>());

            // Note: HttpClient is disposed by DownstreamApi, no manual disposal needed
        }

        [Fact]
        public async Task CallApiInternalAsync_WithAuthorizationHeaderBoundProviderFailure_ThrowsException()
        {
            // Arrange
            var mockBoundProvider = Substitute.For<IAuthorizationHeaderProvider, IBoundAuthorizationHeaderProvider>();
            var mockHttpClientFactory = Substitute.For<IHttpClientFactory>();

            var downstreamApi = new DownstreamApi(
                mockBoundProvider,
                _namedDownstreamApiOptions,
                mockHttpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: _provider);

            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com",
                Scopes = new[] { "https://api.example.com/.default" },
                ProtocolScheme = "MTLS_POP"
            };

            // Mock authentication failure
            var mockResult = new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                new AuthorizationHeaderError("token_acquisition_failed", "Failed to acquire token"));

            ((IBoundAuthorizationHeaderProvider)mockBoundProvider)
                .CreateBoundAuthorizationHeaderAsync(
                    Arg.Any<DownstreamApiOptions>(),
                    Arg.Any<ClaimsPrincipal>(),
                    Arg.Any<CancellationToken>())
                .Returns(mockResult);

            // Act & Assert
            var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
                downstreamApi.CallApiInternalAsync(null, options, false, null, null, CancellationToken.None));

            Assert.Equal("Cannot acquire bound authorization header.", exception.Message);
        }

        [Fact]
        public async Task UpdateRequestWithCertificateAsync_WithMtlsProtocolScheme_DoesNotAddAuthorizationHeader()
        {
            // Arrange
            var mockCredentialsProvider = Substitute.For<ICredentialsProvider>();
            var testCertificate = CreateTestCertificate();
            var mockMtlsHttpClientFactory = Substitute.For<IHttpClientFactory, IMsalMtlsHttpClientFactory>();

            var credentialDescription = new CertificateDescription
            {
                Certificate = testCertificate,
                SourceType = CertificateSource.Certificate
            };

            mockCredentialsProvider
                .GetCredentialAsync(
                    Arg.Any<CredentialSourceLoaderParameters?>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CredentialDescription?>(credentialDescription));

            var downstreamApi = new DownstreamApi(
                new ThrowingAuthorizationHeaderProvider(),
                _namedDownstreamApiOptions,
                mockMtlsHttpClientFactory,
                _logger,
                mockCredentialsProvider,
                (IMsalHttpClientFactory)mockMtlsHttpClientFactory);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com");
            var options = new DownstreamApiOptions
            {
                ProtocolScheme = "MTLS" // mTLS-only path
            };

            // Act
            var (headerInfo, mtlsCred) = await downstreamApi.UpdateRequestWithCertificateAsync(
                httpRequestMessage,
                null,
                options,
                false,
                null,
                CancellationToken.None);

            // Assert - No authorization header should be added
            Assert.False(httpRequestMessage.Headers.Contains("Authorization"));
            Assert.NotNull(headerInfo);
            Assert.Null(headerInfo.AuthorizationHeaderValue); // No auth header value
            Assert.Equal(testCertificate, headerInfo.BindingCertificate); // But certificate is present
            Assert.Equal(credentialDescription, mtlsCred);
        }

        [Fact]
        public async Task UpdateRequestWithCertificateAsync_WithMtlsProtocolScheme_ThrowsWhenNoCredentialsProvider()
        {
            // Arrange
            var downstreamApi = new DownstreamApi(
                _authorizationHeaderProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                msalHttpClientFactory: null,
                credentialsProvider: null!); // No credentials provider

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com");
            var options = new DownstreamApiOptions
            {
                ProtocolScheme = "MTLS"
            };

            // Act & Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                downstreamApi.UpdateRequestWithCertificateAsync(
                    httpRequestMessage,
                    null,
                    options,
                    false,
                    null,
                    CancellationToken.None));

            Assert.Contains("mTLS authentication requires a Credentials Provider", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task UpdateRequestWithCertificateAsync_WithMtlsProtocolScheme_ThrowsWhenNoCertificate()
        {
            // Arrange
            var mockCredentialsProvider = Substitute.For<ICredentialsProvider>();

            // Return a credential description without a certificate
            var credentialDescription = new CertificateDescription
            {
                Certificate = null, // No certificate
                SourceType = CertificateSource.Certificate
            };

            mockCredentialsProvider
                .GetCredentialAsync(
                    Arg.Any<CredentialSourceLoaderParameters?>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CredentialDescription?>(credentialDescription));

            var downstreamApi = new DownstreamApi(
                _authorizationHeaderProvider,
                _namedDownstreamApiOptions,
                _httpClientFactory,
                _logger,
                mockCredentialsProvider,
                msalHttpClientFactory: null);

            var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com");
            var options = new DownstreamApiOptions
            {
                ProtocolScheme = "MTLS"
            };

            // Act & Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                downstreamApi.UpdateRequestWithCertificateAsync(
                    httpRequestMessage,
                    null,
                    options,
                    false,
                    null,
                    CancellationToken.None));

            Assert.Contains("mTLS authentication requires a certificate", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task CallApiInternalAsync_WithMtlsProtocolScheme_UsesMtlsHttpClientFactory()
        {
            // Arrange
            var mockCredentialsProvider = Substitute.For<ICredentialsProvider>();
            var mockMtlsHttpClientFactory = Substitute.For<IHttpClientFactory, IMsalMtlsHttpClientFactory>();
            var testCertificate = CreateTestCertificate();

            var credentialDescription = new CertificateDescription
            {
                Certificate = testCertificate,
                SourceType = CertificateSource.Certificate
            };

            mockCredentialsProvider
                .GetCredentialAsync(
                    Arg.Any<CredentialSourceLoaderParameters?>(),
                    Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<CredentialDescription?>(credentialDescription));

            var mockHandler = new MockHttpMessageHandler()
            {
                ExpectedMethod = HttpMethod.Get,
                ResponseMessage = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\": \"success\"}")
                }
            };

            var mockMtlsHttpClient = new HttpClient(mockHandler);

            ((IMsalMtlsHttpClientFactory)mockMtlsHttpClientFactory)
                .GetHttpClient(testCertificate)
                .Returns(mockMtlsHttpClient);

            var downstreamApi = new DownstreamApi(
                new ThrowingAuthorizationHeaderProvider(),
                _namedDownstreamApiOptions,
                mockMtlsHttpClientFactory,
                _logger,
                mockCredentialsProvider,
                (IMsalHttpClientFactory)mockMtlsHttpClientFactory);

            var options = new DownstreamApiOptions
            {
                BaseUrl = "https://api.example.com",
                HttpMethod = "GET",
                ProtocolScheme = "MTLS" // mTLS-only path, no scopes
            };

            // Act
            var response = await downstreamApi.CallApiInternalAsync(null, options, false, null, null, CancellationToken.None);

            // Assert
            Assert.NotNull(response);
            Assert.True(response.IsSuccessStatusCode);

            // Verify mTLS HTTP client factory was used
            var _ = ((IMsalMtlsHttpClientFactory)mockMtlsHttpClientFactory).Received(1).GetHttpClient(testCertificate);

            // Verify regular HTTP client factory was NOT used
            ((IHttpClientFactory)mockMtlsHttpClientFactory).DidNotReceive().CreateClient(Arg.Any<string>());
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
            // Create a simple test certificate for mocking purposes
            // We don't need a real certificate with private key for HTTP client factory testing
            var bytes = Convert.FromBase64String(TestConstants.CertificateX5c);

#if NET9_0_OR_GREATER
            // Use the new X509CertificateLoader for .NET 9.0+
            return X509CertificateLoader.LoadCertificate(bytes);
#else
            // Use the legacy constructor for older frameworks
#pragma warning disable SYSLIB0057 // Type or member is obsolete
            return new X509Certificate2(bytes);
#pragma warning restore SYSLIB0057 // Type or member is obsolete
#endif
        }
    }

    public class Person
    {
        public string? Name { get; set; }
        public int? Age { get; set; }
    }

    [JsonSerializable(typeof(Person))]
    internal partial class CustomJsonContext : JsonSerializerContext
    {
    }

    public class MyMonitor : IOptionsMonitor<DownstreamApiOptions>
    {
        public DownstreamApiOptions CurrentValue => new DownstreamApiOptions();

        public DownstreamApiOptions Get(string? name)
        {
            return new DownstreamApiOptions();
        }

        public DownstreamApiOptions Get(string name, string key)
        {
            return new DownstreamApiOptions();
        }

        public IDisposable OnChange(Action<DownstreamApiOptions, string> listener)
        {
            throw new NotImplementedException();
        }
    }

    public class MyAuthorizationHeaderProvider : IAuthorizationHeaderProvider
    {
        public Task<string> CreateAuthorizationHeaderForAppAsync(string scopes, AuthorizationHeaderProviderOptions? downstreamApiOptions = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("Bearer ey");
        }

        public Task<string> CreateAuthorizationHeaderForUserAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("Bearer ey");
        }

        public Task<string> CreateAuthorizationHeaderAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("Bearer ey");
        }
    }

    public class CapturingAuthorizationHeaderProvider : IAuthorizationHeaderProvider
    {
        public HttpRequestMessage? CapturedRequest { get; private set; }

        public bool AuthorizationHeaderPresentWhenCaptured { get; private set; }

        public Task<string> CreateAuthorizationHeaderForAppAsync(string scopes, AuthorizationHeaderProviderOptions? downstreamApiOptions = null, CancellationToken cancellationToken = default)
        {
            CaptureRequest(downstreamApiOptions);
            return Task.FromResult("******");
        }

        public Task<string> CreateAuthorizationHeaderForUserAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            CaptureRequest(authorizationHeaderProviderOptions);
            return Task.FromResult("******");
        }

        public Task<string> CreateAuthorizationHeaderAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            CaptureRequest(authorizationHeaderProviderOptions);
            return Task.FromResult("******");
        }

        private void CaptureRequest(AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions)
        {
            CapturedRequest = authorizationHeaderProviderOptions?.AcquireTokenOptions.GetHttpRequestMessage();
            AuthorizationHeaderPresentWhenCaptured = CapturedRequest?.Headers.Contains("Authorization") == true;
        }
    }

    public class MySamlAuthorizationHeaderProvider : IAuthorizationHeaderProvider
    {
        public Task<string> CreateAuthorizationHeaderForAppAsync(string scopes, AuthorizationHeaderProviderOptions? downstreamApiOptions = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("http://schemas.microsoft.com/dsts/saml2-bearer ey");
        }

        public Task<string> CreateAuthorizationHeaderForUserAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("http://schemas.microsoft.com/dsts/saml2-bearer ey");
        }

        public Task<string> CreateAuthorizationHeaderAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult("http://schemas.microsoft.com/dsts/saml2-bearer ey");
        }
    }

    public class ThrowingAuthorizationHeaderProvider : IAuthorizationHeaderProvider
    {
        public Task<string> CreateAuthorizationHeaderAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? options = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<string> CreateAuthorizationHeaderForAppAsync(string scopes, AuthorizationHeaderProviderOptions? downstreamApiOptions = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<string> CreateAuthorizationHeaderForUserAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
