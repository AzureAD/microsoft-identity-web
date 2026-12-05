// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web.Internal;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test;

public class DefaultSecurityRemediationTests
{
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string KeyTenant = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string OtherTenant = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task WebApp_RejectsKeyFromAnotherTenant(bool useStaticConfiguration, bool useExplicitValidationManager)
    {
        // Arrange
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "tenant-key" };
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(key);
        jwk.AdditionalData["issuer"] = Issuer(KeyTenant);
        var configuration = new OpenIdConnectConfiguration
        {
            Issuer = Issuer("{tenantid}"),
            JsonWebKeySet = new JsonWebKeySet(),
        };
        configuration.JsonWebKeySet.Keys.Add(jwk);
        configuration.SigningKeys.Add(jwk);
        IConfigurationManager<OpenIdConnectConfiguration> manager = useStaticConfiguration
            ? new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration)
            : new TestConfigurationManager(configuration);
        var validationManager = new TestConfigurationManager(configuration);
        bool existingHandlerCalled = false;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
            .AddMicrosoftIdentityWebApp(options =>
            {
                options.Instance = "https://login.microsoftonline.com/";
                options.TenantId = "organizations";
                options.ClientId = ClientId;
                options.ConfigurationManager = manager;
                if (useExplicitValidationManager)
                {
                    options.TokenValidationParameters.ConfigurationManager = validationManager;
                }

                options.Events.OnMessageReceived = _ =>
                {
                    existingHandlerCalled = true;
                    return Task.CompletedTask;
                };
            });
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        var context = new Microsoft.AspNetCore.Authentication.OpenIdConnect.MessageReceivedContext(
            new DefaultHttpContext(),
            new AuthenticationScheme(OpenIdConnectDefaults.AuthenticationScheme, null, typeof(OpenIdConnectHandler)),
            options,
            new AuthenticationProperties());

        // Act
        await options.Events.MessageReceived(context);
        options.TokenValidationParameters.ValidIssuer = configuration.Issuer;
        options.TokenValidationParameters.IssuerSigningKey = jwk;
        var handler = new JsonWebTokenHandler();
        TokenValidationResult rejected = await handler.ValidateTokenAsync(
            Sign(key, OtherTenant, "2.0", ClientId), options.TokenValidationParameters);
        TokenValidationResult accepted = await handler.ValidateTokenAsync(
            Sign(key, KeyTenant, "2.0", ClientId), options.TokenValidationParameters);

        // Assert
        Assert.True(existingHandlerCalled);
        Assert.NotNull(options.TokenValidationParameters.ConfigurationManager);
        if (useExplicitValidationManager)
        {
            Assert.Same(validationManager, options.TokenValidationParameters.ConfigurationManager);
        }
        else if (!useStaticConfiguration)
        {
            Assert.Same(manager, options.TokenValidationParameters.ConfigurationManager);
        }

        Assert.False(rejected.IsValid);
        Assert.Contains("IDX40005", rejected.Exception.Message, StringComparison.Ordinal);
        Assert.True(accepted.IsValid, accepted.Exception?.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AudienceValidation_DoesNotMutateSharedParameters(bool useAotHelper)
    {
        // Arrange
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
            ["AzureAd:TenantId"] = KeyTenant,
            ["AzureAd:ClientId"] = ClientId,
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddMicrosoftIdentityWebApi(configuration);
        using var provider = services.BuildServiceProvider();
        var parameters = useAotHelper
            ? new TokenValidationParameters()
            : provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
                .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        if (useAotHelper)
        {
            IdentityOptionsHelpers.ConfigureAudienceValidation(parameters, ClientId, isB2C: false);
        }

        using var rsa = RSA.Create(2048);
        using var wrongRsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "trusted-key" };
        var wrongKey = new RsaSecurityKey(wrongRsa) { KeyId = "wrong-key" };
        parameters.IssuerValidator = null;
        parameters.ValidIssuer = Issuer(KeyTenant);
        parameters.IssuerSigningKey = key;
        var audienceValidator = parameters.AudienceValidator;
        var handler = new JsonWebTokenHandler();

        // Act
        TokenValidationResult untrusted = await handler.ValidateTokenAsync(
            Sign(wrongKey, KeyTenant, "2.0", ClientId), parameters);

        // Assert
        Assert.False(untrusted.IsValid);
        Assert.Same(audienceValidator, parameters.AudienceValidator);
        Assert.Null(parameters.ValidAudience);
        Assert.False((await handler.ValidateTokenAsync(
            Sign(key, KeyTenant, "1.0", ClientId), parameters)).IsValid);
        Assert.True((await handler.ValidateTokenAsync(
            Sign(key, KeyTenant, "1.0", $"api://{ClientId}"), parameters)).IsValid);
        Assert.True((await handler.ValidateTokenAsync(
            Sign(key, KeyTenant, "2.0", ClientId), parameters)).IsValid);
        Assert.Same(audienceValidator, parameters.AudienceValidator);
        Assert.Null(parameters.ValidAudience);
        Assert.Null(parameters.ValidAudiences);
    }

    private static string Issuer(string tenant) => $"https://login.microsoftonline.com/{tenant}/v2.0";

    private static string Sign(SecurityKey key, string tenant, string version, string audience)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer(tenant),
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["tid"] = tenant, ["ver"] = version, ["scp"] = "read" },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });

    private sealed class TestConfigurationManager : BaseConfigurationManager, IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly OpenIdConnectConfiguration _configuration;

        public TestConfigurationManager(OpenIdConnectConfiguration configuration) => _configuration = configuration;

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
            => Task.FromResult(_configuration);

        public override Task<BaseConfiguration> GetBaseConfigurationAsync(CancellationToken cancellationToken)
            => Task.FromResult<BaseConfiguration>(_configuration);

        public override void RequestRefresh()
        {
        }
    }
}
