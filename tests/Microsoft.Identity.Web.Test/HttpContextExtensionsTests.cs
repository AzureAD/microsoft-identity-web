// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Identity.Web.Test.Common.TestHelpers;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class HttpContextExtensionsTests
    {
        private const string WebApiTokenKeyName = Constants.JwtSecurityTokenUsedToCallWebApi;

        [Fact]
        public void StoreTokenUsedToCallWebAPI()
        {
            var httpContext = HttpContextUtilities.CreateHttpContext();
            var token = new JwtSecurityToken();

            httpContext.StoreTokenUsedToCallWebAPI(token);

            Assert.Same(token, httpContext.Items[WebApiTokenKeyName]);
        }

        [Fact]
        public void GetTokenUsedToCallWebAPI()
        {
            var httpContext = HttpContextUtilities.CreateHttpContext();
            var token = new JwtSecurityToken();

            Assert.Null(httpContext.GetTokenUsedToCallWebAPI());

            httpContext.StoreTokenUsedToCallWebAPI(token);

            Assert.Same(token, httpContext.GetTokenUsedToCallWebAPI());
        }

        [Fact]
        public void GetValidatedBearerToken_ReturnsTheBearerTokenThatAnIdentityOfTheUserCarries()
        {
            // Arrange
            var httpContext = HttpContextUtilities.CreateHttpContext();
            string accessToken = new JsonWebTokenHandler().CreateToken("{\"aud\":\"api://web-api\",\"scp\":\"access_as_user\"}");
            var validatedToken = new JsonWebToken(accessToken);
            httpContext.Request.Headers.Authorization = "Bearer " + accessToken;
            httpContext.User = new ClaimsPrincipal(new[]
            {
                new CaseSensitiveClaimsIdentity(new[] { new Claim("name", "cookie user") }, "Cookies"),
                new ValidatedTokenIdentity(validatedToken),
            });

            // Act
            SecurityToken? token = httpContext.GetValidatedBearerToken();

            // Assert
            Assert.Same(validatedToken, token);
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("Bearer", false)]
        [InlineData("PoP", true)]
        public void GetValidatedBearerToken_ReturnsNull_WhenTheValidatedTokenIsNotTheBearerTokenOfTheRequest(
            string? authorizationScheme,
            bool presentValidatedToken)
        {
            // Arrange
            var httpContext = HttpContextUtilities.CreateHttpContext();
            var tokenHandler = new JsonWebTokenHandler();
            string idToken = tokenHandler.CreateToken("{\"aud\":\"client-id\",\"nonce\":\"nonce\"}");
            string accessToken = tokenHandler.CreateToken("{\"aud\":\"api://web-api\",\"scp\":\"access_as_user\"}");
            if (authorizationScheme is not null)
            {
                httpContext.Request.Headers.Authorization = $"{authorizationScheme} {(presentValidatedToken ? idToken : accessToken)}";
            }

            // For instance, the ID token that the OpenID Connect handler validated.
            httpContext.User = new ClaimsPrincipal(new ValidatedTokenIdentity(new JsonWebToken(idToken)));

            // Act
            SecurityToken? token = httpContext.GetValidatedBearerToken();

            // Assert
            Assert.Null(token);
        }
    }
}
