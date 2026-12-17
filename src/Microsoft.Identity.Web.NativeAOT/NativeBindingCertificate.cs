// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

#if WINDOWS
using System.ComponentModel;
using System.Runtime.InteropServices;
#endif

using System.Security.Cryptography.X509Certificates;

namespace Microsoft.Identity.Web.NativeAOT;

internal static partial class NativeBindingCertificate
{
    internal static IntPtr Duplicate(X509Certificate2? certificate)
    {
        if (certificate is null || !OperatingSystem.IsWindows())
        {
            return IntPtr.Zero;
        }

#if WINDOWS
        IntPtr context = CertDuplicateCertificateContext(certificate.Handle);
        GC.KeepAlive(certificate);
        if (context == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return context;
#else
        return IntPtr.Zero;
#endif
    }

    internal static void Free(IntPtr context)
    {
#if WINDOWS
        if (context != IntPtr.Zero && OperatingSystem.IsWindows() && !CertFreeCertificateContext(context))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
#endif
    }

#if WINDOWS
    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr CertDuplicateCertificateContext(IntPtr context);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CertFreeCertificateContext(IntPtr context);
#endif
}
