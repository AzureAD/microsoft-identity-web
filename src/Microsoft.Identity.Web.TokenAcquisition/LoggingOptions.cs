// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// LoggingOptions class for passing in Identity specific logging options.
    /// </summary>
    internal sealed class LoggingOptions
    {
        /// <summary>
        /// Enable Pii Logging from configuration.
        /// Default is false.
        /// </summary>
        public bool EnablePiiLogging { get; set; }

        /// <summary>
        /// Log complete security artifacts (for instance, the full token) instead of
        /// the "Security Artifact of type ... is hidden" placeholder.
        /// Only applies when <see cref="EnablePiiLogging"/> is also true.
        /// Default is false. Do not enable in production.
        /// </summary>
        public bool LogCompleteSecurityArtifact { get; set; }
    }
}
