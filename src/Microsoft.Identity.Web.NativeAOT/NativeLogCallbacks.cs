// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeLogCallbacks
{
    private const int ClosedMask = int.MinValue;
    private const int ActiveMask = int.MaxValue;

    private readonly object _controlGate = new();
    private readonly object _drainGate = new();
    private Action<LogLevel, string>? _callback;
    private int _state = ClosedMask;

    [ThreadStatic]
    private static int s_callbackDepth;

    internal bool IsAssigned => (Volatile.Read(ref _state) & ClosedMask) == 0;

    internal void Assign(Action<LogLevel, string> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        RejectReentrantControl();
        lock (_controlGate)
        {
            if (Volatile.Read(ref _state) != ClosedMask)
            {
                throw new InvalidOperationException("Unassign the current logging callback before assigning another.");
            }

            _callback = callback;
            Volatile.Write(ref _state, 0);
        }
    }

    internal void Unassign()
    {
        RejectReentrantControl();
        lock (_controlGate)
        {
            Interlocked.Or(ref _state, ClosedMask);
            lock (_drainGate)
            {
                while ((Volatile.Read(ref _state) & ActiveMask) != 0)
                {
                    if (!Monitor.Wait(_drainGate))
                    {
                        throw new InvalidOperationException("The native log callback drain wait ended unexpectedly.");
                    }
                }
            }

            _callback = null;
        }
    }

    internal void ConfigurationCompleted(bool success) =>
        Dispatch(success ? LogLevel.Information : LogLevel.Error,
            success ? "Configuration succeeded." : "Configuration failed.");

    internal void EnvironmentDisposalFailed() =>
        BoundaryFailure("Retired native environment disposal failed.");

    internal void BoundaryFailure(string message)
    {
        if (s_callbackDepth != 0)
        {
            return;
        }

        try
        {
            Dispatch(LogLevel.Error, message);
        }
        catch (Exception)
        {
            // Reporting is the last fallback; do not recurse or unwind through the native ABI.
        }
    }

    internal void Dispatch(LogLevel level, string message)
    {
        if (!TryEnter())
        {
            return;
        }

        s_callbackDepth++;
        try
        {
            // Read the callback only after admission so it cannot outlive an unassign/reassign boundary.
            Action<LogLevel, string> callback = _callback!;
            callback(level, message);
        }
        finally
        {
            s_callbackDepth--;
            Exit();
        }
    }

    private static void RejectReentrantControl()
    {
        if (s_callbackDepth != 0)
        {
            throw new InvalidOperationException("Logging registration cannot be changed from a logging callback.");
        }
    }

    private bool TryEnter()
    {
        while (true)
        {
            int state = Volatile.Read(ref _state);
            if ((state & ClosedMask) != 0)
            {
                return false;
            }

            if ((state & ActiveMask) == ActiveMask)
            {
                throw new InvalidOperationException("The native log callback invocation count exceeded the supported limit.");
            }

            if (Interlocked.CompareExchange(ref _state, state + 1, state) == state)
            {
                return true;
            }
        }
    }

    private void Exit()
    {
        if (Interlocked.Decrement(ref _state) == ClosedMask)
        {
            lock (_drainGate)
            {
                Monitor.PulseAll(_drainGate);
            }
        }
    }
}
