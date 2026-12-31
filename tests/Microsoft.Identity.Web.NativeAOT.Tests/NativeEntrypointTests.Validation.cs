// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Validators;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed partial class NativeEntrypointTests
{
    private const string BearerProtocol = "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"AppToken\":true,\"UserToken\":true}}}}";

    [Theory]
    [InlineData("user")]
    [InlineData("federated-user")]
    [InlineData("b2b-user")]
    [InlineData("secret-service-principal")]
    [InlineData("certificate-service-principal")]
    [InlineData("system-managed-identity")]
    [InlineData("user-managed-identity")]
    [InlineData("post-wif")]
    [InlineData("obo")]
    public void BearerTokenProfilesAuthenticateThroughBothExports(string profile)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        string token = fixture.CreateToken(profile);

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.True(result.Status == 200, $"{result.Status}: {result.Challenge}; {string.Join("; ", result.Errors)}");
            Assert.Equal(token, result.SubjectToken);
            Assert.Equal("Access", result.SubjectTokenType);
            Assert.Equal("Bearer", result.Scheme);
            Assert.Equal("native-validation-correlation", result.Correlation);
            Assert.Null(result.Error);
            Assert.Null(result.Challenge);
            Assert.Empty(result.Errors);
            Assert.Contains(result.Claims, claim => claim.Key == "tid" && claim.Value == ValidationFixture.Tenant);
            Assert.Contains(result.Claims, claim => claim.Key == "name" && claim.Value == "Native \u03b1 user");
            Assert.Equal(new[] { "group-one", "group-two" },
                result.Claims.Where(claim => claim.Key == "groups").Select(claim => claim.Value));
            Assert.DoesNotContain(result.Claims, claim => claim.Key.StartsWith("http://schemas.", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("expired", NativeErrorCode.TokenExpired)]
    [InlineData("not-yet-valid", NativeErrorCode.TokenNotYetValid)]
    [InlineData("missing-expiration", NativeErrorCode.MissingExpirationTime)]
    [InlineData("invalid-lifetime", NativeErrorCode.NotBeforeAfterExpires)]
    [InlineData("wrong-audience", NativeErrorCode.InvalidAudience)]
    [InlineData("wrong-tenant", NativeErrorCode.InvalidIssuer)]
    [InlineData("wrong-cloud", NativeErrorCode.InvalidIssuer)]
    [InlineData("invalid-signature", NativeErrorCode.InvalidSignature)]
    [InlineData("unknown-key", NativeErrorCode.MissingSigningToken)]
    [InlineData("unsigned", NativeErrorCode.InvalidSignature)]
    [InlineData("malformed", NativeErrorCode.InvalidTokenFormat)]
    [InlineData("oversized", NativeErrorCode.InvalidTokenFormat)]
    [InlineData("invalid-azp", NativeErrorCode.InvalidTokenFormat)]
    [InlineData("numeric-tid", NativeErrorCode.InvalidIssuer)]
    public void InvalidTokensAreRejectedThroughBothExports(string failure, NativeErrorCode expected)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        string token = fixture.CreateToken("user", failure);

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.True(result.Status == 401, $"{result.Status}: {result.Challenge}; {string.Join("; ", result.Errors)}");
            Assert.Null(result.SubjectToken);
            Assert.Null(result.SubjectTokenType);
            Assert.Null(result.Scheme);
            Assert.Empty(result.Claims);
            Assert.Equal("native-validation-correlation", result.Correlation);
            Assert.NotNull(result.Error);
            Assert.StartsWith("Bearer", result.Challenge, StringComparison.Ordinal);
            Assert.Contains(result.Errors, error => error.Code == expected);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Basic credentials")]
    [InlineData("Bearer")]
    public void MissingBearerTokenReturnsChallengeWithoutClaims(string? authorization)
    {
        // Arrange
        using var fixture = new ValidationFixture();

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer(authorization, asynchronous);

            // Assert
            Assert.Equal(401, result.Status);
            Assert.Equal("Bearer", result.Challenge);
            Assert.Null(result.SubjectToken);
            Assert.Empty(result.Claims);
            Assert.NotEmpty(result.Errors);
        }
    }

    [Theory]
    [InlineData("app", "app", 200)]
    [InlineData("app", "user", 401)]
    [InlineData("app", null, 401)]
    [InlineData("user", "user", 200)]
    [InlineData("user", "app", 401)]
    [InlineData("user", null, 401)]
    [InlineData("default", null, 401)]
    [InlineData("default", "app", 200)]
    [InlineData("disabled", "app", 401)]
    [InlineData("both", null, 401)]
    [InlineData("both", "device", 401)]
    [InlineData("optional", null, 200)]
    [InlineData("optional", "app", 401)]
    [InlineData("optional", "user", 200)]
    public void BearerPolicyChecksTokenTypeWithoutInferringItFromRolesOrScopes(string allowed, string? type, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture(allowed switch
        {
            "app" => "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"AppToken\":true}}}}",
            "user" => "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"UserToken\":true}}}}",
            "both" => BearerProtocol,
            "disabled" => "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"AppToken\":false,\"UserToken\":false}}}}",
            "optional" => "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"UserToken\":true,\"AllowMissingIdTypeClaim\":true}}}}",
            _ => null,
        });
        string token = fixture.CreateToken("user", customize: payload =>
        {
            if (type is not null)
            {
                payload["idtyp"] = type;
            }
            else
            {
                payload.Remove("idtyp");
            }

            if (type == "app")
            {
                payload.Remove("scp");
            }
        });

        AssertPolicyOutcome(token, expected);
    }

    [Theory]
    [InlineData("\"InboundPolicies\":[{\"Label\":\"unconfigured\"}]")]
    [InlineData("\"Authority\":\"https://login.microsoftonline.com/common/v2.0\"")]
    [InlineData("\"Authority\":\"https://login.microsoftonline.com/organizations\"")]
    public void RequestOverridesDoNotRepairInvalidBasePolicies(string setting)
    {
        // Arrange
        using var fixture = new ValidationFixture(setting);
        string token = fixture.CreateToken("user");
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using var result = ValidateWithOverride(token, asynchronous, null, null, ValidationFixture.Tenant, null);

            // Assert
            Assert.Equal(500, result.Status);
            Assert.Null(result.SubjectToken);
            Assert.Empty(result.Claims);
        }
    }

    [Theory]
    [InlineData("ValidTenantIds", ValidationFixture.Tenant, 200)]
    [InlineData("ValidTenantIds", "*", 200)]
    [InlineData("ValidTenantIds", "other", 401)]
    [InlineData("ValidApplicationIds", "client-a", 200)]
    [InlineData("ValidApplicationIds", "other", 401)]
    [InlineData("ValidApplicationIds", "*", 200)]
    [InlineData("ValidApplicationIds", "44444444-4444-4444-4444-444444444444", 401)]
    public void BearerPoliciesCheckTenantAndCallerWithoutSubstitutingObjectId(string field, string allowed, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture($"\"{field}\":[\"{allowed}\"]");
        string token = fixture.CreateToken("obo", customize: claims => claims["azp"] = "CLIENT-A");

        AssertPolicyOutcome(token, expected);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("array")]
    [InlineData("different-azp")]
    [InlineData("invalid-idtyp")]
    [InlineData("missing-oid")]
    [InlineData("array-oid")]
    [InlineData("missing-tid")]
    public void RestrictedPoliciesRejectAmbiguousOrMalformedClaims(string scenario)
    {
        // Arrange
        using var fixture = new ValidationFixture("\"ValidApplicationIds\":[\"55555555-5555-5555-5555-555555555555\",\"123\"]");
        string token = fixture.CreateToken("obo", customize: claims =>
        {
            switch (scenario)
            {
                case "missing": claims.Remove("appid"); break;
                case "array": claims["appid"] = new[] { claims["appid"] }; break;
                case "different-azp": claims["azp"] = "different"; break;
                case "invalid-idtyp": claims["idtyp"] = new[] { "user" }; break;
                case "missing-oid": claims.Remove("oid"); break;
                case "array-oid": claims["oid"] = new[] { claims["oid"], "second" }; break;
                case "missing-tid": claims.Remove("tid"); break;
            }
        });

        AssertPolicyOutcome(token, 401);
    }

    [Theory]
    [InlineData(true, false, 401)]
    [InlineData(false, true, 200)]
    public void PolicyCanOverrideInheritedObjectIdRequirement(bool root, bool policy, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture($$"""
            {{BearerProtocol}},
            "AllowTokensWithoutOid": {{JsonSerializer.Serialize(root)}},
            "InboundPolicies": [{"Label":"reports","AllowTokensWithoutOid":{{JsonSerializer.Serialize(policy)}}}]
            """);
        string token = fixture.CreateToken("user", customize: claims => claims.Remove("oid"));

        AssertPolicyOutcome(token, expected);
    }

    [Fact]
    public void SingleClaimValuesUseIdentityModelStringConversion()
    {
        // Arrange
        using var fixture = new ValidationFixture("\"ValidApplicationIds\":[\"123\"]");
        string token = fixture.CreateToken("obo", customize: claims =>
        {
            claims["appid"] = 123;
            claims["oid"] = new[] { "one" };
        });

        AssertPolicyOutcome(token, 200);
    }

    private static void AssertPolicyOutcome(string token, int expected)
    {
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.Equal(expected, result.Status);
            if (expected == 200)
            {
                Assert.Equal(token, result.SubjectToken);
                Assert.Empty(result.Errors);
            }
            else
            {
                Assert.Null(result.SubjectToken);
                Assert.Empty(result.Claims);
                Assert.StartsWith("Bearer", result.Challenge, StringComparison.Ordinal);
                Assert.Contains(result.Errors, error => error.Code == NativeErrorCode.Other);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedPoliciesTryTheirOwnValidationOptions(bool allReject)
    {
        // Arrange
        using var fixture = new ValidationFixture(BearerProtocol + ",\"InboundPolicies\": [{\"Label\":\"first\"},{\"Label\":\"second\"}]");
        fixture.Options.TokenValidationParameters.ValidAudiences = ["another-audience"];
        var metadata = new PendingValidationMetadata(fixture.Metadata);
        metadata.Release();
        fixture.SetMetadata(metadata, index: 1);
        if (allReject)
        {
            fixture.GetOptions(1).TokenValidationParameters.ValidAudiences = ["also-wrong"];
        }

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous);

            // Assert
            Assert.Equal(allReject ? 401 : 200, result.Status);
            if (allReject)
            {
                Assert.Equal(2, result.Errors.Count);
                Assert.All(result.Errors, error => Assert.Equal(NativeErrorCode.InvalidAudience, error.Code));
                Assert.Null(result.SubjectToken);
                Assert.Empty(result.Claims);
            }
            else
            {
                Assert.NotNull(result.SubjectToken);
                Assert.Null(result.Challenge);
                Assert.Empty(result.Errors);
            }
        }
    }

    [Fact]
    public void SubjectTokenAndClaimsComeFromTheAcceptingPolicy()
    {
        // Arrange
        using var fixture = new ValidationFixture(BearerProtocol + "," + """
            "InboundPolicies": [
              { "Label": "first", "ValidApplicationIds": ["other"] },
              { "Label": "second", "ValidApplicationIds": ["accepted"] }
            ]
            """, policyCount: 2);
        string original = fixture.CreateToken("user");
        string accepted = fixture.CreateToken("user", customize: claims => claims["azp"] = "accepted");
        var events = fixture.GetOptions(1).Events;
        var existing = events.OnMessageReceived;
        events.OnMessageReceived = context =>
        {
            context.Token = accepted;
            return existing(context);
        };

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + original, asynchronous);

            // Assert
            Assert.Equal(200, result.Status);
            Assert.Equal(accepted, result.SubjectToken);
            Assert.Contains(result.Claims, claim => claim.Key == "azp" && claim.Value == "accepted");
            Assert.Empty(result.Errors);
        }
    }

    [Fact]
    public void ExecutionFailuresAreNotReportedAsInvalidCredentials()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        fixture.Options.Events.OnMessageReceived = _ => throw new InvalidOperationException("Synthetic service failure.");

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous);

            // Assert
            Assert.Equal(500, result.Status);
            Assert.Null(result.SubjectToken);
            Assert.Empty(result.Claims);
            Assert.Contains(result.Errors, error => error.Type == nameof(InvalidOperationException));
        }
    }

    [Fact]
    public unsafe void ValidationRequiresConfiguredInboundServices()
    {
        // Arrange
        ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = InvokeValidation(null, asynchronous);

            // Assert
            Assert.Equal(500, result.Status);
            Assert.Null(result.SubjectToken);
            Assert.Contains(result.Errors, error => error.Type == nameof(InvalidOperationException));
        }
    }

    [Fact]
    public unsafe void CompletedAsyncValidationCanCompleteInlineAndGeneratesCorrelation()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        var completion = new ValidationCompletion();
        GCHandle handle = GCHandle.Alloc(completion);
        try
        {
            delegate* unmanaged<NativeValidationInput*, delegate* unmanaged<NativeValidationResult*, void*, void>, void*, void> validate =
                &Entrypoint.IdWebValidateAsync;

            // Act
            validate(null, &ValidationCompleted, (void*)GCHandle.ToIntPtr(handle));

            // Assert
            Assert.True(completion.Ready.IsSet);
            using var result = new ValidationOutcome(completion.Result);
            Assert.Equal(1, completion.Count);
            Assert.Equal(401, result.Status);
            Assert.True(Guid.TryParse(result.Correlation, out _));
        }
        finally
        {
            handle.Free();
            completion.Ready.Dispose();
        }
    }

    [Theory]
    [InlineData("Authorization", 200)]
    [InlineData("aUtHoRiZaTiOn", 400)]
    public unsafe void AdditionalHeadersReplaceOnlyIdenticallyNamedDedicatedValues(string headerName, int expectedStatus)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        byte[] authorization = Encoding.UTF8.GetBytes("Bearer " + fixture.CreateToken("user") + "\0");
        byte[] name = Encoding.UTF8.GetBytes(headerName + "\0");
        byte[] dedicated = Encoding.UTF8.GetBytes("Basic credentials\0");
        fixed (byte* authorizationPointer = authorization)
        fixed (byte* namePointer = name)
        fixed (byte* dedicatedPointer = dedicated)
        {
            NativeRequestHeader header = new() { Name = namePointer, Value = authorizationPointer };
            NativeValidationInput input = new()
            {
                AuthorizationHeader = dedicatedPointer,
                AdditionalHeaderValues = &header,
                AdditionalHeaderValuesCount = 1,
            };

            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(expectedStatus, result.Status);
            }
        }
    }

    [Theory]
    [InlineData(null, "native-audience", ValidationFixture.Tenant, "client", 200)]
    [InlineData("REPORTS", null, null, null, 200)]
    [InlineData(" ", null, null, null, 200)]
    [InlineData(" ", "native-audience", null, null, 401)]
    [InlineData("reports", "other", null, null, 401)]
    [InlineData("reports", null, "other", null, 401)]
    [InlineData("reports", null, null, "other", 401)]
    [InlineData(null, null, null, "other", 401)]
    [InlineData("unknown", null, null, null, 401)]
    [InlineData("reports", "", null, null, 401)]
    [InlineData("reports", null, " ", null, 401)]
    [InlineData("reports", null, null, "*", 200)]
    public void RequestOverridesLimitAllSelectedPoliciesWithoutChangingSubsequentRequests(
        string? label, string? audience, string? tenant, string? caller, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture(BearerProtocol + ",\"InboundPolicies\":[{\"Label\":\"fallback\"},{\"Label\":\"reports\"}]", policyCount: 2);
        string token = fixture.CreateToken("user", customize: claims => claims["azp"] = "client");

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateWithOverride(token, asynchronous, label, audience, tenant, caller);
            using ValidationOutcome subsequent = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.Equal(200, subsequent.Status);
            Assert.Equal(expected, result.Status);
            if (expected == 401)
            {
                Assert.Null(result.SubjectToken);
                Assert.Empty(result.Claims);
                Assert.StartsWith("Bearer", result.Challenge, StringComparison.Ordinal);
                Assert.Contains(result.Errors, error => error.Code ==
                    (audience == "other" ? NativeErrorCode.InvalidAudience : NativeErrorCode.Other));
                string reason = (label, audience, tenant) switch
                {
                    ("unknown" or " ", _, _) => "which is not configured",
                    (_, "other", _) => "Audience validation failed",
                    (_, "", _) => "blank entry in 'Audiences'",
                    (_, _, not null) => "ValidTenantIds",
                    _ => "ValidApplicationIds",
                };
                Assert.Contains(reason, result.Error, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("audience")]
    [InlineData("split-audience")]
    [InlineData("tenant")]
    [InlineData("application")]
    [InlineData("wildcard")]
    public void RequestOverridesReplaceOnlySuppliedListsForOneRequest(string scenario)
    {
        // Arrange
        using var fixture = new ValidationFixture(scenario switch
        {
            "tenant" => "\"ValidTenantIds\":[\"other\"]",
            "application" or "wildcard" => "\"ValidApplicationIds\":[\"other\"]",
            _ => null,
        });
        string token = fixture.CreateToken("user", customize: claims =>
        {
            claims["appid"] = "client";
            if (scenario == "audience")
            {
                claims["aud"] = "outside";
            }
            else if (scenario == "split-audience")
            {
                claims["aud"] = new[] { "outside", "another" };
            }
        });

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateWithOverride(token, asynchronous, null,
                scenario.Contains("audience", StringComparison.Ordinal) ? "outside" : null,
                ValidationFixture.Tenant, scenario == "wildcard" ? "*" : "client");

            using ValidationOutcome subsequent = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.Equal(200, result.Status);
            Assert.Equal(token, result.SubjectToken);
            Assert.Equal(401, subsequent.Status);
        }
    }

    [Theory]
    [InlineData("expired", NativeErrorCode.TokenExpired)]
    [InlineData("invalid-signature", NativeErrorCode.InvalidSignature)]
    [InlineData("wrong-cloud", NativeErrorCode.InvalidIssuer)]
    public void AudienceReplacementPreservesTokenValidation(string failure, NativeErrorCode expected)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        string token = fixture.CreateToken("user", failure, claims => claims["aud"] = "replacement");
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using var result = ValidateWithOverride(token, asynchronous, null, "replacement", "*", "*");

            // Assert
            Assert.Equal(401, result.Status);
            Assert.Null(result.SubjectToken);
            Assert.Empty(result.Claims);
            Assert.Contains(result.Errors, error => error.Code == expected);
        }
    }

    [Fact]
    public void NamedPoliciesInheritOrReplaceProtocolAsAUnit()
    {
        // Arrange
        using var fixture = new ValidationFixture("""
            "Protocols":{"Bearer":{"TokenTypes":{"AccessToken":{"AppToken":true}}}},
            "InboundPolicies":[
                {"Label":"inherited"},
                {"Label":"local","Protocols":{"Bearer":{"TokenTypes":{"AccessToken":{"UserToken":true}}}}}
            ]
            """, policyCount: 2);
        string token = fixture.CreateToken("secret-service-principal");
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using var inherited = ValidateWithOverride(token, asynchronous, "inherited", null, null, null);
            using var local = ValidateWithOverride(token, asynchronous, "local", null, null, null);

            // Assert
            Assert.Equal(200, inherited.Status);
            Assert.Equal(401, local.Status);
            Assert.Contains("idtyp", local.Error, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("https://db.example.test/orders", 200)]
    [InlineData("https://a.db.example.test/orders", 401)]
    [InlineData("https://example.test/orders", 401)]
    [InlineData("https://db.example.test/other", 401)]
    [InlineData("http://db.example.test/orders", 401)]
    [InlineData("https://db.EXAMPLE.TEST/orders/", 200)]
    public void WildcardAudiencesMatchOneHttpsLabelAndHonorPolicyFlags(string audience, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture("""
            "Audience":"https://*.example.test/orders",
            "AllowAudienceCaseInsensitivity":true,"AllowAudienceTrailingSlashes":true
            """);
        string token = fixture.CreateToken("user", customize: claims => claims["aud"] = audience);
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using var configured = ValidateBearer("Bearer " + token, asynchronous);
            using var requested = ValidateWithOverride(token, asynchronous, null, "https://*.example.test/orders", null, null);
            using var bareStar = ValidateWithOverride(token, asynchronous, null, "*", null, null);

            // Assert
            Assert.Equal(expected, configured.Status);
            Assert.Equal(expected, requested.Status);
            Assert.Equal(401, bareStar.Status);
            Assert.Equal(NativeErrorCode.InvalidAudience, Assert.Single(bareStar.Errors).Code);
        }
    }

    [Fact]
    public void NamedOverrideSelectsFirstMatchingConfiguredLabel()
    {
        // Arrange
        using var fixture = new ValidationFixture(BearerProtocol + "," + """
            "InboundPolicies":[{"Label":"first","ValidTenantIds":["other"]},{"Label":"FIRST"}]
            """, policyCount: 2);
        string token = fixture.CreateToken("user");
        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using var selected = ValidateWithOverride(token, asynchronous, "FIRST", "native-audience", null, null);
            using var all = ValidateBearer("Bearer " + token, asynchronous);

            // Assert
            Assert.Equal(401, selected.Status);
            Assert.Equal(200, all.Status);
        }
    }

    [Theory]
    [InlineData("both", 200)]
    [InlineData("restricted", 401)]
    [InlineData("duplicate", 401)]
    [InlineData("unknown", 401)]
    [InlineData("mixed", 401)]
    [InlineData("empty", 401)]
    [InlineData("null-entry", 401)]
    [InlineData("all-empty", 200)]
    [InlineData("ordered", 200)]
    public unsafe void AllOverridesAreCheckedBeforeTryingAnyPolicy(string scenario, int expected)
    {
        // Arrange
        using var fixture = new ValidationFixture(
            BearerProtocol + ",\"InboundPolicies\":[{\"Label\":\"first\"},{\"Label\":\"second\",\"ValidApplicationIds\":[\"other\"]}]", policyCount: 2);
        string preferred = fixture.CreateToken("user", customize: claims => claims["azp"] = "preferred");
        fixture.GetOptions(1).Events.OnMessageReceived = context =>
        {
            context.Token = preferred;
            return Task.CompletedTask;
        };
        fixed (byte* authorization = Encoding.UTF8.GetBytes("Bearer " + fixture.CreateToken("user") + "\0"))
        fixed (byte* first = "first\0"u8)
        fixed (byte* second = "second\0"u8)
        fixed (byte* duplicate = "FIRST\0"u8)
        fixed (byte* unknown = "missing\0"u8)
        fixed (byte* wildcard = "*\0"u8)
        {
            NativeInboundPolicyOverride* items = stackalloc NativeInboundPolicyOverride[2];
            items[0] = new() { BasePolicyLabel = scenario is "restricted" or "both" ? second : first };
            items[1] = new()
            {
                BasePolicyLabel = scenario switch { "duplicate" => duplicate, "mixed" => null, "unknown" => unknown, "both" => first, _ => second },
            };
            byte* missing = null;
            byte** ids = stackalloc byte*[2] { first, wildcard };
            if (scenario == "ordered")
            {
                items[0] = new() { BasePolicyLabel = second, ValidApplicationIds = ids, ValidApplicationIdsCount = 2 };
                items[1] = new() { BasePolicyLabel = first };
            }
            else if (scenario == "all-empty")
            {
                items[0] = items[1] = default;
            }

            if (scenario is "empty" or "null-entry")
            {
                items[1].ValidTenantIds = &missing;
                items[1].ValidTenantIdsCount = scenario == "empty" ? 0u : 1u;
            }

            NativeValidationInput input = new()
            {
                AuthorizationHeader = authorization,
                InboundPolicyOverrides = items,
                InboundPolicyOverridesCount = scenario == "restricted" ? 1u : 2u,
            };
            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(expected, result.Status);
                if (scenario == "ordered")
                {
                    Assert.Equal(preferred, result.SubjectToken);
                }

                if (expected == 401)
                {
                    Assert.Null(result.SubjectToken);
                    Assert.Empty(result.Claims);
                    Assert.Contains(result.Errors, error => error.Code == NativeErrorCode.Other);
                }
            }
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ValidatedClaimsPreserveCallerIdentityAndTicketInputs(bool versionOne, bool overage)
    {
        // Arrange
        const string client = "55555555-5555-5555-5555-555555555555";
        using var fixture = new ValidationFixture(
            "\"Protocols\":{\"Bearer\":{\"TokenTypes\":{\"AccessToken\":{\"UserToken\":true,\"AllowMissingIdTypeClaim\":true}}}}," +
            $"\"ValidApplicationIds\":[\"{client}\"],\"AllowAudienceCaseInsensitivity\":true,\"AllowAudienceTrailingSlashes\":true",
            versionOne: versionOne);
        string token = fixture.CreateToken("obo", customize: claims =>
        {
            claims["iss"] = fixture.Metadata.Issuer;
            claims["ver"] = versionOne ? "1.0" : "2.0";
            claims["aud"] = "NATIVE-AUDIENCE/";
            claims["amr"] = new[] { "pwd", "mfa" };
            claims["acrs"] = new[] { "c1", "urn:sql:server" };
            claims["upn"] = "user-\u03b1@example.test";
            claims.Remove("idtyp");
            claims.Remove("nbf");
            if (!versionOne)
            {
                claims.Remove("appid");
                claims["azp"] = client;
            }

            if (overage)
            {
                claims.Remove("groups");
                claims["hasgroups"] = true;
                claims["_claim_names"] = new { groups = "src1" };
                claims["_claim_sources"] = new { src1 = new { endpoint = "https://example.test/groups" } };
                claims["extension"] = new string('x', 65536);
            }
        });

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateWithOverride(token, asynchronous, null, "native-audience", null, client);

            // Assert
            Assert.True(result.Status == 200, string.Join("; ", result.Errors));
            Assert.Equal(token, result.SubjectToken);
            var claims = result.Claims.ToLookup(pair => pair.Key, pair => pair.Value);
            Assert.Equal(client, Assert.Single(claims[versionOne ? "appid" : "azp"]));
            Assert.Empty(claims[versionOne ? "azp" : "appid"]);
            Assert.Equal("44444444-4444-4444-4444-444444444444", Assert.Single(claims["oid"]));
            Assert.Empty(claims["idtyp"]);
            Assert.Equal("user-\u03b1@example.test", Assert.Single(claims["upn"]));
            Assert.Equal(new[] { "pwd", "mfa" }, claims["amr"]);
            Assert.Equal(new[] { "c1", "urn:sql:server" }, claims["acrs"]);
            if (overage)
            {
                Assert.Empty(claims["groups"]);
                Assert.Equal("true", Assert.Single(claims["hasgroups"]));
                Assert.Equal("""{"groups":"src1"}""", Assert.Single(claims["_claim_names"]));
                Assert.Equal("""{"src1":{"endpoint":"https://example.test/groups"}}""", Assert.Single(claims["_claim_sources"]));
                Assert.Equal(65536, Assert.Single(claims["extension"]).Length);
            }
            else
            {
                Assert.Equal(new[] { "group-one", "group-two" }, claims["groups"]);
            }
        }
    }

    private static unsafe ValidationOutcome ValidateWithOverride(
        string token, bool asynchronous, string? label, string? audience, string? tenant, string? caller)
    {
        static byte[]? Encode(string? value) => value is null ? null : Encoding.UTF8.GetBytes(value + "\0");

        fixed (byte* header = Encode("Bearer " + token))
        fixed (byte* name = Encode(label))
        fixed (byte* aud = Encode(audience))
        fixed (byte* tid = Encode(tenant))
        fixed (byte* app = Encode(caller))
        {
            byte* audienceValue = aud;
            byte* tenantValue = tid;
            byte* applicationValue = app;
            NativeInboundPolicyOverride item = new()
            {
                BasePolicyLabel = name,
                Audiences = aud is null ? null : &audienceValue,
                AudiencesCount = 1,
                ValidTenantIds = tid is null ? null : &tenantValue,
                ValidTenantIdsCount = 1,
                ValidApplicationIds = app is null ? null : &applicationValue,
                ValidApplicationIdsCount = 1,
            };
            NativeValidationInput input = new() { AuthorizationHeader = header, InboundPolicyOverrides = &item, InboundPolicyOverridesCount = 1 };
            return InvokeValidation(&input, asynchronous);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(257)]
    [InlineData(uint.MaxValue)]
    public unsafe void ValidationIgnoresNullHeaderArrays(uint count)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        NativeValidationInput input = new() { AdditionalHeaderValuesCount = count };

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = InvokeValidation(&input, asynchronous);

            // Assert
            Assert.Equal(401, result.Status);
            Assert.Null(result.SubjectToken);
        }
    }

    [Theory]
    [InlineData("https://user:password@api.example.test/", "GET", "X-Test", "value")]
    [InlineData("https://api.example.test/#fragment", "GET", "X-Test", "value")]
    [InlineData("https://api.example.test/", "GET POST", "X-Test", "value")]
    [InlineData("https://api.example.test/", "GET", "invalid:name", "value")]
    [InlineData("https://api.example.test/", "GET", "X-Test", "value\r\nInjected: true")]
    [InlineData("ftp://api.example.test/path", "GET", "X-Test", "value")]
    [InlineData("urn:example:value", null, "X-Test", "value")]
    [InlineData("file://api.example.test/path", null, "X-Test", "value")]
    [InlineData("", "", "", "")]
    [InlineData(null, null, null, "ignored")]
    [InlineData(null, null, "X-Test", null)]
    public unsafe void BearerValidationAcceptsRequestMetadataLikeMise(string? uri, string? method, string? name, string? value)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        string? observedMethod = null;
        string? observedValue = null;
        var existing = fixture.Options.Events.OnMessageReceived;
        fixture.Options.Events.OnMessageReceived = context =>
        {
            observedMethod = context.Request.Method;
            observedValue = name is null ? null : context.Request.Headers[name].ToString();
            return existing(context);
        };
        byte[] authorization = Encoding.UTF8.GetBytes("Bearer " + fixture.CreateToken("user") + "\0");
        byte[]? uriBytes = uri is null ? null : Encoding.UTF8.GetBytes(uri + "\0");
        byte[]? methodBytes = method is null ? null : Encoding.UTF8.GetBytes(method + "\0");
        byte[]? nameBytes = name is null ? null : Encoding.UTF8.GetBytes(name + "\0");
        byte[]? valueBytes = value is null ? null : Encoding.UTF8.GetBytes(value + "\0");
        fixed (byte* authorizationPointer = authorization)
        fixed (byte* uriPointer = uriBytes)
        fixed (byte* methodPointer = methodBytes)
        fixed (byte* namePointer = nameBytes)
        fixed (byte* valuePointer = valueBytes)
        {
            NativeRequestHeader header = new() { Name = namePointer, Value = valuePointer };
            NativeValidationInput input = new()
            {
                AuthorizationHeader = authorizationPointer,
                OriginalUriHeader = uriPointer,
                OriginalMethodHeader = methodPointer,
                AdditionalHeaderValues = &header,
                AdditionalHeaderValuesCount = 1,
            };

            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(200, result.Status);
                Assert.Equal(method ?? string.Empty, observedMethod);
                Assert.Equal(name is null ? null : value ?? string.Empty, observedValue);
            }
        }
    }

    [Fact]
    public unsafe void ValidationRejectsRelativeOriginalUri()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        byte[] uri = Encoding.UTF8.GetBytes("relative\0");
        fixed (byte* pointer = uri)
        {
            NativeValidationInput input = new() { OriginalUriHeader = pointer };
            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(400, result.Status);
                Assert.Null(result.SubjectToken);
            }
        }
    }

    [Fact]
    public unsafe void ValidationAcceptsMoreThan256AdditionalHeaders()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        byte[] authorization = Encoding.UTF8.GetBytes("Bearer " + fixture.CreateToken("user") + "\0");
        byte[] name = Encoding.UTF8.GetBytes("Authorization\0");
        var headers = new NativeRequestHeader[257];
        fixed (byte* authorizationPointer = authorization)
        fixed (byte* namePointer = name)
        fixed (NativeRequestHeader* headerPointer = headers)
        {
            headers[^1] = new() { Name = namePointer, Value = authorizationPointer };
            NativeValidationInput input = new() { AdditionalHeaderValues = headerPointer, AdditionalHeaderValuesCount = (uint)headers.Length };
            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(200, result.Status);
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    public unsafe void ValidationGeneratesCorrelationOnlyWhenNullOrEmpty(string? correlation)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        byte[]? bytes = correlation is null ? null : Encoding.UTF8.GetBytes(correlation + "\0");
        fixed (byte* pointer = bytes)
        {
            NativeValidationInput input = new() { IdWebCorrelationId = pointer };
            foreach (bool asynchronous in new[] { false, true })
            {
                // Act
                using ValidationOutcome result = InvokeValidation(&input, asynchronous);

                // Assert
                Assert.Equal(401, result.Status);
                if (string.IsNullOrEmpty(correlation))
                {
                    Assert.True(Guid.TryParse(result.Correlation, out _));
                }
                else
                {
                    Assert.Equal(correlation, result.Correlation);
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidationMarshalsClaimsContainingEmbeddedZerosLikeMise(bool asynchronous)
    {
        // Arrange
        using var fixture = new ValidationFixture();
        string token = fixture.CreateToken("user", "null-claim");

        // Act
        using ValidationOutcome result = ValidateBearer("Bearer " + token, asynchronous);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(token, result.SubjectToken);
        Assert.Contains(new KeyValuePair<string, string>("name", "name"), result.Claims);
        byte[] expected = Encoding.UTF8.GetBytes("name\0suffix\0");
        Assert.Equal(expected, result.ReadClaimValueBytes("name", expected.Length));
    }

    [Fact]
    public void SynchronousValidationDoesNotCaptureCallerSynchronizationContext()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        SynchronizationContext? previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new RejectingValidationSynchronizationContext());

            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous: false);

            // Assert
            Assert.Equal(200, result.Status);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public unsafe void PendingAsyncValidationCopiesInputsAndKeepsRetiredEnvironmentAlive()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        var metadata = new PendingValidationMetadata(fixture.Metadata);
        fixture.SetMetadata(metadata);
        (string? Uri, string? Method, string? Correlation) observed = default;
        var existing = fixture.Options.Events.OnMessageReceived;
        fixture.Options.Events.OnMessageReceived = context =>
        {
            var request = context.Request;
            observed = ($"{request.Scheme}://{request.Host}{request.Path}{request.QueryString}",
                request.Method, context.HttpContext.TraceIdentifier);
            return existing(context);
        };
        string token = fixture.CreateToken("user", customize: claims => claims["aud"] = "pending-audience");
        byte[] authorization = Encoding.UTF8.GetBytes("Bearer " + token + "\0");
        byte[] correlation = Encoding.UTF8.GetBytes("copied-correlation\0");
        byte[] name = Encoding.UTF8.GetBytes("Authorization\0");
        byte[] uri = Encoding.UTF8.GetBytes("https://api.example.test/original?query=one\0");
        byte[] method = Encoding.UTF8.GetBytes("POST\0");
        byte[] audience = Encoding.UTF8.GetBytes("pending-audience\0");
        var completion = new ValidationCompletion();
        GCHandle handle = GCHandle.Alloc(completion);
        try
        {
            fixed (byte* authorizationPointer = authorization)
            fixed (byte* correlationPointer = correlation)
            fixed (byte* namePointer = name)
            fixed (byte* uriPointer = uri)
            fixed (byte* methodPointer = method)
            fixed (byte* audiencePointer = audience)
            {
                byte* value = audiencePointer;
                NativeInboundPolicyOverride item = new() { Audiences = &value, AudiencesCount = 1 };
                NativeRequestHeader header = new() { Name = namePointer, Value = authorizationPointer };
                NativeValidationInput input = new()
                {
                    InboundPolicyOverrides = &item,
                    InboundPolicyOverridesCount = 1,
                    AdditionalHeaderValues = &header,
                    AdditionalHeaderValuesCount = 1,
                    IdWebCorrelationId = correlationPointer,
                    OriginalUriHeader = uriPointer,
                    OriginalMethodHeader = methodPointer,
                };
                delegate* unmanaged<NativeValidationInput*, delegate* unmanaged<NativeValidationResult*, void*, void>, void*, void> validate =
                    &Entrypoint.IdWebValidateAsync;

                // Act
                validate(&input, &ValidationCompleted, (void*)GCHandle.ToIntPtr(handle));
                Assert.False(completion.Ready.IsSet);
                foreach (byte[] bytes in new[] { authorization, correlation, name, uri, method, audience })
                {
                    Array.Fill(bytes, (byte)'x');
                }

                header = default;
                item = default;
                value = null;
                input = default;
                fixture.Options.Events.OnMessageReceived = existing;
                var ready = new PendingValidationMetadata(fixture.Metadata);
                ready.Release();
                fixture.SetMetadata(ready);
                using var concurrent = ValidateBearer("Bearer " + token, asynchronous: true);
                Assert.Equal(401, concurrent.Status);
                Assert.Equal(NativeErrorCode.InvalidAudience, Assert.Single(concurrent.Errors).Code);
                ConfigureValidation(ValidationFixture.Configuration());
                Assert.True(fixture.Environment.TryRetain());
                fixture.Environment.Release();
                metadata.Release();

                // Assert
                Assert.True(completion.Ready.Wait(TimeSpan.FromSeconds(15)));
                using var result = new ValidationOutcome(completion.Result);
                completion.Result = IntPtr.Zero;
                Assert.Equal(1, completion.Count);
                Assert.Equal(200, result.Status);
                Assert.Equal(token, result.SubjectToken);
                Assert.Equal("copied-correlation", result.Correlation);
                Assert.Equal(new Uri("https://api.example.test/original?query=one"), new Uri(observed.Uri!));
                Assert.Equal("POST", observed.Method);
                Assert.Equal("copied-correlation", observed.Correlation);
                Assert.False(fixture.Environment.TryRetain());
            }
        }
        finally
        {
            metadata.Release();
            if (!completion.Ready.IsSet)
            {
                Assert.True(completion.Ready.Wait(TimeSpan.FromSeconds(15)));
            }

            if (completion.Result != IntPtr.Zero)
            {
                using var result = new ValidationOutcome(completion.Result);
            }

            handle.Free();
            completion.Ready.Dispose();
        }
    }

    private static unsafe ValidationOutcome ValidateBearer(string? authorization, bool asynchronous)
    {
        byte[]? header = authorization is null ? null : Encoding.UTF8.GetBytes(authorization + "\0");
        byte[] correlation = Encoding.UTF8.GetBytes("native-validation-correlation\0");
        fixed (byte* headerPointer = header)
        fixed (byte* correlationPointer = correlation)
        {
            NativeValidationInput input = new() { AuthorizationHeader = headerPointer, IdWebCorrelationId = correlationPointer };
            return InvokeValidation(&input, asynchronous);
        }
    }

    private static unsafe ValidationOutcome InvokeValidation(NativeValidationInput* input, bool asynchronous)
    {
        if (!asynchronous)
        {
            delegate* unmanaged<NativeValidationInput*, NativeValidationResult*> validate = &Entrypoint.IdWebValidate;
            return new ValidationOutcome((IntPtr)validate(input));
        }

        var completion = new ValidationCompletion();
        GCHandle handle = GCHandle.Alloc(completion);
        try
        {
            delegate* unmanaged<NativeValidationInput*, delegate* unmanaged<NativeValidationResult*, void*, void>, void*, void> validate =
                &Entrypoint.IdWebValidateAsync;
            validate(input, &ValidationCompleted, (void*)GCHandle.ToIntPtr(handle));
            Assert.True(completion.Ready.Wait(TimeSpan.FromSeconds(15)));
            Assert.Equal(1, completion.Count);
            return new ValidationOutcome(completion.Result);
        }
        finally
        {
            handle.Free();
            completion.Ready.Dispose();
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe void ValidationCompleted(NativeValidationResult* result, void* context)
    {
        var completion = (ValidationCompletion)GCHandle.FromIntPtr((IntPtr)context).Target!;
        completion.Result = (IntPtr)result;
        Interlocked.Increment(ref completion.Count);
        completion.Ready.Set();
    }

    private static unsafe NativeEnvironment ConfigureValidation(string json, int expectedCode = 0)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json + "\0");
        fixed (byte* pointer = bytes)
        {
            delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
            AssertControl(configure(pointer, null), expectedCode);
        }

        return ValidationRuntime.Environment;
    }

    private static NativeRuntime ValidationRuntime => (NativeRuntime)typeof(Entrypoint)
        .GetField("s_runtime", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private sealed class ValidationFixture : IDisposable
    {
        internal const string Tenant = "22222222-2222-2222-2222-222222222222";
        private const string Issuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
        private readonly RSA _rsa = RSA.Create(2048);
        private readonly RsaSecurityKey _key;

        internal ValidationFixture(string? setting = null, int policyCount = 1, bool versionOne = false,
            MetadataEndpoint? endpoint = null)
        {
            _key = new RsaSecurityKey(_rsa) { KeyId = "native-validation-key" };
            Metadata = new OpenIdConnectConfiguration { Issuer = versionOne ? "https://sts.windows.net/" + Tenant + "/" : Issuer };
            Metadata.SigningKeys.Add(_key);
            if (endpoint is not null)
            {
                endpoint.Publish(_key);
                StartupResult = ValidationRuntime.Configure(Configuration(setting), "AzureAd", () => endpoint);
                Environment = ValidationRuntime.Environment;
                Options = GetOptions(0);
                return;
            }

            Environment = ConfigureValidation(Configuration(setting));
            Options = GetOptions(0);
            var metadata = new PendingValidationMetadata(Metadata);
            metadata.Release();
            for (int i = 0; i < policyCount; i++)
            {
                SetMetadata(metadata, i);
            }
        }

        internal NativeControlErrorCode StartupResult { get; }
        internal NativeEnvironment Environment { get; }
        internal JwtBearerOptions Options { get; }
        internal OpenIdConnectConfiguration Metadata { get; }

        internal JwtBearerOptions GetOptions(int index) =>
            Environment.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get("IdWeb.Native.Bearer." + index);

        internal void SetMetadata(PendingValidationMetadata metadata, int index = 0)
        {
            JwtBearerOptions options = GetOptions(index);
            options.ConfigurationManager = metadata;
            options.TokenValidationParameters.IssuerValidator =
                AadIssuerValidator.GetAadIssuerValidator(Issuer, null, _ => metadata).Validate;
        }

        internal static string Configuration(string? setting = null) => $$"""
            {
              "AzureAd": {
                "ClientId": "native-api",
                "Authority": "{{Issuer}}",
                "Audiences": ["native-audience"]{{(setting is null ? "" : "," + setting)}}
              }
            }
            """;

        internal string CreateToken(string profile, string? failure = null, Action<Dictionary<string, object>>? customize = null,
            RsaSecurityKey? signingKey = null)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var payload = new Dictionary<string, object>
            {
                ["iss"] = failure switch
                {
                    "wrong-tenant" => "https://login.microsoftonline.com/33333333-3333-3333-3333-333333333333/v2.0",
                    "wrong-cloud" => "https://login.microsoftonline.us/" + Tenant + "/v2.0",
                    _ => Issuer,
                },
                ["aud"] = failure == "wrong-audience" ? "another-audience" : "native-audience",
                ["tid"] = Tenant,
                ["ver"] = "2.0",
                ["oid"] = "44444444-4444-4444-4444-444444444444",
                ["appid"] = "55555555-5555-5555-5555-555555555555",
                ["name"] = failure == "null-claim" ? "name\0suffix" : "Native \u03b1 user",
                ["groups"] = new[] { "group-one", "group-two" },
                ["nbf"] = failure switch { "not-yet-valid" => now + 3600, "expired" => now - 7200, _ => now - 60 },
                ["exp"] = failure switch { "expired" => now - 3600, "invalid-lifetime" => now - 120, _ => now + 7200 },
            };
            if (failure == "missing-expiration")
            {
                payload.Remove("exp");
            }
            else if (failure == "invalid-azp")
            {
                payload["azp"] = false;
            }
            else if (failure == "numeric-tid")
            {
                payload["tid"] = 123;
            }
            else if (failure == "oversized")
            {
                payload["extension"] = new string('x', new JsonWebTokenHandler().MaximumTokenSizeInBytes);
            }

            if (profile is "user" or "federated-user" or "b2b-user" or "obo")
            {
                payload["idtyp"] = "user";
                payload["scp"] = "access_as_user";
            }
            else
            {
                payload["idtyp"] = "app";
            }

            if (profile == "federated-user")
            {
                payload["idp"] = "https://federation.example.test/";
            }

            if (profile == "b2b-user")
            {
                payload["idp"] = "https://sts.windows.net/66666666-6666-6666-6666-666666666666/";
            }

            if (profile.Contains("managed-identity", StringComparison.Ordinal))
            {
                payload["xms_mirid"] = profile;
            }

            if (profile == "post-wif")
            {
                payload["azp"] = payload["appid"];
            }

            customize?.Invoke(payload);
            string json = JsonSerializer.Serialize(payload);
            if (failure == "malformed")
            {
                return "not-a-jwt";
            }

            if (failure == "unsigned")
            {
                return Base64UrlEncoder.Encode("""{"alg":"none"}""") + "." + Base64UrlEncoder.Encode(json) + ".";
            }

            var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
            if (failure is "invalid-signature" or "unknown-key")
            {
                using RSA other = RSA.Create(2048);
                var key = new RsaSecurityKey(other) { KeyId = failure == "unknown-key" ? "other-key" : _key.KeyId };
                return handler.CreateToken(json, new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
            }

            return handler.CreateToken(json, new SigningCredentials(signingKey ?? _key, SecurityAlgorithms.RsaSha256));
        }

        public void Dispose() => _rsa.Dispose();
    }

    private sealed class ValidationCompletion
    {
        internal ManualResetEventSlim Ready { get; } = new();
        internal IntPtr Result;
        internal int Count;
    }

    private sealed unsafe class ValidationOutcome : IDisposable
    {
        private readonly NativeValidationResult* _result;

        internal ValidationOutcome(IntPtr result)
        {
            Assert.NotEqual(IntPtr.Zero, result);
            _result = (NativeValidationResult*)result;
        }

        internal int Status => _result->HttpResponseStatusCode;
        internal string? SubjectToken => Read(_result->SubjectToken);
        internal string? SubjectTokenType => Read(_result->SubjectTokenType);
        internal string? Scheme => Read(_result->AuthenticationScheme);
        internal string? Correlation => Read(_result->CorrelationId);
        internal string? Error => Read(_result->ErrorDescription);
        internal string? Challenge => Read(_result->WWWAuthenticate);
        internal IReadOnlyList<KeyValuePair<string, string>> Claims
        {
            get
            {
                var claims = new List<KeyValuePair<string, string>>();
                for (int i = 0; i < _result->SubjectClaimsCount; i++)
                {
                    claims.Add(new(Read(_result->SubjectClaims[i].Name)!, Read(_result->SubjectClaims[i].Value)!));
                }

                return claims;
            }
        }

        internal IReadOnlyList<(string? Type, NativeErrorCode Code, string? Message)> Errors
        {
            get
            {
                var errors = new List<(string?, NativeErrorCode, string?)>();
                for (int i = 0; i < _result->ErrorCount; i++)
                {
                    errors.Add((Read(_result->Errors[i].ErrorType), (NativeErrorCode)_result->Errors[i].ErrorCode,
                        Read(_result->Errors[i].ErrorMessage)));
                }

                return errors;
            }
        }

        private static string? Read(byte* pointer) => Marshal.PtrToStringUTF8((IntPtr)pointer);

        internal byte[] ReadClaimValueBytes(string name, int length)
        {
            for (int i = 0; i < _result->SubjectClaimsCount; i++)
            {
                if (Read(_result->SubjectClaims[i].Name) == name)
                {
                    return new ReadOnlySpan<byte>(_result->SubjectClaims[i].Value, length).ToArray();
                }
            }

            throw new InvalidOperationException("The requested claim is absent.");
        }

        public void Dispose()
        {
            delegate* unmanaged<NativeValidationResult*, void> free = &Entrypoint.IdWebFreeValidationResult;
            free(_result);
        }
    }

    private sealed class PendingValidationMetadata(OpenIdConnectConfiguration configuration)
        : BaseConfigurationManager, IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly TaskCompletionSource<OpenIdConnectConfiguration> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        [SuppressMessage("Usage", "VSTHRD003", Justification = "The test deliberately holds metadata until it has overwritten inputs and reconfigured the host.")]
        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) => _ready.Task;

        [SuppressMessage("Usage", "VSTHRD003", Justification = "The test deliberately holds metadata until it has overwritten inputs and reconfigured the host.")]
        public override async Task<BaseConfiguration> GetBaseConfigurationAsync(CancellationToken cancel) =>
            await _ready.Task.ConfigureAwait(false);

        public override void RequestRefresh() { }

        internal void Release() => _ready.TrySetResult(configuration);
    }

    private sealed class RejectingValidationSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) =>
            throw new InvalidOperationException("Validation captured the caller synchronization context.");
    }
}
