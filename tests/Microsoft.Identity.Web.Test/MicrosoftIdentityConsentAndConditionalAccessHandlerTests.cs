// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class MicrosoftIdentityConsentAndConditionalAccessHandlerTests
    {
        private const string Challenge = "https://localhost/app/MicrosoftIdentity/Account/Challenge";
        private const string Query = "?redirectUri=https://localhost/app/page&scope=user.read openid offline_access profile"
            + "&loginHint=&domainHint=&claims=&policy=";

        private static readonly string[] s_scopes = ["user.read"];
        private readonly MicrosoftIdentityWebChallengeUserException _challengeException =
            new(new MsalUiRequiredException(MsalError.InvalidGrantError, "consent required"), s_scopes);
        private readonly DefaultHttpContext _httpContext = new();
        private readonly TestNavigationManager _navigationManager = new();

        [Theory]
        [InlineData(false, null, "")]
        [InlineData(false, "", "")]
        [InlineData(false, "Second Scheme?", "/Second%20Scheme%3F")]
        [InlineData(true, null, "")]
        [InlineData(true, "SecondScheme", "/SecondScheme")]
        public void AuthenticationScheme_IsSentToChallengeEndpoint(bool isBlazorServer, string? scheme, string schemeSegment)
        {
            // Arrange
            var handler = CreateHandler(isBlazorServer);

            // Act & Assert
            AssertRedirectsTo(Challenge + schemeSegment + Query, () => handler.ChallengeUser(s_scopes, null, null, scheme));
            AssertRedirectsTo(Challenge + schemeSegment + Query, () => handler.HandleException(_challengeException, scheme));
            AssertRedirectsTo(Challenge + Query, () => handler.ChallengeUser(s_scopes));
            AssertRedirectsTo(Challenge + Query, () => handler.HandleException(_challengeException));
            Assert.Throws<InvalidOperationException>(() => handler.HandleException(new InvalidOperationException(), scheme));
        }

        private void AssertRedirectsTo(string expectedUrl, Action action)
        {
            _navigationManager.LastUrl = null;
            _httpContext.Response.Headers.Location = default;
            action();
            Assert.Equal(expectedUrl, _navigationManager.LastUrl ?? (string?)_httpContext.Response.Headers.Location);
        }

        private MicrosoftIdentityConsentAndConditionalAccessHandler CreateHandler(bool isBlazorServer)
        {
            _httpContext.Request.Scheme = "https";
            _httpContext.Request.Host = new HostString("localhost");
            _httpContext.Request.PathBase = "/app";
            _httpContext.Request.Path = "/page";
            var services = new ServiceCollection()
                .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = _httpContext });

            return new MicrosoftIdentityConsentAndConditionalAccessHandler(services.BuildServiceProvider())
            {
                IsBlazorServer = isBlazorServer,
                BaseUri = isBlazorServer ? "https://localhost/app" : null,
                User = new ClaimsPrincipal(new CaseSensitiveClaimsIdentity()),
                NavigationManager = _navigationManager,
            };
        }

        private sealed class TestNavigationManager : NavigationManager
        {
            public TestNavigationManager() => Initialize("https://localhost/app/", "https://localhost/app/page");

            public string? LastUrl { get; set; }

            protected override void NavigateToCore(string uri, bool forceLoad) => LastUrl = uri;
        }
    }
}
