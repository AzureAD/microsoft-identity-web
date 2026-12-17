// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed class NativeDownstreamTests
{
    [Fact]
    public async Task AppCallUsesManagedAcquisitionAndRequestOverridesAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        const string clientId = "55555555-5555-5555-5555-555555555555";
        const string tenant = "66666666-6666-6666-6666-666666666666";
        NativeDownstreamApiRequest request = CreateRequest(
            body: """{"message":"hello π"}""", contentType: "application/problem+json", accept: "application/json",
            path: "overridden?q=1", scope: "api://changed/.default", tenant: tenant, clientId: clientId,
            certificate: NativeHeaderAcquisitionTests.CreateCertificate(), clientClaims: """{"native_test":"http"}""");

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(request, environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(202, result.Status);
        Assert.Equal("""{"accepted":true}""", result.Body);
        Assert.Equal(request.CorrelationId.ToString("D"), result.Correlation);
        var apiRequest = Assert.Single(server.DownstreamRequests);
        Assert.Equal("POST", apiRequest.Method);
        Assert.Equal("https://api.example.test/v1/overridden?q=1", apiRequest.Url);
        Assert.Equal("Bearer access-token", apiRequest.Authorization);
        Assert.Equal("""{"message":"hello π"}""", apiRequest.Body);
        Assert.Contains("application/problem+json", apiRequest.ContentType!, StringComparison.Ordinal);
        Assert.Equal("application/json", apiRequest.Accept);
        var tokenRequest = Assert.Single(server.Bodies);
        Assert.Equal(clientId, tokenRequest["client_id"]);
        Assert.Contains(tenant, Assert.Single(server.TokenUrls), StringComparison.Ordinal);
        Assert.Contains("api://changed/.default", tokenRequest["scope"], StringComparison.Ordinal);
        Assert.Equal("http", new JsonWebToken(tokenRequest["client_assertion"]).GetClaim("native_test").Value);
    }

    [Fact]
    public async Task UserOboUsesIndependentHostSignedApplicationAssertionAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        string subject = NativeHeaderAcquisitionTests.CreateJwt("host-user");
        string assertion = NativeHeaderAcquisitionTests.CreateJwt("11111111-1111-1111-1111-111111111111");
        NativeDownstreamApiRequest request = CreateRequest("Obo", subject: subject, assertion: assertion);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(request, environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(202, result.Status);
        var body = Assert.Single(server.Bodies);
        Assert.Equal("on_behalf_of", body["requested_token_use"]);
        Assert.Equal(subject, body["assertion"]);
        Assert.Equal(assertion, body["client_assertion"]);
        Assert.Equal("Bearer access-token", Assert.Single(server.DownstreamRequests).Authorization);
    }

    [Fact]
    public async Task AnonymousServiceDoesNotAcquireTokenAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest("Anonymous"), environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(202, result.Status);
        Assert.Empty(server.Bodies);
        Assert.Null(Assert.Single(server.DownstreamRequests).Authorization);
    }

    [Fact]
    public async Task HttpRejectsAutomaticOboSessionAllocationAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest("Obo", subject: NativeHeaderAcquisitionTests.CreateJwt("host-user"), session: "AllocateForMe"),
            environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(400, result.Status);
        Assert.Empty(server.Bodies);
        Assert.Empty(server.DownstreamRequests);
    }

    [Theory]
    [InlineData("Exact", "https://other.example/path")]
    [InlineData("Exact", "//other.example/path")]
    [InlineData("Exact", "original#fragment")]
    [InlineData("Obo", null)]
    [InlineData("Unsupported", null)]
    [InlineData("exact", null)]
    public async Task InvalidDestinationFlowOrSelectorDoesNotSendAsync(string service, string? path)
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(service, path: path), environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(400, result.Status);
        Assert.Empty(server.Bodies);
        Assert.Empty(server.DownstreamRequests);
    }

    [Fact]
    public async Task NonSuccessRetainsDownstreamBodyAndChallengeAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer
        {
            DownstreamResponse = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("denied") };
                response.Headers.WwwAuthenticate.ParseAdd("Bearer realm=\"test\"");
                return Task.FromResult(response);
            },
        };
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(), environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(403, result.Status);
        Assert.Equal("denied", result.Body);
        Assert.Equal("denied", result.Error);
        Assert.Equal("Bearer realm=\"test\"", result.Challenge);
    }

    [Fact]
    public async Task ManagedClaimsRetryDoesNotChangeNamedDefaultsAsync()
    {
        // Arrange
        int requests = 0;
        const string claims = """{"access_token":{"native_test":{"essential":true}}}""";
        using var server = new NativeHeaderAcquisitionTests.TokenServer
        {
            DownstreamResponse = (_, _) =>
            {
                if (Interlocked.Increment(ref requests) == 1)
                {
                    var response = new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("challenge") };
                    response.Headers.WwwAuthenticate.ParseAdd(
                        "Bearer error=\"insufficient_claims\", claims=\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)) + "\"");
                    return Task.FromResult(response);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("success") });
            },
        };
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(body: "retry-body"), environment, new Lease(), new NativeLogCallbacks()));
        Outcome next = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(), environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(200, next.Status);
        Assert.Equal(3, server.DownstreamRequests.Count);
        Assert.Equal("retry-body", server.DownstreamRequests[1].Body);
        Assert.Equal(claims, server.Bodies[1]["claims"]);
        Assert.False(server.Bodies[2].ContainsKey("claims"));
    }

    [Fact]
    public async Task LargeRequestAndResponseBodiesArePreservedAsync()
    {
        // Arrange
        string body = new('\u00E9', 2 * 1024 * 1024);
        string responseBody = new('r', 20 * 1024 * 1024);
        string path = new('p', 8 * 1024);
        string accept = "application/" + new string('a', 8 * 1024);
        string contentType = "application/json; boundary=" + new string('c', 2 * 1024);
        using var server = new NativeHeaderAcquisitionTests.TokenServer
        {
            DownstreamResponse = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody),
            }),
        };
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(body: body, contentType: contentType, accept: accept, path: path),
            environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(responseBody, result.Body);
        var request = Assert.Single(server.DownstreamRequests);
        Assert.Equal(body, request.Body);
        Assert.Equal("https://api.example.test/v1/" + path, request.Url);
        Assert.Equal(accept, request.Accept);
        Assert.Equal(contentType + "; charset=utf-8", request.ContentType);
    }

    [Fact]
    public async Task ZeroContainingResponseFailsExplicitlyAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer
        {
            DownstreamResponse = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[] { 65, 0, 66 }),
            }),
        };
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            CreateRequest(), environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(502, result.Status);
        Assert.Null(result.Body);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    [SuppressMessage("Usage", "VSTHRD003:Avoid awaiting foreign Tasks",
        Justification = "The test completes its response task explicitly to verify callback execution on the completing thread.")]
    public async Task AsyncCompletionOwnsResponseAndUsesCopiedInputsAsync()
    {
        // Arrange
        var response = new TaskCompletionSource<HttpResponseMessage>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new NativeHeaderAcquisitionTests.TokenServer
        {
            DownstreamResponse = (_, _) =>
            {
                entered.TrySetResult();
                return response.Task;
            },
        };
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        NativeDownstreamApiRequest request = CreateRequest(body: "copied-body", path: "copied-path", mutateBuffers: true);
        var state = new CompletionState();
        var lease = new Lease();
        bool resultConsumed = false;
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            // Act
            NativeDownstreamApiOperation.Submit(request, environment, lease, new NativeLogCallbacks(), CallbackAddress(), GCHandle.ToIntPtr(handle));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(state.Completion.Task.IsCompleted);
            response.SetResult(new HttpResponseMessage(HttpStatusCode.Accepted)
            {
                Content = new StringContent("""{"accepted":true}"""),
            });
            IntPtr pointer = await state.Completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            resultConsumed = true;
            Outcome result = ReadAndFree(pointer);

            // Assert
            Assert.Equal(202, result.Status);
            Assert.Equal(1, state.Count);
            Assert.Equal(lease.ThreadId, state.ThreadId);
            Assert.True(lease.Disposed);
            var apiRequest = Assert.Single(server.DownstreamRequests);
            Assert.Equal("copied-body", apiRequest.Body);
            Assert.Equal("https://api.example.test/v1/copied-path", apiRequest.Url);
        }
        finally
        {
            response.TrySetCanceled();
            try
            {
                IntPtr pointer = await state.Completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (!resultConsumed)
                {
                    ReadAndFree(pointer);
                }
            }
            finally
            {
                handle.Free();
            }
        }
    }

    [Fact]
    public async Task LeaseDisposalFailureReturnsOwnedErrorResultAsync()
    {
        // Arrange
        using var server = new NativeHeaderAcquisitionTests.TokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        NativeDownstreamApiRequest request = CreateRequest();
        var lease = new Lease(new OutOfMemoryException("Cleanup failed."));

        // Act
        Outcome result = ReadAndFree(await NativeDownstreamApiOperation.RunAsync(
            request, environment, lease, new NativeLogCallbacks()));

        // Assert
        Assert.Equal(500, result.Status);
        Assert.True(lease.Disposed);
        Assert.Single(server.DownstreamRequests);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Null(result.Body);
    }

    private static unsafe NativeDownstreamApiRequest CreateRequest(
        string service = "Exact", string? body = null, string? contentType = null, string? accept = null,
        string? path = null, string? scope = null, string? tenant = null, string? clientId = null,
        string? certificate = null, string? clientClaims = null, string? subject = null, string? assertion = null,
        bool mutateBuffers = false, string? session = null)
    {
        static byte[]? Encode(string? value) => value is null ? null : Encoding.UTF8.GetBytes(value + "\0");
        byte[]? bodyBytes = Encode(body);
        byte[]? pathBytes = Encode(path);
        fixed (byte* servicePointer = Encode(service))
        fixed (byte* bodyPointer = bodyBytes)
        fixed (byte* contentTypePointer = Encode(contentType))
        fixed (byte* acceptPointer = Encode(accept))
        fixed (byte* pathPointer = pathBytes)
        fixed (byte* scopePointer = Encode(scope))
        fixed (byte* tenantPointer = Encode(tenant))
        fixed (byte* clientIdPointer = Encode(clientId))
        fixed (byte* certificatePointer = Encode(certificate))
        fixed (byte* claimsPointer = Encode(clientClaims))
        fixed (byte* subjectPointer = Encode(subject))
        fixed (byte* assertionPointer = Encode(assertion))
        fixed (byte* sessionPointer = Encode(session))
        {
            NativeDownstreamApiInput input = default;
            input.InputBody = bodyPointer;
            input.ContentType = contentTypePointer;
            input.AcceptHeader = acceptPointer;
            input.Overrides.RelativePath = pathPointer;
            input.Overrides.Tenant = tenantPointer;
            input.Overrides.ManagedIdentityClientId = clientIdPointer;
            input.Overrides.ManagedIdentityBase64encodedCertificate = certificatePointer;
            input.Overrides.ClientAssertionClaims = claimsPointer;
            input.Overrides.SignedClientAssertion = assertionPointer;
            input.Overrides.LongRunningWebApiSessionKey = sessionPointer;
            input.Overrides.ForceRefresh = true;
            byte* scopeValue = scopePointer;
            if (scope is not null)
            {
                input.Overrides.Scopes = &scopeValue;
                input.Overrides.ScopesCount = 1;
            }

            NativeValidationResult context = default;
            context.HttpResponseStatusCode = 200;
            context.SubjectToken = subjectPointer;
            NativeDownstreamApiRequest request = NativeDownstreamApiRequest.Read(subject is null ? null : &context, &input, servicePointer, out _);
            if (mutateBuffers)
            {
                if (bodyBytes is not null) { Array.Fill(bodyBytes, (byte)0xFF); }
                if (pathBytes is not null) { Array.Fill(pathBytes, (byte)0xFF); }
            }

            return request;
        }
    }

    private static unsafe Outcome ReadAndFree(IntPtr pointer)
    {
        var result = (NativeDownstreamApiResult*)pointer;
        try
        {
            return new Outcome(result->HttpResponseStatusCode,
                Marshal.PtrToStringUTF8((IntPtr)result->CorrelationId),
                Marshal.PtrToStringUTF8((IntPtr)result->ErrorDescription),
                Marshal.PtrToStringUTF8((IntPtr)result->WWWAuthenticate),
                Marshal.PtrToStringUTF8((IntPtr)result->DownstreamApiResult));
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamApiResult*, void> free = &Entrypoint.IdWebFreeDownstreamApiResult;
            free(result);
        }
    }

    private static unsafe IntPtr CallbackAddress() => (IntPtr)(delegate* unmanaged<NativeDownstreamApiResult*, void*, void>)&Complete;

    [UnmanagedCallersOnly]
    private static unsafe void Complete(NativeDownstreamApiResult* result, void* context)
    {
        var state = (CompletionState)GCHandle.FromIntPtr((IntPtr)context).Target!;
        Interlocked.Increment(ref state.Count);
        state.ThreadId = Environment.CurrentManagedThreadId;
        state.Completion.TrySetResult((IntPtr)result);
    }

    private sealed class CompletionState
    {
        internal TaskCompletionSource<IntPtr> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Count;
        internal int ThreadId;
    }

    private sealed class Lease(Exception? error = null) : IDisposable
    {
        internal bool Disposed { get; private set; }
        internal int ThreadId { get; private set; }
        public void Dispose()
        {
            ThreadId = Environment.CurrentManagedThreadId;
            Disposed = true;
            if (error is not null)
            {
                throw error;
            }
        }
    }

    private sealed record Outcome(int Status, string? Correlation, string? Error, string? Challenge, string? Body);
}
