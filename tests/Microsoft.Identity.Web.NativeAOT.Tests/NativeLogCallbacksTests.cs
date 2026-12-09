// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed class NativeLogCallbacksTests
{
    [Fact]
    public void DuplicateAndReentrantControlsPreserveRegistrationDuringRecursiveDelivery()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        int calls = 0;
        logging.Assign((_, _) =>
        {
            calls++;
            Assert.Throws<InvalidOperationException>(() => logging.Assign((_, _) => { }));
            Assert.Throws<InvalidOperationException>(logging.Unassign);
            if (calls == 1)
            {
                logging.ConfigurationCompleted(false);
            }
        });

        // Act
        Assert.Throws<InvalidOperationException>(() => logging.Assign((_, _) => { }));
        logging.ConfigurationCompleted(true);
        logging.Unassign();
        logging.Unassign();
        logging.ConfigurationCompleted(false);

        // Assert
        Assert.Equal(2, calls);
        Assert.False(logging.IsAssigned);
    }

    [Fact]
    public async Task UnassignClosesAdmissionAndWaitsForActiveCallback()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        logging.Assign((_, _) =>
        {
            Interlocked.Increment(ref calls);
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Callback was not released.");
            }
        });
        Task publish = Task.Run(() => logging.ConfigurationCompleted(true));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Task unassign = Task.Run(logging.Unassign);
        try
        {
            // Act
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => !logging.IsAssigned, TimeSpan.FromSeconds(10))));
            logging.ConfigurationCompleted(false);

            // Assert
            Assert.False(unassign.IsCompleted);
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            release.Set();
            await Task.WhenAll(publish, unassign).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedDrainAllowsReplacementAfterActiveCallbacksFinish(bool retryUnassign)
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        using var release = new ManualResetEventSlim();
        using var interrupted = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        logging.Assign((_, _) =>
        {
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Callback was not released.");
            }
        });
        Task publish = Task.Run(() => logging.ConfigurationCompleted(true));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var drainer = new Thread(() =>
        {
            try
            {
                logging.Unassign();
            }
            catch (ThreadInterruptedException)
            {
                interrupted.Set();
            }
        });
        drainer.Start();
        try
        {
            // Act
            Assert.True(SpinWait.SpinUntil(() => !logging.IsAssigned, TimeSpan.FromSeconds(10)));
            drainer.Interrupt();
            Assert.True(interrupted.Wait(TimeSpan.FromSeconds(10)));

            // Assert
            Assert.Throws<InvalidOperationException>(() => logging.Assign((_, _) => { }));
            logging.ConfigurationCompleted(false);
            release.Set();
            await publish.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(logging.IsAssigned);
            if (retryUnassign)
            {
                logging.Unassign();
            }

            int replacementCalls = 0;
            logging.Assign((_, _) => replacementCalls++);
            logging.ConfigurationCompleted(true);
            Assert.Equal(1, replacementCalls);
        }
        finally
        {
            release.Set();
            await publish.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(drainer.Join(TimeSpan.FromSeconds(10)));
            logging.Unassign();
        }
    }

    [Fact]
    public void ThrowingManagedCallbackStillReleasesAdmission()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        logging.Assign((_, _) => throw new InvalidOperationException("synthetic"));

        // Act and assert
        Assert.Throws<InvalidOperationException>(() => logging.Dispatch(LogLevel.Error, "test"));
        logging.Unassign();
        Assert.False(logging.IsAssigned);
    }

    [Fact]
    public async Task ConcurrentPublishersCannotUseRetiredRegistrations()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        using var stop = new CancellationTokenSource();
        int staleCalls = 0;
        Task PublishAsync() => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                logging.ConfigurationCompleted(true);
                Thread.Yield();
            }
        });
        Task[] publishers = { PublishAsync(), PublishAsync() };
        try
        {
            // Act
            for (int generation = 0; generation < 32; generation++)
            {
                int retired = 0;
                using var delivered = new ManualResetEventSlim();
                logging.Assign((_, _) =>
                {
                    if (Volatile.Read(ref retired) != 0)
                    {
                        Interlocked.Increment(ref staleCalls);
                    }

                    delivered.Set();
                });
                Assert.True(delivered.Wait(TimeSpan.FromSeconds(10)));
                logging.Unassign();
                Volatile.Write(ref retired, 1);
                logging.ConfigurationCompleted(false);
            }
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(publishers).WaitAsync(TimeSpan.FromSeconds(10));
            logging.Unassign();
        }

        // Assert
        Assert.Equal(0, staleCalls);
    }
}
