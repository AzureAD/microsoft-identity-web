// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web.Policy;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test;

public class InboundValidationPolicyTests
{
#if NET10_0_OR_GREATER
    [Theory]
    [InlineData("AzureAd")]
    [InlineData("Custom")]
    public void ConfigurationRegistersManagedBearerServices(string sectionName)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""
            {
              "{{sectionName}}": {
                "Instance": "https://login.microsoftonline.us/",
                "TenantId": "tenant",
                "ClientId": "native-api",
                "Audiences": ["api://native-api"],
                "Protocols": {
                  "Bearer": {
                    "TokenTypes": {
                      "AccessToken": { "AppToken": true, "UserToken": true }
                    }
                  }
                }
              }
            }
            """);

        // Act
        using ServiceProvider provider = CreateProvider(configuration, out var policies, sectionName);
        using IServiceScope scope = provider.CreateScope();
        InboundValidationPolicy policy = Assert.Single(policies);
        JwtBearerOptions jwt = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(policy.Scheme);
        var application = provider.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();

        // Assert
        Assert.Equal("https://login.microsoftonline.us/tenant/v2.0", jwt.Authority);
        Assert.NotNull(jwt.ConfigurationManager);
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthenticationHandlerProvider>());
        Assert.False(jwt.MapInboundClaims);
        Assert.True(jwt.RequireHttpsMetadata);
        Assert.Null(jwt.TokenValidationParameters.AudienceValidator);
        Assert.Equal(new[] { "api://native-api" }, jwt.TokenValidationParameters.ValidAudiences);
        Assert.DoesNotContain("native-api", jwt.TokenValidationParameters.ValidAudiences!);
        Assert.False(jwt.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience);
        Assert.False(jwt.TokenValidationParameters.IgnoreCaseWhenValidatingAudience);
        Assert.True(jwt.TokenValidationParameters.RequireSignedTokens);
        Assert.True(jwt.TokenValidationParameters.ValidateIssuerSigningKey);
        Assert.True(jwt.TokenValidationParameters.ValidateIssuer);
        Assert.True(jwt.TokenValidationParameters.ValidateAudience);
        Assert.True(jwt.TokenValidationParameters.ValidateLifetime);
        Assert.True(jwt.TokenValidationParameters.RequireExpirationTime);
        Assert.Equal(TokenValidationParameters.DefaultClockSkew, jwt.TokenValidationParameters.ClockSkew);
        Assert.Equal("roles", jwt.TokenValidationParameters.RoleClaimType);
        Assert.NotNull(jwt.TokenValidationParameters.IssuerValidator);
        Assert.True(application.Get(policy.Scheme).AllowWebApiToBeAuthorizedByACL);
        Assert.Null(application.CurrentValue.ClientCredentials);
        Assert.True(policy.AllowAppTokens);
        Assert.True(policy.AllowUserTokens);
    }

    [Fact]
    public void PoliciesInheritTrustAndRegisterIndependentNamedOptions()
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration("""
            {
              "AzureAd": {
                "ClientId": "root-client",
                "Instance": "https://login.microsoftonline.com/",
                "TenantId": "tenant",
                "Audiences": ["root-audience"],
                "ValidTenantIds": ["root-tenant"],
                "ValidApplicationIds": ["root-caller"],
                "AllowAudienceTrailingSlashes": true,
                "Protocols": {
                  "Bearer": {
                    "TokenTypes": { "AccessToken": { "AppToken": true, "UserToken": true } }
                  }
                },
                "InboundPolicies": [
                  {
                    "Label": "user-policy",
                    "ClientId": "policy-client",
                    "TenantId": "policy-tenant",
                    "Audiences": ["policy-audience"],
                    "ValidTenantIds": ["restricted-tenant"],
                    "AllowAudienceTrailingSlashes": false,
                    "Protocols": {
                      "Bearer": {
                        "TokenTypes": { "AccessToken": { "UserToken": true } }
                      }
                    }
                  },
                  {
                    "Label": "other-policy",
                    "Authority": "https://login.microsoftonline.us/other/v2.0",
                    "Audience": "other-audience",
                    "AllowAudienceCaseInsensitivity": true
                  }
                ]
              }
            }
            """);

        // Act
        using ServiceProvider provider = CreateProvider(configuration, out var policies);
        var monitor = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
        InboundValidationPolicy user = policies[0];
        InboundValidationPolicy other = policies[1];
        JwtBearerOptions userJwt = monitor.Get(user.Scheme);
        JwtBearerOptions otherJwt = monitor.Get(other.Scheme);
        var applications = provider.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();

        // Assert
        Assert.Equal(2, policies.Count);
        Assert.Equal("user-policy", user.Label);
        Assert.Equal("https://login.microsoftonline.com/policy-tenant/v2.0", userJwt.Authority);
        Assert.Equal(new[] { "policy-audience", "root-audience" }, userJwt.TokenValidationParameters.ValidAudiences);
        Assert.Equal(new[] { "restricted-tenant" }, user.ValidTenantIds);
        Assert.Equal(new[] { "root-caller" }, user.ValidApplicationIds);
        Assert.False(user.AllowAppTokens);
        Assert.True(user.AllowUserTokens);
        Assert.False(userJwt.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience);
        Assert.Equal("https://login.microsoftonline.us/other/v2.0", otherJwt.Authority);
        Assert.Equal(new[] { "root-tenant" }, other.ValidTenantIds);
        Assert.True(other.AllowAppTokens);
        Assert.True(other.AllowUserTokens);
        Assert.True(otherJwt.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience);
        Assert.True(otherJwt.TokenValidationParameters.IgnoreCaseWhenValidatingAudience);
        Assert.NotSame(userJwt.TokenValidationParameters, otherJwt.TokenValidationParameters);
        Assert.Same(userJwt.Backchannel, otherJwt.Backchannel);
        Assert.Equal("root-client", applications.CurrentValue.ClientId);
        Assert.Equal("policy-client", applications.Get(user.Scheme).ClientId);
    }

    [Fact]
    public void MissingAudiencesDoNotImplicitlyTrustClientId()
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration("""
            {
              "AzureAd": {
                "Authority": "https://login.microsoftonline.com/tenant/v2.0",
                "ClientId": "not-an-audience"
              }
            }
            """);

        // Act
        using ServiceProvider provider = CreateProvider(configuration, out var policies);
        InboundValidationPolicy policy = Assert.Single(policies);
        JwtBearerOptions jwt = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(policy.Scheme);

        // Assert
        Assert.Empty(jwt.TokenValidationParameters.ValidAudiences!);
        Assert.Null(jwt.TokenValidationParameters.AudienceValidator);
        Assert.True(policy.AllowAppTokens);
        Assert.True(policy.AllowUserTokens);
    }

    [Fact]
    public void PoliciesCanSupplyAllIdentitySettingsWithoutRootCredentials()
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration("""
            {
              "AzureAd": {
                "InboundPolicies": [
                  {
                    "Label": "standalone",
                    "ClientId": "native-api",
                    "Authority": "https://login.microsoftonline.com/tenant/v2.0",
                    "Audiences": ["native-audience"]
                  }
                ]
              }
            }
            """);

        // Act
        using ServiceProvider provider = CreateProvider(configuration, out var policies);
        InboundValidationPolicy policy = Assert.Single(policies);
        JwtBearerOptions jwt = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(policy.Scheme);

        // Assert
        Assert.Equal("https://login.microsoftonline.com/tenant/v2.0", jwt.Authority);
        Assert.Equal(new[] { "native-audience" }, jwt.TokenValidationParameters.ValidAudiences);
    }

    [Theory]
    [InlineData("\"ValidTenantIds\": [\"tenant\"]")]
    [InlineData("\"ValidApplicationIds\": [\"caller\"]")]
    [InlineData("\"Protocols\": {\"Bearer\": {\"TokenTypes\": {\"AccessToken\": {\"AppToken\": true}}}}")]
    public async Task RestrictedPoliciesRequireAnExplicitTokenCheckAsync(string restriction)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""
            {
              "AzureAd": {
                "ClientId": "api",
                "Authority": "https://login.microsoftonline.com/tenant",
                {{restriction}}
              }
            }
            """);
        using ServiceProvider provider = CreateProvider(configuration, out var policies);

        // Act and assert
        await Assert.ThrowsAsync<NotSupportedException>(() => InboundTokenValidator.ValidateAsync(
            provider, policies, new Dictionary<string, StringValues>(), null, null, "test"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"ClientId": "outbound-app"}""")]
    public void ConfigurationWithoutInboundSettingsDoesNotRegisterServices(string settings)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""{"AzureAd": {{settings}}}""");
        var services = new ServiceCollection().AddLogging();
        int originalCount = services.Count;

        // Act
        var policies = InboundValidationPolicy.Register(services, configuration.GetSection("AzureAd"), "Bearer.");

        // Assert
        Assert.Empty(policies);
        Assert.Equal(originalCount, services.Count);
    }
#endif

    [Fact]
    public void PoliciesResolveInheritanceWithoutServiceRegistration()
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration("""
            {
              "AzureAd": {
                "ClientId": "api",
                "Authority": "https://login.microsoftonline.com/tenant",
                "Audiences": ["root-audience"],
                "ValidTenantIds": ["root-tenant"],
                "ValidApplicationIds": ["root-caller"],
                "InboundPolicies": [
                  {
                    "Label": "user-policy",
                    "Audiences": ["policy-audience"],
                    "ValidTenantIds": ["restricted-tenant"],
                    "Protocols": {
                      "Bearer": {
                        "TokenTypes": { "AccessToken": { "UserToken": true } }
                      }
                    }
                  },
                  { "Label": "default-policy" }
                ]
              }
            }
            """);

        // Act
        var policies = InboundValidationPolicy.Create(configuration.GetSection("AzureAd"), "Bearer.");

        // Assert
        Assert.Equal(2, policies.Count);
        InboundValidationPolicy user = policies[0];
        InboundValidationPolicy other = policies[1];
        Assert.Equal("Bearer.0", user.Scheme);
        Assert.Equal("Bearer.1", other.Scheme);
        Assert.Equal("user-policy", user.Label);
        Assert.Equal("default-policy", other.Label);
        Assert.Equal(new[] { "policy-audience", "root-audience" }, user.Audiences);
        Assert.Equal(new[] { "root-audience" }, other.Audiences);
        Assert.Equal(new[] { "restricted-tenant" }, user.ValidTenantIds);
        Assert.Equal(new[] { "root-tenant" }, other.ValidTenantIds);
        Assert.Equal(new[] { "root-caller" }, user.ValidApplicationIds);
        Assert.Equal(new[] { "root-caller" }, other.ValidApplicationIds);
        Assert.False(user.AllowAppTokens);
        Assert.True(user.AllowUserTokens);
        Assert.True(other.AllowAppTokens);
        Assert.True(other.AllowUserTokens);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"ClientId": "outbound-app"}""")]
    public void ConfigurationWithoutInboundSettingsDoesNotCreatePolicies(string settings)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""{"AzureAd": {{settings}}}""");

        // Act
        var policies = InboundValidationPolicy.Create(configuration.GetSection("AzureAd"), "Bearer.");

        // Assert
        Assert.Empty(policies);
    }

    [Theory]
    [InlineData("\"Authority\": \"http://login.microsoftonline.com/tenant\"")]
    [InlineData("\"Authority\": \"https://login.microsoftonline.com/tenant?query=value\"")]
    [InlineData("\"Audiences\": [\" \"]")]
    [InlineData("\"Audiences\": \"an-audience\"")]
    [InlineData("\"Audiences\": [\"https://*.example.com\"]")]
    [InlineData("\"AllowTokensWithoutOid\": true")]
    [InlineData("\"PrefetchOidcMetadata\": true")]
    [InlineData("\"MetadataAutomaticRefreshInterval\": \"01:00:00\"")]
    [InlineData("\"InboundPolicies\": [{\"Label\":\"api\",\"AllowTokensWithoutOid\":true}]")]
    [InlineData("\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"UserToken\":true,\"AllowMissingIdTypeClaim\":true}}}}")]
    [InlineData("\"InboundPolicies\": \"not-an-array\"")]
    [InlineData("\"InboundPolicies\": {\"named\": {\"Label\": \"policy\"}}")]
    [InlineData("\"InboundPolicies\": [{\"Label\": \"\"}]")]
    [InlineData("\"InboundPolicies\": [{\"Label\": \"policy\", \"ValidTenants\": [\"tenant\"]}]")]
    [InlineData("\"Protocols\": \"Bearer\"")]
    [InlineData("\"Protocols\": {\"PoP\": {}}")]
    [InlineData("\"Protocols\": {\"Bearer\": {\"TokenTypes\": {\"Pft\": {\"AppToken\": true}}}}")]
    [InlineData("\"Protocols\": {\"Bearer\": {\"TokenTypes\": {\"AccessToken\": {\"AppToken\": false}}}}")]
    [InlineData("\"TokenValidationPolicy\": {\"ValidateAudience\": false}")]
    public void MalformedOrUnsupportedTrustIsRejected(string setting)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""
            {
              "AzureAd": {
                "Instance": "https://login.microsoftonline.com/",
                "TenantId": "tenant",
                "ClientId": "native-api",
                {{setting}}
              }
            }
            """);

        // Act
        Exception error = Assert.ThrowsAny<Exception>(() =>
            InboundValidationPolicy.Create(configuration.GetSection("AzureAd"), "Bearer."));

        // Assert
        Assert.True(error is ArgumentException or NotSupportedException);
    }

#if NET10_0_OR_GREATER
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("false", false)]
    [InlineData(" true ", true)]
    public void NullableBooleanPolicyValuesPreserveInheritance(string? value, bool expected)
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration($$"""
            {
              "AzureAd": {
                "ClientId": "api",
                "Authority": "https://login.microsoftonline.com/tenant",
                "AllowAudienceTrailingSlashes": true,
                "InboundPolicies": [
                  {
                    "Label": "policy",
                    "AllowAudienceTrailingSlashes": {{JsonSerializer.Serialize(value)}}
                  }
                ]
              }
            }
            """);

        // Act
        using ServiceProvider provider = CreateProvider(configuration, out var policies);
        InboundValidationPolicy policy = Assert.Single(policies);
        JwtBearerOptions jwt = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(policy.Scheme);

        // Assert
        Assert.Equal(expected, jwt.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience);
    }
#endif

    [Fact]
    public void InvalidBooleanValueDoesNotFallBackToInheritedTrust()
    {
        // Arrange
        using ConfigurationManager configuration = ParseConfiguration("""
            {
              "AzureAd": {
                "ClientId": "api",
                "Authority": "https://login.microsoftonline.com/tenant",
                "AllowAudienceTrailingSlashes": "invalid"
              }
            }
            """);

        // Act and assert
        Assert.Throws<InvalidOperationException>(() =>
            InboundValidationPolicy.Create(configuration.GetSection("AzureAd"), "Bearer."));
    }

    private static ConfigurationManager ParseConfiguration(string json)
    {
        var configuration = new ConfigurationManager();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        configuration.AddJsonStream(stream);
        return configuration;
    }

#if NET10_0_OR_GREATER
    private static ServiceProvider CreateProvider(
        IConfiguration configuration, out IReadOnlyList<InboundValidationPolicy> policies, string sectionName = "AzureAd")
    {
        var services = new ServiceCollection().AddLogging();
        IConfigurationSection section = configuration.GetSection(sectionName);
        services.Configure<MicrosoftIdentityApplicationOptions>(section);
        policies = InboundValidationPolicy.Register(services, section, "Bearer.");
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
#endif
}
