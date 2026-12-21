// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Diagnostics.CodeAnalysis;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web.Sidecar.Configuration;
using Microsoft.Identity.Web.Sidecar.Endpoints;
using Microsoft.Identity.Web.Sidecar.Pop;
using Microsoft.Identity.Web.TokenCacheProviders;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Microsoft.Identity.Web.Sidecar;

public class Program
{
    internal const string TokenAcquisitionRateLimitPolicy = "TokenAcquisition";

    // Adding these the time to merge Andy's PR. Then will do the work to remove reflexion usage
#pragma warning disable IL2123 // RequiresUnreferencedCodeAttribute cannot be placed on entry point
#pragma warning disable IL3057 // RequiresDynamicCodeAttribute cannot be placed on entry point
    [RequiresUnreferencedCode("EnableTokenAcquisitionToCallDownstreamApis uses reflection")]
    [RequiresDynamicCode("EnableTokenAcquisitionToCallDownstreamApis uses reflection")]
    public static void Main(string[] args)
#pragma warning restore IL3057
#pragma warning restore IL2123
    {
        var builder = CreateBuilder(args);

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonSerializerContext.Default);
        });
        // AddInboundShrPop additively registers a second "PoP" authentication handler plus a named authorization policy that only the /Validate endpoint opts into.
        var authenticationBuilder = builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme);

        authenticationBuilder
            .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"), subscribeToJwtBearerMiddlewareDiagnosticsEvents: true)
            .EnableTokenAcquisitionToCallDownstreamApi()
            .AddInMemoryTokenCaches();

        builder.Services.AddSingleton<SidecarTokenCache>();
        builder.Services.AddSingleton<IMsalTokenCacheProvider>(services =>
            new MsalMemoryTokenCacheProvider(
                services.GetRequiredService<SidecarTokenCache>(),
                services.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>()));

        authenticationBuilder.AddInboundShrPop();

        // Default Bearer to ACL-based authorization while preserving an explicit AzureAd setting.
        builder.Services.Configure<MicrosoftIdentityOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options => options.AllowWebApiToBeAuthorizedByACL =
                builder.Configuration.GetValue<bool?>(
                    $"AzureAd:{nameof(MicrosoftIdentityOptions.AllowWebApiToBeAuthorizedByACL)}") ?? true);

        // Add the agent identities and downstream APIs
        builder.Services.AddAgentIdentities()
               .AddDownstreamApis(builder.Configuration.GetSection("DownstreamApis"));

        AddSidecarOptions(builder.Services, builder.Configuration);

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter(TokenAcquisitionRateLimitPolicy, limiter =>
            {
                limiter.PermitLimit = builder.Configuration.GetValue(
                    "Sidecar:TokenAcquisitionPermitLimit", new SidecarOptions().TokenAcquisitionPermitLimit);
                limiter.Window = TimeSpan.FromSeconds(1);
                limiter.QueueLimit = 0;
            });
        });

        builder.Services.ConfigureHttpClientDefaults(http =>
            http.ConfigurePrimaryHttpMessageHandler(serviceProvider =>
                new SocketsHttpHandler
                {
                    AllowAutoRedirect = serviceProvider.GetRequiredService<IOptions<SidecarOptions>>()
                        .Value.AllowOutboundRedirects,
                }));

        builder.Services.AddHealthChecks();

        ConfigureAuthN(builder);

        builder.Services.AddAuthorization();

        builder.Services.AddOpenApi(options =>
        {
            options.AddOperationTransformer(new OptionsOverrideOperationTransformer());
        });

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            // Outside development, restrict to loopback callers that use a local
            // Host header; the health endpoint is excepted for probes.
            app.UseLocalCallerRestriction();
        }

        // Register auth explicitly so it runs after the loopback check.
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        // Single endpoint for both liveness and readiness
        // as no checks are performed as part of startup.
        app.MapHealthChecks(LocalCallerRestriction.HealthEndpointPath);

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        app.AddValidateRequestEndpoints();
        app.AddAuthorizationHeaderRequestEndpoints();
        app.AddDownstreamApiRequestEndpoints();

        app.SetNoCachingMiddleware();

        app.Run();
    }

    internal static WebApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateSlimBuilder(args);

        if (!builder.Environment.IsDevelopment() &&
            string.Equals(
                builder.Configuration["ForwardedHeaders_Enabled"],
                "true",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Forwarded headers cannot be enabled outside Development. " +
                "Remove 'ForwardedHeaders_Enabled' or set it to 'false'.");
        }

        return builder;
    }

    [RequiresUnreferencedCode("Binding SidecarOptions from configuration uses reflection")]
    [RequiresDynamicCode("Binding SidecarOptions from configuration uses reflection")]
    internal static void AddSidecarOptions(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SidecarOptions>()
            .Bind(configuration.GetSection("Sidecar"))
            .Validate(options => options.TokenCacheSizeLimitBytes > 0, "TokenCacheSizeLimitBytes must be positive.")
            .Validate(options => options.TokenAcquisitionPermitLimit > 0, "TokenAcquisitionPermitLimit must be positive.")
            .ValidateOnStart();
    }

    private static void ConfigureAuthN(WebApplicationBuilder builder)
    {
        // Disable claims mapping.
        JwtSecurityTokenHandler.DefaultMapInboundClaims = false;
        JsonWebTokenHandler.DefaultMapInboundClaims = false;
        builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
            options =>
            {
                // Enable the right role claim type.
                options.TokenValidationParameters.RoleClaimType = "roles";
                options.TokenValidationParameters.NameClaimType = "sub";

                RejectConfirmationBoundTokens(options);
            });
    }

    /// <summary>
    /// A token carrying a <c>cnf</c> (confirmation) claim is bound to a key the caller must prove possession
    /// of (for example via the <c>PoP</c> scheme), so it is not accepted under the <c>Bearer</c> scheme.
    /// </summary>
    internal static void RejectConfirmationBoundTokens(JwtBearerOptions options)
    {
        options.Events ??= new JwtBearerEvents();
        var existingOnTokenValidated = options.Events.OnTokenValidated;
        options.Events.OnTokenValidated = async context =>
        {
            if (context.SecurityToken is JsonWebToken token && token.HasClaim(PopConstants.ConfirmationClaimType))
            {
                context.Fail("Tokens with a 'cnf' claim are not accepted with the Bearer scheme.");
                return;
            }

            if (existingOnTokenValidated is not null)
            {
                await existingOnTokenValidated(context).ConfigureAwait(false);
            }
        };
    }
}
