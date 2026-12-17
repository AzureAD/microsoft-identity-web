// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web.Resource;
using Microsoft.Identity.Web.Test.Common.TestHelpers;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Test.Resource
{
    public abstract class JwtBearerEventsClaimsValidationTests
    {
        protected HttpContext _httpContext;
        protected JwtBearerOptions _jwtOptions;
        protected JwtBearerEvents _jwtEvents;
        protected AuthenticationScheme _authScheme;
        protected TokenValidatedContext _tokenContext;

        protected JwtBearerEventsClaimsValidationTests()
        {
            _httpContext = CreateHttpContext();
            _jwtOptions = new JwtBearerOptions();
            _jwtEvents = CreateJwtBearerEvents();
            _authScheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme, typeof(JwtBearerHandler));
            _tokenContext = new TokenValidatedContext(_httpContext, _authScheme, _jwtOptions)
            {
                Principal = _httpContext.User,
            };
            _tokenContext.Success();
        }

        protected abstract HttpContext CreateHttpContext();

        protected virtual JwtBearerEvents CreateJwtBearerEvents()
        {
            var events = new JwtBearerEvents();
            MicrosoftIdentityWebApiAuthenticationBuilderExtensions.ChainOnTokenValidatedEventForClaimsValidation(events, JwtBearerDefaults.AuthenticationScheme);
            return events;
        }
    }

    public class TokenValidated_MissingScopesAndRoles : JwtBearerEventsClaimsValidationTests
    {
        protected override HttpContext CreateHttpContext()
        {
            return HttpContextUtilities.CreateHttpContext();
        }

        [Fact]
        public async Task TokenValidated_MissingScopesAndRoles_AuthenticationFailsAsync()
        {
            Assert.True(_tokenContext.Result!.Succeeded);
            await _jwtEvents.TokenValidated(_tokenContext);
            Assert.False(_tokenContext.Result.Succeeded);
        }
    }

    public class TokenValidated_WithScopesAndRoles : JwtBearerEventsClaimsValidationTests
    {
        protected override HttpContext CreateHttpContext()
        {
            return HttpContextUtilities.CreateHttpContext(new[] { "scope" }, new[] { "role" });
        }

        [Fact]
        public async Task TokenValidated_WithScopesAndRoles_AuthenticationSucceedsAsync()
        {
            Assert.True(_tokenContext.Result!.Succeeded);
            await _jwtEvents.TokenValidated(_tokenContext);
            Assert.True(_tokenContext.Result.Succeeded);
        }
    }

    public class JwtBearerEventsTypeTests
    {
        private const string Scheme = "TypedEvents";

        [Theory]
        [InlineData(false, null, false, false)]
        [InlineData(false, ClaimConstants.Scp, false, true)]
        [InlineData(false, ClaimConstants.Scope, false, true)]
        [InlineData(false, ClaimConstants.Roles, false, true)]
        [InlineData(false, ClaimConstants.Role, false, true)]
        [InlineData(false, null, true, true)]
#if NET10_0_OR_GREATER
        [InlineData(true, null, false, false)]
        [InlineData(true, ClaimConstants.Scp, false, true)]
        [InlineData(true, ClaimConstants.Scope, false, true)]
        [InlineData(true, ClaimConstants.Roles, false, true)]
        [InlineData(true, ClaimConstants.Role, false, true)]
        [InlineData(true, null, true, true)]
#endif
        public async Task TypedEvents_PreserveClaimsValidationAsync(
            bool useAot, string? claimType, bool allowAcl, bool succeeds)
        {
            using var provider = CreateProvider(useAot, claimType, allowAcl);
            using var scope = provider.CreateScope();
            var context = CreateContext(scope.ServiceProvider);

            var result = await context.AuthenticateAsync(Scheme);

            Assert.Equal(succeeds, result.Succeeded);
            if (succeeds)
            {
                Assert.Same(context.Items["MessageReceived"], context.Items["TokenValidated"]);
            }
            else
            {
                Assert.Contains("IDW10201", result.Failure!.Message, StringComparison.Ordinal);
                Assert.False(context.Items.ContainsKey("TokenValidated"));
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
#if NET10_0_OR_GREATER
        [InlineData(true, false)]
        [InlineData(true, true)]
#endif
        public async Task TypedEvents_PreserveCallbacksAndRequestLifetimeAsync(bool useAot, bool scopedEvents)
        {
            using var provider = CreateProvider(useAot, ClaimConstants.Scp, scopedEvents: scopedEvents);
            object? previousEvents = null;
            for (int request = 0; request < 2; request++)
            {
                using var scope = provider.CreateScope();
                var context = CreateContext(scope.ServiceProvider);

                Assert.True((await context.AuthenticateAsync(Scheme)).Succeeded);
                await context.ChallengeAsync(Scheme);
                await context.ForbidAsync(Scheme);

                object events = context.Items["MessageReceived"]!;
                Assert.Same(events, context.Items["TokenValidated"]);
                Assert.Same(events, context.Items["Challenge"]);
                Assert.Same(events, context.Items["Forbidden"]);
                Assert.NotSame(previousEvents, events);
                previousEvents = events;
            }
        }

        [Theory]
        [InlineData(false)]
#if NET10_0_OR_GREATER
        [InlineData(true)]
#endif
        public async Task TypedEvents_PreserveAuthenticationFailedAsync(bool useAot)
        {
            using var provider = CreateProvider(useAot, null);
            using var scope = provider.CreateScope();
            var context = CreateContext(scope.ServiceProvider, "invalid");

            Assert.False((await context.AuthenticateAsync(Scheme)).Succeeded);
            await context.ChallengeAsync(Scheme);

            Assert.Same(context.Items["MessageReceived"], context.Items["AuthenticationFailed"]);
            Assert.Same(context.Items["MessageReceived"], context.Items["Challenge"]);
        }

        [Theory]
        [InlineData(false, null, false)]
        [InlineData(false, ClaimConstants.Scp, true)]
#if NET10_0_OR_GREATER
        [InlineData(true, null, false)]
        [InlineData(true, ClaimConstants.Scp, true)]
#endif
        public async Task TypedEvents_PostConfigureCannotBypassClaimsValidationAsync(bool useAot, string? claimType, bool succeeds)
        {
            using var provider = CreateProvider(useAot, claimType, configureServices: services =>
            {
                services.Configure<JwtBearerOptions>(Scheme, options => options.EventsType = null);
                services.PostConfigure<JwtBearerOptions>(Scheme, options =>
                    options.EventsType = typeof(RecordingJwtBearerEvents));
            });
            using var scope = provider.CreateScope();
            var context = CreateContext(scope.ServiceProvider);

            var result = await context.AuthenticateAsync(Scheme);

            Assert.Equal(succeeds, result.Succeeded);
            if (!succeeds)
            {
                Assert.Contains("IDW10201", result.Failure!.Message, StringComparison.Ordinal);
                Assert.False(context.Items.ContainsKey("TokenValidated"));
            }
        }

        [Theory]
        [InlineData(false)]
#if NET10_0_OR_GREATER
        [InlineData(true)]
#endif
        public async Task TypedEvents_PreserveInlineDelegationAndTokenStorageAsync(bool useAot)
        {
            JwtBearerEvents? configuredEvents = null;
            using var provider = CreateProvider(useAot, ClaimConstants.Scp, enableDownstream: true, configureServices: services =>
            {
                services.AddScoped(_ => new ForwardingJwtBearerEvents());
                services.Configure<JwtBearerOptions>(Scheme, options =>
                {
                    options.EventsType = typeof(ForwardingJwtBearerEvents);
                    configuredEvents = options.Events;
                    var messageReceived = options.Events.OnMessageReceived;
                    options.Events.OnMessageReceived = async context =>
                    {
                        Assert.False(context.HttpContext.Items.ContainsKey("InlineMessageReceived"));
                        context.HttpContext.Items["InlineMessageReceived"] = true;
                        await messageReceived(context);
                    };
                    var tokenValidated = options.Events.OnTokenValidated;
                    options.Events.OnTokenValidated = async context =>
                    {
                        Assert.False(context.HttpContext.Items.ContainsKey("InlineTokenValidated"));
                        context.HttpContext.Items["InlineTokenValidated"] = true;
                        await tokenValidated(context);
                    };
                });
            });
            using var scope = provider.CreateScope();
            var context = CreateContext(scope.ServiceProvider);

            Assert.True((await context.AuthenticateAsync(Scheme)).Succeeded);

            Assert.True(context.Items.ContainsKey("InlineMessageReceived"));
            Assert.True(context.Items.ContainsKey("InlineTokenValidated"));
            Assert.NotNull(context.GetTokenUsedToCallWebAPI());
            var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(Scheme);
            Assert.Same(configuredEvents, options.Events);
            Assert.Equal(typeof(ForwardingJwtBearerEvents), options.EventsType);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
#if NET10_0_OR_GREATER
        [InlineData(true, false)]
        [InlineData(true, true)]
#endif
        public async Task TypedEvents_PreserveConsumerRejectionAsync(bool useAot, bool noResult)
        {
            using var provider = CreateProvider(useAot, ClaimConstants.Scp, configureServices: services =>
            {
                services.AddScoped(_ => new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (noResult)
                        {
                            context.NoResult();
                        }
                        else
                        {
                            context.Fail("Consumer rejection");
                        }

                        return Task.CompletedTask;
                    },
                });
                services.Configure<JwtBearerOptions>(Scheme, options => options.EventsType = typeof(JwtBearerEvents));
            });
            using var scope = provider.CreateScope();
            var result = await CreateContext(scope.ServiceProvider).AuthenticateAsync(Scheme);

            Assert.False(result.Succeeded);
            Assert.Equal(noResult, result.None);
            if (!noResult)
            {
                Assert.Equal("Consumer rejection", result.Failure!.Message);
            }
        }

        [Theory]
        [InlineData(false, null, false)]
        [InlineData(false, ClaimConstants.Scp, true)]
#if NET10_0_OR_GREATER
        [InlineData(true, null, false)]
        [InlineData(true, ClaimConstants.Scp, true)]
#endif
        public async Task InlineEvents_PreserveClaimsValidationAsync(bool useAot, string? claimType, bool succeeds)
        {
            using var provider = CreateProvider(useAot, claimType, configureServices: services =>
                services.Configure<JwtBearerOptions>(Scheme, options => options.EventsType = null));
            using var scope = provider.CreateScope();
            var result = await CreateContext(scope.ServiceProvider).AuthenticateAsync(Scheme);

            Assert.Equal(succeeds, result.Succeeded);
            if (!succeeds)
            {
                Assert.Contains("IDW10201", result.Failure!.Message, StringComparison.Ordinal);
            }
        }

        [Theory]
        [InlineData(false)]
#if NET10_0_OR_GREATER
        [InlineData(true)]
#endif
        public async Task TypedEvents_KeepNamedSchemesIsolatedAsync(bool useAot)
        {
            const string aclScheme = "AclAllowed";
            const string plainScheme = "PlainBearer";
            using var provider = CreateProvider(useAot, null, configureServices: services =>
            {
                var authentication = services.AddAuthentication();
#if NET10_0_OR_GREATER
                if (useAot)
                {
                    authentication.AddMicrosoftIdentityWebApiAot(options =>
                    {
                        options.Instance = "https://login.microsoftonline.com/";
                        options.TenantId = "organizations";
                        options.ClientId = "00000000-0000-0000-0000-000000000001";
                        options.AllowWebApiToBeAuthorizedByACL = true;
                    }, aclScheme, null);
                }
                else
#endif
                {
                    authentication.AddMicrosoftIdentityWebApi(_ => { }, options =>
                    {
                        options.Instance = "https://login.microsoftonline.com/";
                        options.TenantId = "organizations";
                        options.ClientId = "00000000-0000-0000-0000-000000000001";
                        options.AllowWebApiToBeAuthorizedByACL = true;
                    }, aclScheme);
                }

                authentication.AddJwtBearer(plainScheme);
                foreach (string scheme in new[] { aclScheme, plainScheme })
                {
                    services.Configure<JwtBearerOptions>(scheme, options =>
                    {
                        options.EventsType = typeof(RecordingJwtBearerEvents);
                        options.Configuration = new OpenIdConnectConfiguration();
                        options.TokenHandlers.Clear();
                        options.TokenHandlers.Add(new TestTokenHandler(null));
                    });
                }
            });
            using var scope = provider.CreateScope();
            var context = CreateContext(scope.ServiceProvider);

            Assert.False((await context.AuthenticateAsync(Scheme)).Succeeded);
            Assert.True((await context.AuthenticateAsync(aclScheme)).Succeeded);
            Assert.True((await context.AuthenticateAsync(plainScheme)).Succeeded);
            var handler = await scope.ServiceProvider.GetRequiredService<IAuthenticationHandlerProvider>()
                .GetHandlerAsync(context, plainScheme);
            Assert.IsType<JwtBearerHandler>(handler);
        }

        [Fact]
        public async Task TypedEvents_PreserveJwtBearerLoggingCategoryAsync()
        {
            using var loggerFactory = Substitute.For<ILoggerFactory>();
            loggerFactory.CreateLogger(Arg.Any<string>()).Returns(NullLogger.Instance);
            using var provider = CreateProvider(false, ClaimConstants.Scp, configureServices: services =>
                services.AddSingleton(loggerFactory));
            using var scope = provider.CreateScope();

            Assert.True((await CreateContext(scope.ServiceProvider).AuthenticateAsync(Scheme)).Succeeded);

            loggerFactory.Received().CreateLogger(typeof(JwtBearerHandler).FullName!);
        }

        private static ServiceProvider CreateProvider(
            bool useAot,
            string? claimType,
            bool allowAcl = false,
            bool scopedEvents = false,
            bool enableDownstream = false,
            Action<IServiceCollection>? configureServices = null)
        {
            var services = new ServiceCollection().AddLogging();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.Add(new ServiceDescriptor(
                typeof(RecordingJwtBearerEvents),
                _ => new RecordingJwtBearerEvents(),
                scopedEvents ? ServiceLifetime.Scoped : ServiceLifetime.Transient));
            var authentication = services.AddAuthentication(Scheme);
#if NET10_0_OR_GREATER
            if (useAot)
            {
                authentication.AddMicrosoftIdentityWebApiAot(
                    options =>
                    {
                        options.Instance = "https://login.microsoftonline.com/";
                        options.TenantId = "organizations";
                        options.ClientId = "00000000-0000-0000-0000-000000000001";
                        options.AllowWebApiToBeAuthorizedByACL = allowAcl;
                    },
                    Scheme,
                    null);
            }
            else
#endif
            {
                _ = useAot;
                var webApi = authentication.AddMicrosoftIdentityWebApi(
                    _ => { },
                    options =>
                    {
                        options.Instance = "https://login.microsoftonline.com/";
                        options.TenantId = "organizations";
                        options.ClientId = "00000000-0000-0000-0000-000000000001";
                        options.AllowWebApiToBeAuthorizedByACL = allowAcl;
                    },
                    Scheme);
                if (enableDownstream)
                {
                    webApi.EnableTokenAcquisitionToCallDownstreamApi(_ => { });
                }
            }

            // Configure after registration to exercise the final effective events type.
            services.Configure<JwtBearerOptions>(Scheme, options =>
            {
                options.EventsType = typeof(RecordingJwtBearerEvents);
                options.Configuration = new OpenIdConnectConfiguration();
                options.TokenHandlers.Clear();
                options.TokenHandlers.Add(new TestTokenHandler(claimType));
            });
            configureServices?.Invoke(services);
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }

        private static DefaultHttpContext CreateContext(IServiceProvider services, string token = "valid")
        {
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Headers.Authorization = $"Bearer {token}";
            return context;
        }

        private sealed class RecordingJwtBearerEvents : JwtBearerEvents
        {
            public override Task MessageReceived(MessageReceivedContext context)
            {
                context.HttpContext.Items["MessageReceived"] = this;
                return Task.CompletedTask;
            }

            public override Task TokenValidated(TokenValidatedContext context)
            {
                context.HttpContext.Items["TokenValidated"] = this;
                context.Success();
                return Task.CompletedTask;
            }

            public override Task AuthenticationFailed(AuthenticationFailedContext context)
            {
                context.HttpContext.Items["AuthenticationFailed"] = this;
                return Task.CompletedTask;
            }

            public override Task Challenge(JwtBearerChallengeContext context)
            {
                context.HttpContext.Items["Challenge"] = this;
                return Task.CompletedTask;
            }

            public override Task Forbidden(ForbiddenContext context)
            {
                context.HttpContext.Items["Forbidden"] = this;
                return Task.CompletedTask;
            }
        }

        private sealed class ForwardingJwtBearerEvents : JwtBearerEvents
        {
            private int _messageCalls;
            private int _tokenCalls;

            public override Task MessageReceived(MessageReceivedContext context)
            {
                Assert.Equal(1, ++_messageCalls);
                return context.Options.Events.MessageReceived(context);
            }

            public override Task TokenValidated(TokenValidatedContext context)
            {
                Assert.Equal(1, ++_tokenCalls);
                return context.Options.Events.TokenValidated(context);
            }
        }

        private sealed class TestTokenHandler : TokenHandler
        {
            private readonly string? _claimType;

            public TestTokenHandler(string? claimType)
            {
                _claimType = claimType;
            }

            public override Task<TokenValidationResult> ValidateTokenAsync(
                string token, TokenValidationParameters validationParameters)
            {
                var identity = new CaseSensitiveClaimsIdentity(Array.Empty<Claim>(), "Test");
                if (_claimType != null)
                {
                    identity.AddClaim(new Claim(_claimType, "permission"));
                }

                return Task.FromResult(new TokenValidationResult
                {
                    IsValid = token != "invalid",
                    Exception = token == "invalid" ? new SecurityTokenValidationException("Invalid test token") : null,
                    ClaimsIdentity = identity,
                    SecurityToken = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(),
                });
            }
        }
    }
}
