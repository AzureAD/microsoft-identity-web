// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed class NativeHeaderLifetimeTests
{
    [Fact]
    public async Task ReconfigurationRetainsAdmittedEnvironmentUntilLastLeaseAsync()
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd");
        IDisposable lease = runtime.Acquire(out NativeEnvironment original);

        // Act
        runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}},"Marker":"replacement"}""", "AzureAd");

        // Assert
        Assert.NotSame(original, runtime.Environment);
        Assert.NotNull(original.Services.GetRequiredService<IConfiguration>());
        lease.Dispose();
        lease.Dispose();
        Assert.False(original.TryRetain());
        await WaitForDisposalAsync(original);
    }

    [Fact]
    public async Task ConcurrentLeaseDisposalDoesNotReleaseAnotherRequestsEnvironmentAsync()
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd");
        IDisposable first = runtime.Acquire(out NativeEnvironment original);
        IDisposable last = runtime.Acquire(out _);

        // Act
        runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}},"Marker":"replacement"}""", "AzureAd");
        Parallel.For(0, 16, _ => first.Dispose());

        // Assert
        Assert.NotNull(original.Services.GetRequiredService<IConfiguration>());
        last.Dispose();
        await WaitForDisposalAsync(original);
    }

    [Fact]
    public async Task ConcurrentAcquisitionAndReconfigurationNeverUseDisposedEnvironmentsAsync()
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd");
        var retired = new List<NativeEnvironment>();
        using var start = new ManualResetEventSlim();
        bool finished = false;
        Task[] readers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            start.Wait();
            int acquisitions = 0;
            do
            {
                using IDisposable lease = runtime.Acquire(out NativeEnvironment environment);
                Assert.NotNull(environment.Services.GetRequiredService<IConfiguration>());
                Thread.Yield();
                Assert.NotNull(environment.Services.GetRequiredService<IConfiguration>());
                acquisitions++;
            }
            while (!Volatile.Read(ref finished) || acquisitions < 1000);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task writer = Task.Factory.StartNew(() =>
        {
            start.Wait();
            try
            {
                for (int i = 0; i < 64; i++)
                {
                    using IDisposable lease = runtime.Acquire(out NativeEnvironment previous);
                    runtime.Configure("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd");
                    retired.Add(previous);
                }
            }
            finally
            {
                Volatile.Write(ref finished, true);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        // Act
        start.Set();
        await Task.WhenAll(readers.Append(writer)).WaitAsync(TimeSpan.FromSeconds(30));

        // Assert
        await WaitForDisposalAsync(retired.ToArray());
        using IDisposable current = runtime.Acquire(out NativeEnvironment selected);
        Assert.NotNull(selected.Services.GetRequiredService<IConfiguration>());
    }

    private static async Task WaitForDisposalAsync(params NativeEnvironment[] environments)
    {
        var elapsed = Stopwatch.StartNew();
        while (!environments.All(IsDisposed) && elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }

        Assert.All(environments, environment =>
            Assert.True(IsDisposed(environment), "The retired environment was not disposed within five seconds."));
    }

    private static bool IsDisposed(NativeEnvironment environment)
    {
        try
        {
            environment.Services.GetRequiredService<IConfiguration>();
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    [Fact]
    public async Task AsyncFailureTransfersOneOwnedResultAfterInputBuffersAreReleasedAsync()
    {
        // Arrange
        using var environment = new NativeEnvironment("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd", new NativeLogCallbacks());
        NativeAuthorizationHeaderRequest request = CreateCopiedRequest();
        var state = new CompletionState();
        using var lease = new LeaseProbe();
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            // Act
            int submittingThread = Environment.CurrentManagedThreadId;
            NativeAuthorizationHeaderOperation.Submit(request, environment, lease, new NativeLogCallbacks(),
                CallbackAddress(), GCHandle.ToIntPtr(handle));
            Assert.True(state.Completion.Task.IsCompleted);
            IntPtr result = await state.Completion.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            Assert.Equal(1, state.Count);
            Assert.Equal(submittingThread, state.ThreadId);
            Assert.True(lease.Disposed);
            AssertResultAndFree(result, request.CorrelationId);
        }
        finally
        {
            handle.Free();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncFailuresAreContainedWhenCleanupOrReportingThrowsAsync(bool reportingThrows)
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        int reports = 0;
        logging.Assign((_, _) =>
        {
            Interlocked.Increment(ref reports);
            throw new InvalidOperationException("The host logger failed.");
        });
        using var environment = new NativeEnvironment("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd", logging);
        NativeAuthorizationHeaderRequest request = CreateCopiedRequest();
        Exception error = reportingThrows ? new UnreportableException() : new OutOfMemoryException("Cleanup failed.");
        var lease = new LeaseProbe(error);
        var state = new CompletionState();
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            // Act
            NativeAuthorizationHeaderOperation.Submit(request, environment, lease, logging,
                CallbackAddress(), GCHandle.ToIntPtr(handle));
            IntPtr result = await state.Completion.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            Assert.Equal(1, state.Count);
            Assert.True(lease.Disposed);
            Assert.True(reports > 0);
            AssertResultAndFree(result, request.CorrelationId, 500);
        }
        finally
        {
            handle.Free();
            logging.Unassign();
        }
    }

    private sealed class UnreportableException : Exception
    {
        public override string Message => throw new InvalidOperationException("Error formatting failed.");
    }

    [Fact]
    public void FailedErrorReportingDoesNotEscapeCompletionBoundary()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        var reports = new List<string>();
        logging.Assign((_, message) => reports.Add(message));
        using var environment = new NativeEnvironment("""{"AzureAd":{"ManagedIdentity":{}}}""", "AzureAd", logging);
        NativeAuthorizationHeaderRequest request = CreateCopiedRequest();
        var lease = new LeaseProbe(new UnavailableErrorDescriptionException());
        var state = new CompletionState();
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            // Act
            NativeAuthorizationHeaderOperation.Submit(request, environment, lease, logging,
                CallbackAddress(), GCHandle.ToIntPtr(handle));

            // Assert
            Assert.True(lease.Disposed);
            Assert.Equal(0, state.Count);
            Assert.Contains(reports, message => message == "Native header error completion failed.");
        }
        finally
        {
            handle.Free();
            logging.Unassign();
        }
    }

    private sealed class UnavailableErrorDescriptionException : Exception
    {
        public override string Message => throw new UnavailableErrorDescriptionException();
    }

    private static unsafe NativeAuthorizationHeaderRequest CreateCopiedRequest()
    {
        byte[] name = Encoding.UTF8.GetBytes("OriginalMissingService\0");
        byte[] correlation = Encoding.UTF8.GetBytes("12345678-1234-1234-1234-123456789012\0");
        fixed (byte* namePointer = name)
        fixed (byte* correlationPointer = correlation)
        {
            NativeDownstreamAuthorizationHeaderInput input = default;
            input.CorrelationId = correlationPointer;
            NativeAuthorizationHeaderRequest request = NativeAuthorizationHeaderRequest.Read(null, &input, namePointer, out _);
            Array.Fill(name, (byte)0xFF);
            Array.Fill(correlation, (byte)0xFF);
            return request;
        }
    }

    private static unsafe IntPtr CallbackAddress()
    {
        return (IntPtr)(delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void>)&Complete;
    }

    [UnmanagedCallersOnly]
    private static unsafe void Complete(NativeDownstreamAuthorizationHeaderResult* result, void* context)
    {
        var state = (CompletionState)GCHandle.FromIntPtr((IntPtr)context).Target!;
        Interlocked.Increment(ref state.Count);
        state.ThreadId = Environment.CurrentManagedThreadId;
        state.Completion.TrySetResult((IntPtr)result);
    }

    private static unsafe void AssertResultAndFree(IntPtr pointer, Guid correlation, int expectedStatus = 400)
    {
        var result = (NativeDownstreamAuthorizationHeaderResult*)pointer;
        try
        {
            Assert.Equal(expectedStatus, result->HttpResponseStatusCode);
            Assert.Equal(correlation.ToString("D"), Marshal.PtrToStringUTF8((IntPtr)result->CorrelationId));
            Assert.False(string.IsNullOrEmpty(Marshal.PtrToStringUTF8((IntPtr)result->ErrorDescription)));
            if (expectedStatus == 400)
            {
                Assert.Contains("not configured", Marshal.PtrToStringUTF8((IntPtr)result->ErrorDescription), StringComparison.Ordinal);
            }
            Assert.True(result->AuthorizationHeader is null);
            Assert.True(result->FailureDetails is null);
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void> free = &Entrypoint.IdWebFreeDownstreamAuthorizationHeaderResult;
            free(result);
        }
    }

    private sealed class CompletionState
    {
        internal TaskCompletionSource<IntPtr> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Count;
        internal int ThreadId;
    }

    private sealed class LeaseProbe(Exception? error = null) : IDisposable
    {
        internal bool Disposed { get; private set; }
        public void Dispose()
        {
            Disposed = true;
            if (error is not null)
            {
                throw error;
            }
        }
    }
}
