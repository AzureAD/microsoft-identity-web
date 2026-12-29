// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class MicrosoftIdentityTokenCredentialTests
    {
        private readonly ITokenAcquirer _tokenAcquirer;
        private readonly ITokenAcquirerFactory _tokenAcquirerFactory;
        private readonly Abstractions.IAuthenticationSchemeInformationProvider _authenticationSchemeInformationProvider;
        private readonly string[] _scopes = new[] { "https://graph.microsoft.com/.default" };
        private readonly string _accessToken = "mock_access_token";
        private readonly DateTimeOffset _expiresOn = DateTimeOffset.UtcNow.AddHours(1);
        private readonly ClaimsPrincipal _claimsPrincipal = new ClaimsPrincipal();
        private readonly AcquireTokenResult _tokenResult;

        public MicrosoftIdentityTokenCredentialTests()
        {
            // Create a token result to be returned
            _tokenResult = new AcquireTokenResult(
                _accessToken,
                _expiresOn,
                tenantId: "tenant-id",
                idToken: "eY..",
                scopes: _scopes,
                Guid.Empty,
                "bearer");

            // Setup mock objects
            _tokenAcquirer = Substitute.For<ITokenAcquirer>();
            _tokenAcquirerFactory = Substitute.For<ITokenAcquirerFactory>();
            _authenticationSchemeInformationProvider = Substitute.For<Microsoft.Identity.Abstractions.IAuthenticationSchemeInformationProvider>();

            // Configure mocks
            _authenticationSchemeInformationProvider.GetEffectiveAuthenticationScheme(Arg.Any<string>())
                .Returns("Default");

            _tokenAcquirerFactory.GetTokenAcquirer(Arg.Any<string>())
                .Returns(_tokenAcquirer);

            // Setup token results for user token
            _tokenAcquirer.GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(),
                Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(_tokenResult));

            // Setup token results for app token
            _tokenAcquirer.GetTokenForAppAsync(
                Arg.Any<string>(),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(_tokenResult));
        }

        [Fact]
        public void GetToken_ForUser_ReturnsValidToken()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var context = new TokenRequestContext(_scopes);

            // Act
            var token = credential.GetToken(context, CancellationToken.None);

            // Assert
            Assert.Equal(_accessToken, token.Token);
            Assert.Equal(_expiresOn, token.ExpiresOn);

            // Verify the call was made - need to store the return value to avoid warning
            _ = _tokenAcquirer.Received().GetTokenForUserAsync(
                Arg.Is<IEnumerable<string>>(s => s == _scopes),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetTokenAsync_ForUser_ReturnsValidToken()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var context = new TokenRequestContext(_scopes);

            // Act
            var token = await credential.GetTokenAsync(context, CancellationToken.None);

            // Assert
            Assert.Equal(_accessToken, token.Token);
            Assert.Equal(_expiresOn, token.ExpiresOn);

            // Verify the call was made - need to store the return value to avoid warning
            _ = await _tokenAcquirer.Received().GetTokenForUserAsync(
                Arg.Is<IEnumerable<string>>(s => s == _scopes),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public void GetToken_ForApp_ReturnsValidToken()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            credential.Options.RequestAppToken = true;
            var context = new TokenRequestContext(_scopes);

            // Act
            var token = credential.GetToken(context, CancellationToken.None);

            // Assert
            Assert.Equal(_accessToken, token.Token);
            Assert.Equal(_expiresOn, token.ExpiresOn);

            // Verify the call was made - need to store the return value to avoid warning
            _ = _tokenAcquirer.Received().GetTokenForAppAsync(
                Arg.Is<string>(s => s == _scopes[0]),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetTokenAsync_ForApp_ReturnsValidToken()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            credential.Options.RequestAppToken = true;
            var context = new TokenRequestContext(_scopes);

            // Act
            var token = await credential.GetTokenAsync(context, CancellationToken.None);

            // Assert
            Assert.Equal(_accessToken, token.Token);
            Assert.Equal(_expiresOn, token.ExpiresOn);

            // Verify the call was made - need to store the return value to avoid warning
            _ = await _tokenAcquirer.Received().GetTokenForAppAsync(
                Arg.Is<string>(s => s == _scopes[0]),
                Arg.Any<AcquireTokenOptions>(),
                Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task GetToken_DifferentConsumersInSameScope_KeepTheirAuthority(bool firstRequestsAppToken, bool useAsync)
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddSingleton(_tokenAcquirerFactory);
            services.AddSingleton(_authenticationSchemeInformationProvider);
            services.AddMicrosoftIdentityAzureTokenCredential();
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var first = scope.ServiceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>();
            first.Options.RequestAppToken = firstRequestsAppToken;
            var second = scope.ServiceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>();
            second.Options.RequestAppToken = !firstRequestsAppToken;
            var context = new TokenRequestContext(_scopes);

            // Act
            if (useAsync)
            {
                await first.GetTokenAsync(context, CancellationToken.None);
                await second.GetTokenAsync(context, CancellationToken.None);
            }
            else
            {
                GetTokenSynchronously(first, context, CancellationToken.None);
                GetTokenSynchronously(second, context, CancellationToken.None);
            }

            // Assert
            _ = await _tokenAcquirer.Received(1).GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
            _ = await _tokenAcquirer.Received(1).GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task WithOptions_LaterConfigurationChanges_DoNotChangeAuthority(bool requestAppToken, bool useAsync)
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            credential.Options.RequestAppToken = requestAppToken;
            TokenCredential configured = credential.WithOptions(credential.Options);
            credential.Options.RequestAppToken = !requestAppToken;
            TokenCredential other = credential.WithOptions(credential.Options);
            var context = new TokenRequestContext(_scopes);
            using var cancellation = new CancellationTokenSource();

            // Act
            var token = useAsync
                ? await configured.GetTokenAsync(context, cancellation.Token)
                : GetTokenSynchronously(configured, context, cancellation.Token);
            if (useAsync)
            {
                await other.GetTokenAsync(context, cancellation.Token);
                await configured.GetTokenAsync(context, cancellation.Token);
            }
            else
            {
                GetTokenSynchronously(other, context, cancellation.Token);
                GetTokenSynchronously(configured, context, cancellation.Token);
            }

            // Assert
            Assert.Equal(_accessToken, token.Token);
            Assert.Equal(_expiresOn, token.ExpiresOn);
            _ = await _tokenAcquirer.Received(requestAppToken ? 1 : 2).GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), cancellation.Token);
            _ = await _tokenAcquirer.Received(requestAppToken ? 2 : 1).GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), cancellation.Token);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WithOptions_AcquisitionConfiguration_IsIsolatedFromCallerAndAcquirer(bool requestAppToken)
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var options = new AuthorizationHeaderProviderOptions
            {
                RequestAppToken = requestAppToken,
                AcquireTokenOptions = new AcquireTokenOptions
                {
                    AuthenticationOptionsName = "original-scheme",
                    Tenant = "original-tenant",
                    Claims = "original-claims",
                    ManagedIdentity = new ManagedIdentityOptions { UserAssignedClientId = "original-identity" },
                    ExtraParameters = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["agent"] = "original-agent" },
                    ExtraQueryParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["query"] = "original-query" },
                    ExtraHeadersParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["header"] = "original-header" },
                },
            };
            TokenCredential configured = credential.WithOptions(options);
            options.AcquireTokenOptions.AuthenticationOptionsName = "changed-scheme";
            options.AcquireTokenOptions.Tenant = "changed-tenant";
            options.AcquireTokenOptions.Claims = "changed-claims";
            options.AcquireTokenOptions.ManagedIdentity.UserAssignedClientId = "changed-identity";
            options.AcquireTokenOptions.ExtraParameters["agent"] = "changed-agent";
            options.AcquireTokenOptions.ExtraQueryParameters["query"] = "changed-query";
            options.AcquireTokenOptions.ExtraHeadersParameters["header"] = "changed-header";
            var acquisitions = new List<AcquireTokenOptions>();
            AcquireTokenResult Capture(AcquireTokenOptions acquisition)
            {
                Assert.Equal("original-scheme", acquisition.AuthenticationOptionsName);
                Assert.Equal("original-tenant", acquisition.Tenant);
                Assert.Equal("original-claims", acquisition.Claims);
                Assert.Equal("original-identity", acquisition.ManagedIdentity!.UserAssignedClientId);
                Assert.Equal("original-agent", acquisition.ExtraParameters!["AGENT"]);
                Assert.Equal("original-query", acquisition.ExtraQueryParameters!["QUERY"]);
                Assert.Equal("original-header", acquisition.ExtraHeadersParameters!["HEADER"]);
                acquisitions.Add(acquisition);
                acquisition.AuthenticationOptionsName = "acquirer-scheme";
                acquisition.Tenant = "acquirer-tenant";
                acquisition.ManagedIdentity.UserAssignedClientId = "acquirer-identity";
                acquisition.ExtraParameters["agent"] = "acquirer-agent";
                acquisition.ExtraQueryParameters["query"] = "acquirer-query";
                acquisition.ExtraHeadersParameters["header"] = "acquirer-header";
                return _tokenResult;
            }

            _tokenAcquirer.GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Capture(call.Arg<AcquireTokenOptions>())));
            _tokenAcquirer.GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(Capture(call.Arg<AcquireTokenOptions>())));

            // Act
            await configured.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None);
            await configured.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None);

            // Assert
            Assert.Equal(2, acquisitions.Count);
            Assert.NotSame(acquisitions[0], acquisitions[1]);
            Assert.Equal("changed-agent", options.AcquireTokenOptions.ExtraParameters["agent"]);
            Assert.Equal("changed-identity", options.AcquireTokenOptions.ManagedIdentity.UserAssignedClientId);
            _authenticationSchemeInformationProvider.Received(2).GetEffectiveAuthenticationScheme("original-scheme");
        }

        [Fact]
        public async Task WithOptions_ConcurrentConsumers_KeepTheirAuthority()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var user = credential.WithOptions(new AuthorizationHeaderProviderOptions());
            var app = credential.WithOptions(new AuthorizationHeaderProviderOptions { RequestAppToken = true });
            var userCompletion = new TaskCompletionSource<AcquireTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var appCompletion = new TaskCompletionSource<AcquireTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _tokenAcquirer.GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>()).Returns(userCompletion.Task);
            _tokenAcquirer.GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>()).Returns(appCompletion.Task);

            // Act
            Task<AccessToken> userTask = user.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None).AsTask();
            credential.Options.RequestAppToken = true;
            Task<AccessToken> appTask = app.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None).AsTask();
            appCompletion.SetResult(_tokenResult);
            userCompletion.SetResult(_tokenResult);
            await Task.WhenAll(userTask, appTask);

            // Assert
            _ = await _tokenAcquirer.Received(1).GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>());
            _ = await _tokenAcquirer.Received(1).GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task WithOptions_DelegatedAcquisitionFails_DoesNotFallBackToApp()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var user = credential.WithOptions(new AuthorizationHeaderProviderOptions());
            _tokenAcquirer.GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException<AcquireTokenResult>(new InvalidOperationException("User token unavailable")));
            credential.Options.RequestAppToken = true;

            // Act
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => user.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None).AsTask());

            // Assert
            _ = await _tokenAcquirer.DidNotReceive().GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task WithOptions_DerivedOptionsReturningSharedClones_AreStillIsolated()
        {
            // Arrange
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);
            var options = new AliasingAuthorizationHeaderProviderOptions
            {
                AcquireTokenOptions = new AliasingAcquireTokenOptions
                {
                    Tenant = "original-tenant",
                    ManagedIdentity = new ManagedIdentityOptions { UserAssignedClientId = "original-identity" },
                },
            };
            TokenCredential configured = credential.WithOptions(options);
            options.RequestAppToken = true;
            options.AcquireTokenOptions.Tenant = "changed-tenant";
            options.AcquireTokenOptions.ManagedIdentity.UserAssignedClientId = "changed-identity";
            AcquireTokenOptions? acquisition = null;
            _tokenAcquirer.GetTokenForUserAsync(
                Arg.Any<IEnumerable<string>>(), Arg.Any<AcquireTokenOptions>(),
                Arg.Any<ClaimsPrincipal>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    acquisition = call.Arg<AcquireTokenOptions>();
                    return Task.FromResult(_tokenResult);
                });

            // Act
            await configured.GetTokenAsync(new TokenRequestContext(_scopes), CancellationToken.None);

            // Assert
            Assert.NotNull(acquisition);
            Assert.NotSame(options.AcquireTokenOptions, acquisition);
            Assert.Equal("original-tenant", acquisition!.Tenant);
            Assert.Equal("original-identity", acquisition.ManagedIdentity!.UserAssignedClientId);
            _ = await _tokenAcquirer.DidNotReceive().GetTokenForAppAsync(
                Arg.Any<string>(), Arg.Any<AcquireTokenOptions>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public void WithOptions_NullOptions_ThrowsArgumentNullException()
        {
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider);

            var exception = Assert.Throws<ArgumentNullException>(() => credential.WithOptions(null!));

            Assert.Equal("options", exception.ParamName);
        }

        private sealed class AliasingAuthorizationHeaderProviderOptions : AuthorizationHeaderProviderOptions
        {
            protected override AuthorizationHeaderProviderOptions CloneInternal() => this;
        }

        private sealed class AliasingAcquireTokenOptions : AcquireTokenOptions
        {
            public override AcquireTokenOptions Clone() => this;
        }

        private static AccessToken GetTokenSynchronously(TokenCredential credential, TokenRequestContext context, CancellationToken cancellationToken)
        {
            return credential.GetToken(context, cancellationToken);
        }

        [Fact]
        public async Task Options_RequestAppTokenChangedAfterUse_LogsWarningOnce()
        {
            // Arrange
            var logger = new TokenModeCapturingLogger();
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider, logger);
            var context = new TokenRequestContext(_scopes);

            // Act
            await credential.GetTokenAsync(context, CancellationToken.None);
            await credential.GetTokenAsync(context, CancellationToken.None);
            Assert.Empty(logger.Entries);
            credential.Options.RequestAppToken = true;
            GetTokenSynchronously(credential, context, CancellationToken.None);
            credential.Options.RequestAppToken = false;
            await credential.GetTokenAsync(context, CancellationToken.None);
            credential.Options.RequestAppToken = true;
            await credential.GetTokenAsync(context, CancellationToken.None);

            // Assert
            var entry = Assert.Single(logger.Entries);
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.Equal(700, entry.EventId.Id);
            Assert.Contains("from user to app", entry.Message, StringComparison.Ordinal);
            Assert.Contains("WithOptions", entry.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Options_ConfiguredBeforeUseOrWithOptions_DoesNotLogWarning()
        {
            // Arrange
            var logger = new TokenModeCapturingLogger();
            var credential = new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider, logger);
            var context = new TokenRequestContext(_scopes);
            credential.Options.RequestAppToken = true;
            TokenCredential user = credential.WithOptions(new AuthorizationHeaderProviderOptions());

            // Act
            await credential.GetTokenAsync(context, CancellationToken.None);
            await user.GetTokenAsync(context, CancellationToken.None);
            await credential.GetTokenAsync(context, CancellationToken.None);

            // Assert
            Assert.Empty(logger.Entries);
        }

        [Fact]
        public void Constructor_WithNullLogger_ThrowsArgumentNullException()
        {
            var exception = Assert.Throws<ArgumentNullException>(() =>
                new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, _authenticationSchemeInformationProvider, null!));

            Assert.Equal("logger", exception.ParamName);
        }

        [Fact]
        public void Constructor_WithNullTokenAcquirerFactory_ThrowsArgumentNullException()
        {
            // Act & Assert
            var exception = Assert.Throws<ArgumentNullException>(() =>
                new MicrosoftIdentityTokenCredential(null!, _authenticationSchemeInformationProvider));

            Assert.Equal("tokenAcquirerFactory", exception.ParamName);
        }

        [Fact]
        public void Constructor_WithNullAuthenticationSchemeProvider_ThrowsArgumentNullException()
        {
            // Act & Assert
            var exception = Assert.Throws<ArgumentNullException>(() =>
                new MicrosoftIdentityTokenCredential(_tokenAcquirerFactory, null!));

            Assert.Equal("authenticationSchemeInformationProvider", exception.ParamName);
        }
    }

    internal sealed class TokenModeCapturingLogger : ILogger<MicrosoftIdentityTokenCredential>
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, eventId, formatter(state, exception)));
            }
        }
    }
}
