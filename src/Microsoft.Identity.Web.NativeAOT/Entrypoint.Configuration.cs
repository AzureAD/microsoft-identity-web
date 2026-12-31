// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Microsoft.Identity.Web.NativeAOT;

public static unsafe partial class Entrypoint
{
    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly NativeLogCallbacks s_logging = new();
    private static readonly NativeRuntime s_runtime = new(s_logging);

    /// <summary>
    /// Configures token validation, acquisition and downstream API calls for this process.
    /// </summary>
    /// <remarks>
    /// A configuration error leaves the active environment unchanged. A startup prefetch error
    /// indicates that the supplied configuration is active but metadata warm-up failed.
    /// </remarks>
    /// <param name="configurationJson">Borrowed zero-terminated UTF-8 JSON configuration.</param>
    /// <param name="sectionName">Borrowed zero-terminated UTF-8 section name, or null for AzureAd.</param>
    /// <returns>An owned control result, or null if allocation fails; release with <see cref="IdWebFreeControlResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebConfigure))]
    public static NativeControlResult* IdWebConfigure(byte* configurationJson, byte* sectionName)
    {
        try
        {
            NativeControlErrorCode errorCode;
            try
            {
                string json = NativeMarshalling.ReadText(configurationJson)
                    ?? throw new ArgumentException("Configuration JSON is required.");
                string section = NativeMarshalling.ReadText(sectionName) ?? "AzureAd";
                errorCode = s_runtime.Configure(json, section);
            }
            catch (Exception)
            {
                s_logging.ConfigurationCompleted(false);
                return AllocateControl(NativeControlErrorCode.ConfigurationError, "Invalid or unsupported application configuration."u8);
            }

            if (errorCode == NativeControlErrorCode.Success)
            {
                s_logging.ConfigurationCompleted(true);
            }
            else
            {
                s_logging.Dispatch(LogLevel.Error, "Configuration is active, but startup OIDC metadata prefetch failed.");
            }

            return AllocatePrefetchResult(errorCode);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native configuration failed.");
            return AllocateControl(NativeControlErrorCode.ConfigurationError, "Native configuration failed."u8);
        }
    }

    /// <summary>
    /// Entry point for assigning a native logging callback.
    /// </summary>
    /// <param name="callback">Host callback receiving ownership of each log message context.</param>
    /// <param name="context">Opaque host context supplied to the logging callback.</param>
    /// <returns>An owned control result released with <see cref="IdWebFreeControlResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebAssignLogMessageCallback))]
    public static NativeControlResult* IdWebAssignLogMessageCallback(
        delegate* unmanaged<NativeLogMessageCallbackContext*, void*, void> callback, void* context)
    {
        return ManageLogCallback((IntPtr)callback, (IntPtr)context, assign: true);
    }

    /// <summary>
    /// Entry point for unassigning the native logging callback.
    /// </summary>
    /// <returns>An owned control result released with <see cref="IdWebFreeControlResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebUnassignLogMessageCallback))]
    public static NativeControlResult* IdWebUnassignLogMessageCallback()
    {
        return ManageLogCallback(IntPtr.Zero, IntPtr.Zero, assign: false);
    }

    private static NativeControlResult* ManageLogCallback(IntPtr callback, IntPtr context, bool assign)
    {
        try
        {
            try
            {
                if (assign)
                {
                    if (callback == IntPtr.Zero)
                    {
                        throw new ArgumentException("A logging callback is required.");
                    }

                    s_logging.Assign((level, message) => InvokeLogCallback(callback, context, level, message));
                }
                else
                {
                    s_logging.Unassign();
                }
            }
            catch (Exception)
            {
                return AllocateControl(NativeControlErrorCode.CallbackError, "Invalid logging callback or registration state."u8);
            }

            return AllocateControl(NativeControlErrorCode.Success, errorDescription: default);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native logging registration failed.");
            return AllocateControl(NativeControlErrorCode.CallbackError, "Native logging registration failed."u8);
        }
    }

    private static void InvokeLogCallback(IntPtr callback, IntPtr context, LogLevel level, string message)
    {
        try
        {
            NativeLogMessageCallbackContext* result = AllocateResult<NativeLogMessageCallbackContext>(s_utf8.GetBytes(message));
            if (result is null)
            {
                return;
            }

            result->Message = (byte*)(result + 1);
            result->Level = (int)level;
            var invoke = (delegate* unmanaged<NativeLogMessageCallbackContext*, void*, void>)callback;
            invoke(result, (void*)context);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native logging callback failed.");
        }
    }

    private static NativeControlResult* AllocateControl(NativeControlErrorCode errorCode, ReadOnlySpan<byte> errorDescription)
    {
        NativeControlResult* result = null;
        try
        {
            int payloadLength = errorDescription.IsEmpty ? 0 : errorDescription.Length + 1;
            result = NativeMarshalling.AllocateResult<NativeControlResult>(payloadLength);
            result->ErrorCode = (int)errorCode;
            if (!errorDescription.IsEmpty)
            {
                result->ErrorDescription = (byte*)(result + 1);
                errorDescription.CopyTo(new Span<byte>(result->ErrorDescription, errorDescription.Length));
            }

            return result;
        }
        catch (Exception)
        {
            FreeResult(result);
            s_logging.BoundaryFailure("Cannot allocate a native control result.");
            return null;
        }
    }
}
