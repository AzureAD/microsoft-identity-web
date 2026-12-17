// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.Test
{
    using Xunit;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Identity.Web;
    using Microsoft.Identity.Abstractions;
    using System.Security.Claims;
    using Microsoft.Identity.Client;
    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Options;
    using System.Net.Http;

    namespace DownstreamApiTests
    {

        public class DownstreamApiTests
        {
            [Fact]
            public void RegisterDownstreamApi_WhenTokenAcquisitionServiceIsNull_AddsScopedDownstreamApi()
            {
                // Arrange
                var services = new ServiceCollection();

                // Act
                DownstreamApiExtensions.RegisterDownstreamApi(services);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Scoped, downstreamApi.Lifetime);
            }

            [Fact]
            public void RegisterDownstreamApi_WhenTokenAcquisitionServiceIsNotNullAndDownstreamApiIsNull_AddsDownstreamApiWithSameLifetime()
            {
                // Arrange
                var services = new ServiceCollection();
                services.AddSingleton<ITokenAcquisition, TokenAcquisitionTest>();

                // Act
                DownstreamApiExtensions.RegisterDownstreamApi(services);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Singleton, downstreamApi.Lifetime);
            }

            [Fact]
            public void RegisterDownstreamApi_WhenTokenAcquisitionServiceIsNotNullAndDownstreamApiIsNotNullAndLifetimesAreDifferent_ReplacesDownstreamApiWithSameLifetime()
            {
                // Arrange
                var services = new ServiceCollection();
                services.AddSingleton<ITokenAcquisition, TokenAcquisitionTest>();
                services.AddScoped<IDownstreamApi, DownstreamApi>();

                // Act
                DownstreamApiExtensions.RegisterDownstreamApi(services);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Singleton, downstreamApi.Lifetime);
            }

            [Fact]
            public void RegisterDownstreamApi_WhenTokenAcquisitionServiceIsNotNullAndDownstreamApiIsNotNullAndLifetimesAreSame_DoesNotChangeDownstreamApi()
            {
                // Arrange
                var services = new ServiceCollection();
                services.AddSingleton<ITokenAcquisition, TokenAcquisitionTest>();
                services.AddSingleton<IDownstreamApi, DownstreamApi>();

                // Act
                DownstreamApiExtensions.RegisterDownstreamApi(services);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Singleton, downstreamApi.Lifetime);
            }

            [Fact]
            public void AddDownstreamApiWithLifetime_WhenLifetimeIsSingleton_AddsSingletonDownstreamApi()
            {
                // Arrange
                var services = new ServiceCollection();

                // Act
                DownstreamApiExtensions.AddDownstreamApiWithLifetime(services, ServiceLifetime.Singleton);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Singleton, downstreamApi.Lifetime);
            }

            [Fact]
            public void AddDownstreamApiWithLifetime_WhenLifetimeIsScoped_AddsScopedDownstreamApi()
            {
                // Arrange
                var services = new ServiceCollection();

                // Act
                DownstreamApiExtensions.AddDownstreamApiWithLifetime(services, ServiceLifetime.Scoped);

                // Assert
                var downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));
                Assert.NotNull(downstreamApi);
                Assert.Equal(ServiceLifetime.Scoped, downstreamApi.Lifetime);
            }

            [Fact]
            public void AddDownstreamApis_WithDictionary_ConfiguresNamedOptions()
            {
                // Arrange
                var services = new ServiceCollection();
                Func<object?, HttpContent?> serializer = _ => null;
                Func<HttpContent?, object?> deserializer = _ => null;
                var apis = new Dictionary<string, DownstreamApiOptions>
                {
                    ["Graph"] = new DownstreamApiOptions
                    {
                        BaseUrl = "https://graph.microsoft.com/v1.0",
                        RelativePath = "me",
                        HttpMethod = "POST",
                        Scopes = ["User.Read"],
                        RequestAppToken = true,
                        ProtocolScheme = "Pop",
                        AcceptHeader = "application/xml",
                        ContentType = "text/plain",
                        Serializer = serializer,
                        Deserializer = deserializer,
                        ExtraHeaderParameters = new Dictionary<string, string> { ["x-header"] = "header" },
                        ExtraQueryParameters = new Dictionary<string, string> { ["q"] = "query" },
                        AcquireTokenOptions = new AcquireTokenOptions { Tenant = "contoso.onmicrosoft.com" },
                    },
                    ["MyApi"] = new DownstreamApiOptions
                    {
                        BaseUrl = "https://myapi.contoso.com",
                        Scopes = ["api://myapi/.default"],
                    },
                };

                // Act
                services.AddDownstreamApis(apis);
                using ServiceProvider provider = services.BuildServiceProvider();
                var optionsMonitor = provider.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>();
                DownstreamApiOptions graph = optionsMonitor.Get("Graph");
                DownstreamApiOptions myApi = optionsMonitor.Get("MyApi");

                // Assert
                Assert.Equal("https://graph.microsoft.com/v1.0", graph.BaseUrl);
                Assert.Equal("me", graph.RelativePath);
                Assert.Equal("POST", graph.HttpMethod);
                Assert.Equal(["User.Read"], graph.Scopes);
                Assert.True(graph.RequestAppToken);
                Assert.Equal("Pop", graph.ProtocolScheme);
                Assert.Equal("application/xml", graph.AcceptHeader);
                Assert.Equal("text/plain", graph.ContentType);
                Assert.Same(serializer, graph.Serializer);
                Assert.Same(deserializer, graph.Deserializer);
                Assert.Equal("header", graph.ExtraHeaderParameters!["x-header"]);
                Assert.Equal("query", graph.ExtraQueryParameters!["q"]);
                Assert.Equal("contoso.onmicrosoft.com", graph.AcquireTokenOptions.Tenant);

                Assert.Equal("https://myapi.contoso.com", myApi.BaseUrl);
                Assert.Equal(["api://myapi/.default"], myApi.Scopes);

                Assert.Contains(services, s => s.ServiceType == typeof(IDownstreamApi));
            }

            [Fact]
            public void AddDownstreamApis_WithDictionary_IsNotAffectedByLaterChangesToTheSource()
            {
                // Arrange
                var services = new ServiceCollection();
                string[] scopes = ["scope.before"];
                var source = new DownstreamApiOptions
                {
                    BaseUrl = "https://before.contoso.com",
                    Scopes = scopes,
                    ExtraHeaderParameters = new Dictionary<string, string> { ["x-header"] = "before" },
                };
                var apis = new Dictionary<string, DownstreamApiOptions> { ["MyApi"] = source };

                // Act
                services.AddDownstreamApis(apis);
                source.BaseUrl = "https://after.contoso.com";
                scopes[0] = "scope.after";
                source.ExtraHeaderParameters!["x-header"] = "after";
                apis["Other"] = new DownstreamApiOptions();

                using ServiceProvider provider = services.BuildServiceProvider();
                DownstreamApiOptions options = provider.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>().Get("MyApi");

                // Assert
                Assert.Equal("https://before.contoso.com", options.BaseUrl);
                Assert.Equal(["scope.before"], options.Scopes);
                Assert.Equal("before", options.ExtraHeaderParameters!["x-header"]);
            }

            [Fact]
            public void AddDownstreamApis_WithEmptyDictionary_RegistersDownstreamApi()
            {
                // Arrange
                var services = new ServiceCollection();

                // Act
                services.AddDownstreamApis(new Dictionary<string, DownstreamApiOptions>());

                // Assert
                Assert.Contains(services, s => s.ServiceType == typeof(IDownstreamApi));
            }

            [Fact]
            public void AddDownstreamApis_WithNullDictionary_Throws()
            {
                var services = new ServiceCollection();

                Assert.Throws<ArgumentNullException>(() => services.AddDownstreamApis((IDictionary<string, DownstreamApiOptions>)null!));
            }

            [Fact]
            public void AddDownstreamApis_WithNullEntry_Throws()
            {
                var services = new ServiceCollection();
                var apis = new Dictionary<string, DownstreamApiOptions> { ["MyApi"] = null! };

                var exception = Assert.Throws<ArgumentException>(() => services.AddDownstreamApis(apis));
                Assert.Contains("MyApi", exception.Message, StringComparison.Ordinal);
            }

            class TokenAcquisitionTest : ITokenAcquisition
            {
                public Task<string> GetAccessTokenForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
                {
                    throw new NotImplementedException();
                }

                public Task<string> GetAccessTokenForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
                {
                    throw new NotImplementedException();
                }

                public Task<AuthenticationResult> GetAuthenticationResultForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
                {
                    throw new NotImplementedException();
                }

                public Task<AuthenticationResult> GetAuthenticationResultForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
                {
                    throw new NotImplementedException();
                }

                public string GetEffectiveAuthenticationScheme(string? authenticationScheme)
                {
                    throw new NotImplementedException();
                }

                public void ReplyForbiddenWithWwwAuthenticateHeader(IEnumerable<string> scopes, MsalUiRequiredException msalServiceException, string? authenticationScheme, HttpResponse? httpResponse = null)
                {
                    throw new NotImplementedException();
                }

                public Task ReplyForbiddenWithWwwAuthenticateHeaderAsync(IEnumerable<string> scopes, MsalUiRequiredException msalServiceException, HttpResponse? httpResponse = null)
                {
                    throw new NotImplementedException();
                }
            }

        }
    }
}
