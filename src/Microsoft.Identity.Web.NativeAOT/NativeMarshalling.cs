// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Microsoft.Identity.Web.NativeAOT;

internal static class NativeMarshalling
{
    internal static unsafe string? ReadText(byte* pointer)
    {
        return Marshal.PtrToStringUTF8((IntPtr)pointer);
    }

    internal static unsafe string[]? ReadList(byte** values, uint count)
    {
        if (values is null)
        {
            return null;
        }

        var result = new string[count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ReadText(values[i]) ?? string.Empty;
        }

        return result;
    }

    internal static int GetTextSize(ReadOnlySpan<string?> values)
    {
        int size = 0;
        foreach (string? value in values)
        {
            size = checked(size + (value is null ? 0 : Encoding.UTF8.GetByteCount(value) + 1));
        }

        return size;
    }

    internal static unsafe byte* WriteText(string? value, ref Span<byte> buffer)
    {
        if (value is null)
        {
            return null;
        }

        int length = checked(Encoding.UTF8.GetByteCount(value) + 1);
        Span<byte> target = buffer.Slice(0, length);
        int written = Encoding.UTF8.GetBytes(value, target);
        target[written] = 0;
        byte* pointer = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(target));
        buffer = buffer.Slice(length);
        return pointer;
    }

    internal static unsafe T* AllocateResult<T>(int payloadLength) where T : unmanaged
    {
        int size = checked(sizeof(T) + payloadLength);
        var result = (T*)Marshal.AllocCoTaskMem(size);
        new Span<byte>(result, size).Clear();
        return result;
    }

    internal static unsafe void FreeResult<T>(T* result) where T : unmanaged
    {
        if (result is not null)
        {
            Marshal.FreeCoTaskMem((IntPtr)result);
        }
    }
}
