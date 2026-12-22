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
    [InlineData("\"ValidTenantIds\": [\"allowed-tenant\"]")]
    [InlineData("\"ValidApplicationIds\": [\"allowed-client\"]")]
    [InlineData("\"Protocols\": {\"Bearer\": {\"TokenTypes\": {\"AccessToken\": {\"AppToken\": true}}}}")]
    [InlineData("\"Protocols\": {\"Bearer\": {\"TokenTypes\": {\"AccessToken\": {\"UserToken\": true}}}}")]
    [InlineData("\"InboundPolicies\": [{\"Label\":\"unrestricted\"},{\"Label\":\"restricted\",\"ValidApplicationIds\":[\"allowed-client\"]}]")]
    public void DeferredConfiguredRestrictionsCannotBeSilentlyIgnored(string setting)
    {
        // Arrange
        using var fixture = new ValidationFixture(setting);

        foreach (bool asynchronous in new[] { false, true })
        {
            // Act
            using ValidationOutcome result = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous);

            // Assert
            Assert.Equal(400, result.Status);
            Assert.Null(result.SubjectToken);
            Assert.Empty(result.Claims);
            Assert.Contains(result.Errors, error => error.Type == nameof(NotSupportedException));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamedPoliciesTryTheirOwnValidationOptions(bool allReject)
    {
        // Arrange
        using var fixture = new ValidationFixture("\"InboundPolicies\": [{\"Label\":\"first\"},{\"Label\":\"second\"}]");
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

    [Fact]
    public unsafe void ValidationRejectsNarrowingOverridesBeforeSubmission()
    {
        // Arrange
        using var fixture = new ValidationFixture();
        NativeInboundPolicyOverride policyOverride = default;
        NativeValidationInput input = new() { InboundPolicyOverrides = &policyOverride, InboundPolicyOverridesCount = 1 };

        // Act
        using ValidationOutcome result = InvokeValidation(&input, asynchronous: true);

        // Assert
        Assert.Equal(400, result.Status);
        Assert.Null(result.SubjectToken);
        Assert.Contains(result.Errors, error => error.Type == nameof(NotSupportedException));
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
        string token = fixture.CreateToken("user");
        byte[] authorization = Encoding.UTF8.GetBytes("Bearer " + token + "\0");
        byte[] correlation = Encoding.UTF8.GetBytes("copied-correlation\0");
        byte[] name = Encoding.UTF8.GetBytes("Authorization\0");
        byte[] uri = Encoding.UTF8.GetBytes("https://api.example.test/original?query=one\0");
        byte[] method = Encoding.UTF8.GetBytes("POST\0");
        var completion = new ValidationCompletion();
        GCHandle handle = GCHandle.Alloc(completion);
        try
        {
            fixed (byte* authorizationPointer = authorization)
            fixed (byte* correlationPointer = correlation)
            fixed (byte* namePointer = name)
            fixed (byte* uriPointer = uri)
            fixed (byte* methodPointer = method)
            {
                NativeRequestHeader header = new() { Name = namePointer, Value = authorizationPointer };
                NativeValidationInput input = new()
                {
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
                foreach (byte[] bytes in new[] { authorization, correlation, name, uri, method })
                {
                    Array.Fill(bytes, (byte)'x');
                }

                header = default;
                input = default;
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

    private static unsafe NativeEnvironment ConfigureValidation(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json + "\0");
        fixed (byte* pointer = bytes)
        {
            delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
            AssertControl(configure(pointer, null), 0);
        }

        var runtime = (NativeRuntime)typeof(Entrypoint)
            .GetField("s_runtime", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        return runtime.Environment;
    }

    private sealed class ValidationFixture : IDisposable
    {
        internal const string Tenant = "22222222-2222-2222-2222-222222222222";
        private const string Issuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
        private readonly RSA _rsa = RSA.Create(2048);
        private readonly RsaSecurityKey _key;

        internal ValidationFixture(string? setting = null)
        {
            _key = new RsaSecurityKey(_rsa) { KeyId = "native-validation-key" };
            Metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
            Metadata.SigningKeys.Add(_key);
            Environment = ConfigureValidation(Configuration(setting));
            Options = GetOptions(0);
            var metadata = new PendingValidationMetadata(Metadata);
            metadata.Release();
            SetMetadata(metadata);
        }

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

        internal string CreateToken(string profile, string? failure = null)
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

            if (profile is "user" or "federated-user" or "b2b-user" or "obo")
            {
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

            return handler.CreateToken(json, new SigningCredentials(_key, SecurityAlgorithms.RsaSha256));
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
