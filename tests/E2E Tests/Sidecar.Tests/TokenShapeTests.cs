// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Identity.Web.Sidecar;
using Microsoft.Identity.Web.Sidecar.Pop;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Sidecar.Tests;

public class TokenShapeTests
{
    private const string Header = """{"alg":"none","typ":"JWT"}""";

    [Theory]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":"app"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":"APP"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","roles":["r"]}""")]
    public void IsAppOnlyToken_WithAppTokenShape_ReturnsTrue(string payload)
    {
        // Arrange
        var token = new JsonWebToken(Header, payload);

        // Act
        bool isAppOnly = ShrPopValidationService.IsAppOnlyToken(token);

        // Assert
        Assert.True(isAppOnly);
    }

    [Theory]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","scp":"user_impersonation"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","scp":["user_impersonation"]}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":"app","scp":""}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":"user"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":["app"]}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","idtyp":1}""")]
    [InlineData("""{"sub":"33333333-3333-3333-3333-333333333333","oid":"22222222-2222-2222-2222-222222222222","roles":["r"]}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","upn":"user@contoso.com"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","preferred_username":"user@contoso.com"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","unique_name":"user@contoso.com"}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111","oid":"11111111-1111-1111-1111-111111111111","amr":["pwd"]}""")]
    [InlineData("""{"sub":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"oid":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"sub":"","oid":""}""")]
    public void IsAppOnlyToken_WithNonAppOrAmbiguousTokenShape_ReturnsFalse(string payload)
    {
        // Arrange
        var token = new JsonWebToken(Header, payload);

        // Act
        bool isAppOnly = ShrPopValidationService.IsAppOnlyToken(token);

        // Assert
        Assert.False(isAppOnly);
    }

    [Fact]
    public async Task RejectConfirmationBoundTokens_WithCnfClaim_FailsAndSkipsExistingHandlerAsync()
    {
        // Arrange
        bool existingHandlerCalled = false;
        var options = new JwtBearerOptions();
        options.Events.OnTokenValidated = _ =>
        {
            existingHandlerCalled = true;
            return Task.CompletedTask;
        };
        Program.RejectConfirmationBoundTokens(options);
        var context = CreateContext(options, """{"sub":"11111111-1111-1111-1111-111111111111","cnf":{"jwk":{"kty":"RSA"}}}""");

        // Act
        await options.Events.OnTokenValidated(context);

        // Assert
        Assert.NotNull(context.Result);
        Assert.NotNull(context.Result.Failure);
        Assert.False(existingHandlerCalled);
    }

    [Fact]
    public async Task RejectConfirmationBoundTokens_WithoutCnfClaim_InvokesExistingHandlerAsync()
    {
        // Arrange
        bool existingHandlerCalled = false;
        var options = new JwtBearerOptions();
        options.Events.OnTokenValidated = _ =>
        {
            existingHandlerCalled = true;
            return Task.CompletedTask;
        };
        Program.RejectConfirmationBoundTokens(options);
        var context = CreateContext(options, """{"sub":"11111111-1111-1111-1111-111111111111"}""");

        // Act
        await options.Events.OnTokenValidated(context);

        // Assert
        Assert.Null(context.Result);
        Assert.True(existingHandlerCalled);
    }

    private static TokenValidatedContext CreateContext(JwtBearerOptions options, string payload) =>
        new(
            new DefaultHttpContext(),
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)),
            options)
        {
            Principal = new ClaimsPrincipal(new CaseSensitiveClaimsIdentity("test")),
            SecurityToken = new JsonWebToken(Header, payload),
        };
}
