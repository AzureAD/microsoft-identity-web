// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Identity.Abstractions;
using Microsoft.Kiota.Abstractions;

namespace Microsoft.Identity.Web.Test.Integration
{

    /// <summary>
    /// This is a compilation test only. It is not meant to be run.
    /// </summary>
    public class GraphServiceClientTests
    {
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
#pragma warning disable CS0649 // Field 'GraphServiceClientTests._authorizationHeaderProvider' is never assigned to, and will always have its default value null
        readonly IAuthorizationHeaderProvider _authorizationHeaderProvider;
#pragma warning restore CS0649 // Field 'GraphServiceClientTests._authorizationHeaderProvider' is never assigned to, and will always have its default value null
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

#pragma warning disable IDE0051 // Remove unused private members
        async Task TestAsync()
#pragma warning restore IDE0051 // Remove unused private members
        {
            GraphServiceClient graphServiceClient = new(new GraphAuthenticationProvider(_authorizationHeaderProvider, new GraphServiceClientOptions()));

            User? me = await graphServiceClient.Me.GetAsync(r =>
            {
                r.Options.WithAuthenticationOptions(o =>
                {
                    o.Scopes = new string[] { "user.read" };
                    o.RequestAppToken = true;
                    o.ProtocolScheme = "Pop";
                    o.AcquireTokenOptions.Claims = "claims";
                    o.AcquireTokenOptions.PopPublicKey = "";
                    o.AcquireTokenOptions.CorrelationId = Guid.NewGuid();
                    o.AcquireTokenOptions.UserFlow = "susi";
                    o.AcquireTokenOptions.AuthenticationOptionsName = "JwtBearer";
                    o.AcquireTokenOptions.Tenant = "TenantId";
                });
            }
            );

            MailFolderCollectionResponse? mailFolders = await graphServiceClient.Me.MailFolders.GetAsync(r =>
            {
                r.Options.WithAuthenticationOptions(o =>
                {
                    // Specify scopes for the request
                    o.Scopes = new string[] { "Mail.Read" };

                    // Specify the ASP.NET Core authentication scheme if needed (in the case
                    // of multiple authentication schemes)
                    // o.AuthenticationOptionsName = JwtBearerDefaults.AuthenticationScheme;
                });
            });

            int? appsInTenant = await graphServiceClient.Applications.Count.GetAsync(r =>
            {
                r.Options.WithAuthenticationOptions(o =>
                {
                    // It's an app permission. Requires an app token
                    o.RequestAppToken = true;
                });
            });
        }

        [Fact]
        public async Task AuthenticateRequestAsync_NonGraphUri_DoesNotSetAuthZHeaderAsync()
        {
            // arrange
            RequestInformation request = new()
            {
                URI = new Uri("http://www.contoso.com/")
            };

            GraphAuthenticationProvider graphAuthenticationProvider = new(_authorizationHeaderProvider, new GraphServiceClientOptions());

            // act
            await graphAuthenticationProvider.AuthenticateRequestAsync(request);

            // assert
            Assert.False(request.Headers.ContainsKey("Authorization"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AuthenticateRequestAsync_HttpGraphUri_DoesNotRequestOrSetAuthZHeaderAsync(bool requestHasAuthorizationHeader)
        {
            // Arrange
            var authorizationHeaderProvider = new RecordingAuthorizationHeaderProvider();
            RequestInformation request = new()
            {
                URI = new Uri("http://graph.microsoft.com/v1.0/me"),
                HttpMethod = Method.GET
            };
            if (requestHasAuthorizationHeader)
            {
                request.Headers.Add("Authorization", "Bearer existing-token");
            }
            GraphAuthenticationProvider graphAuthenticationProvider = new(authorizationHeaderProvider, new GraphServiceClientOptions());

            // Act
            await graphAuthenticationProvider.AuthenticateRequestAsync(request);

            // Assert
            Assert.Equal(0, authorizationHeaderProvider.CallCount);
            Assert.False(request.Headers.ContainsKey("Authorization"));
        }

        [Theory]
        [InlineData("graph.microsoft.com")]
        [InlineData("graph.microsoft.us")]
        [InlineData("dod-graph.microsoft.us")]
        [InlineData("graph.microsoft.de")]
        [InlineData("microsoftgraph.chinacloudapi.cn")]
        [InlineData("canary.graph.microsoft.com")]
        [InlineData("graph.microsoft-ppe.com")]
        public async Task AuthenticateRequestAsync_AllowedGraphHost_SetsAuthZHeaderOnlyOverHttpsAsync(string host)
        {
            // Arrange
            var authorizationHeaderProvider = new RecordingAuthorizationHeaderProvider();
            RequestInformation httpsRequest = new()
            {
                URI = new Uri($"https://{host}/v1.0/me"),
                HttpMethod = Method.GET
            };
            RequestInformation httpRequest = new()
            {
                URI = new Uri($"http://{host}/v1.0/me"),
                HttpMethod = Method.GET
            };
            GraphAuthenticationProvider graphAuthenticationProvider = new(authorizationHeaderProvider, new GraphServiceClientOptions());

            // Act
            await graphAuthenticationProvider.AuthenticateRequestAsync(httpsRequest);
            await graphAuthenticationProvider.AuthenticateRequestAsync(httpRequest);

            // Assert
            Assert.Equal(1, authorizationHeaderProvider.CallCount);
            Assert.Equal("Bearer token", Assert.Single(httpsRequest.Headers["Authorization"]));
            Assert.False(httpRequest.Headers.ContainsKey("Authorization"));
        }

        [Fact]
        public async Task GraphServiceClient_RawGraphUrl_SendsAuthZHeaderOnlyOverHttpsAsync()
        {
            // Arrange
            var authorizationHeaderProvider = new RecordingAuthorizationHeaderProvider();
            using var httpMessageHandler = new RecordingHttpMessageHandler();
            using var httpClient = new HttpClient(httpMessageHandler);
            GraphServiceClient graphServiceClient = new(
                httpClient,
                new GraphAuthenticationProvider(authorizationHeaderProvider, new GraphServiceClientOptions()));

            // Act
            await graphServiceClient.Me.WithUrl("http://graph.microsoft.com/v1.0/me").GetAsync();
            await graphServiceClient.Me.WithUrl("https://graph.microsoft.com/v1.0/me").GetAsync();

            // Assert
            Assert.Equal(1, authorizationHeaderProvider.CallCount);
            Assert.Collection(
                httpMessageHandler.SentRequests,
                sentRequest =>
                {
                    Assert.Equal(new Uri("http://graph.microsoft.com/v1.0/me"), sentRequest.RequestUri);
                    Assert.Null(sentRequest.Authorization);
                },
                sentRequest =>
                {
                    Assert.Equal(new Uri("https://graph.microsoft.com/v1.0/me"), sentRequest.RequestUri);
                    Assert.Equal("Bearer token", sentRequest.Authorization);
                });
        }

        private sealed class RecordingHttpMessageHandler : HttpMessageHandler
        {
            public List<(Uri? RequestUri, string? Authorization)> SentRequests { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                SentRequests.Add((request.RequestUri, request.Headers.Authorization?.ToString()));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                });
            }
        }

        private sealed class RecordingAuthorizationHeaderProvider : IAuthorizationHeaderProvider
        {
            public int CallCount { get; private set; }

            public Task<string> CreateAuthorizationHeaderAsync(
                IEnumerable<string> scopes,
                AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null,
                ClaimsPrincipal? claimsPrincipal = null,
                CancellationToken cancellationToken = default)
            {
                CallCount++;
                return Task.FromResult("Bearer token");
            }

            public Task<string> CreateAuthorizationHeaderForAppAsync(
                string scopes,
                AuthorizationHeaderProviderOptions? downstreamApiOptions = null,
                CancellationToken cancellationToken = default)
            {
                throw new NotImplementedException();
            }

            public Task<string> CreateAuthorizationHeaderForUserAsync(
                IEnumerable<string> scopes,
                AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null,
                ClaimsPrincipal? claimsPrincipal = null,
                CancellationToken cancellationToken = default)
            {
                throw new NotImplementedException();
            }
        }
    }
}
