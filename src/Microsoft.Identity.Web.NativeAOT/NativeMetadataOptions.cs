// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeMetadataOptions
{
    public bool PrefetchOidcMetadata { get; set; }
    public int PrefetchOidcMetadataTimeout { get; set; } = 30;
    public int? RequestOidcMetadataTimeout { get; set; }
    public bool? UseDistributedOidcMetadataCache { get; set; }

    // This option applies to distributed metadata, not IdentityModel's in-memory refresh schedule.
    public TimeSpan? MetadataAutomaticRefreshInterval { get; set; }
}
