// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web.Sidecar.Configuration;

namespace Microsoft.Identity.Web.Sidecar;

// Keep token-cache capacity separate from framework caches whose entries may not specify a size.
internal sealed class SidecarTokenCache(IOptions<SidecarOptions> options)
    : MemoryCache(new MemoryCacheOptions { SizeLimit = options.Value.TokenCacheSizeLimitBytes });
