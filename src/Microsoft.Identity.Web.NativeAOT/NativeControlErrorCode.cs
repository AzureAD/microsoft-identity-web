// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.Identity.Web.NativeAOT;

internal enum NativeControlErrorCode
{
    Success = 0,
    PrefetchNotConfigured = 1,
    MissingMetadataManager = 2,
    NoInboundPolicies = 3,
    PrefetchTimeout = 4,
    MetadataRetrievalFailed = 5,
    UnexpectedPrefetchError = 6,
    ConfigurationError = 100,
    CallbackError = 200,
}
