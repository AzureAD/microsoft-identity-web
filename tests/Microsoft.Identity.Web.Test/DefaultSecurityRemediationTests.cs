// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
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
            AuthorizationEndpoint = "https://idp.example/authorize",
            JsonWebKeySet = new JsonWebKeySet(),
        };
        configuration.JsonWebKeySet.Keys.Add(jwk);
        configuration.SigningKeys.Add(jwk);
        var manager = new TestConfigurationManager(configuration);
        var validationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        Exception? failure = null;
        var services = new ServiceCollection();
        services.AddSingleton(new OpenIdConnectEvents
        {
            OnRemoteFailure = context =>
            {
                failure = context.Failure;
                context.HandleResponse();
                return Task.CompletedTask;
            },
        });
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
            .AddMicrosoftIdentityWebApp(options =>
            {
                options.Instance = "https://login.microsoftonline.com/";
                options.TenantId = "organizations";
                options.ClientId = ClientId;
                options.EventsType = typeof(OpenIdConnectEvents);
                options.TokenValidationParameters.ValidIssuer = configuration.Issuer;
                if (useStaticConfiguration)
                {
                    options.Configuration = configuration;
                }
                else
                {
                    options.ConfigurationManager = manager;
                }

                if (useExplicitValidationManager)
                {
                    options.TokenValidationParameters.ConfigurationManager = validationManager;
                }
            });
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        using var challengeScope = provider.CreateScope();
        var challenge = new DefaultHttpContext { RequestServices = challengeScope.ServiceProvider };
        challenge.Request.Scheme = "https";
        challenge.Request.Host = new HostString("app.example");
        await challenge.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme);
        var redirect = new Uri(challenge.Response.Headers.Location.ToString());
        using var callbackScope = provider.CreateScope();
        var callback = new DefaultHttpContext { RequestServices = callbackScope.ServiceProvider };
        callback.Request.Scheme = challenge.Request.Scheme;
        callback.Request.Host = challenge.Request.Host;
        callback.Request.Path = options.CallbackPath;
        callback.Request.Method = HttpMethods.Post;
        callback.Request.ContentType = "application/x-www-form-urlencoded";
        callback.Request.Headers.Cookie = string.Join("; ", challenge.Response.Headers.SetCookie.Select(c => c!.Split(';')[0]));
        callback.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["state"] = QueryHelpers.ParseQuery(redirect.Query)["state"],
            ["id_token"] = Sign(key, OtherTenant, "2.0", ClientId),
        });
        var handlers = callback.RequestServices.GetRequiredService<IAuthenticationHandlerProvider>();
        var oidcHandler = Assert.IsType<OpenIdConnectHandler>(
            await handlers.GetHandlerAsync(callback, OpenIdConnectDefaults.AuthenticationScheme));

        // Act
        Assert.True(await oidcHandler.HandleRequestAsync());
        var handler = new JsonWebTokenHandler();
        TokenValidationResult accepted = await handler.ValidateTokenAsync(
            Sign(key, KeyTenant, "2.0", ClientId), options.TokenValidationParameters);

        // Assert
        Assert.NotNull(options.TokenValidationParameters.ConfigurationManager);
        if (useExplicitValidationManager)
        {
            Assert.Same(validationManager, options.TokenValidationParameters.ConfigurationManager);
        }
        else if (useStaticConfiguration)
        {
            Assert.Same(options.ConfigurationManager, options.TokenValidationParameters.ConfigurationManager);
        }

        Assert.NotNull(failure);
        Assert.Contains("IDX40005", failure.ToString(), StringComparison.Ordinal);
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

    private sealed class TestConfigurationManager : IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly OpenIdConnectConfiguration _configuration;

        public TestConfigurationManager(OpenIdConnectConfiguration configuration) => _configuration = configuration;

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancellationToken)
            => Task.FromResult(_configuration);

        public void RequestRefresh()
        {
        }
    }
}
