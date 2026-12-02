// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// General constants for Microsoft Identity Web.
    /// </summary>
    public static class Constants
    {
        /// <summary>
        /// LoginHint.
        /// Represents the preferred_username claim in the ID token.
        /// </summary>
        public const string LoginHint = "login_hint";

        /// <summary>
        /// DomainHint.
        /// Determined by the tenant Id.
        /// </summary>
        public const string DomainHint = "domain_hint";

        /// <summary>
        /// Claims.
        /// Determined from the signed-in user.
        /// </summary>
        public const string Claims = "claims";

        /// <summary>
        /// HomeAccountObjectIdCacheKey.
        /// Request key for the home account object id (uid) from the redeemed token.
        /// </summary>
        internal const string HomeAccountObjectIdCacheKey = "Microsoft.Identity.Web.HomeAccountObjectId";

        /// <summary>
        /// HomeAccountTenantIdCacheKey.
        /// Request key for the home account tenant id (utid) from the redeemed token.
        /// </summary>
        internal const string HomeAccountTenantIdCacheKey = "Microsoft.Identity.Web.HomeAccountTenantId";

        /// <summary>
        /// Bearer.
        /// Predominant type of access token used with OAuth 2.0.
        /// </summary>
        public const string Bearer = "Bearer";

        /// <summary>
        /// AzureAd.
        /// Configuration section name for AzureAd.
        /// </summary>
        public const string AzureAd = "AzureAd";

        /// <summary>
        /// AzureAdB2C.
        /// Configuration section name for AzureAdB2C.
        /// </summary>
        public const string AzureAdB2C = "AzureAdB2C";

        /// <summary>
        /// Scope.
        /// </summary>
        public const string Scope = "scope";

        /// <summary>
        /// Policy for B2C user flows.
        /// The name of the policy to check against a specific user flow.
        /// </summary>
        public const string Policy = "policy";

        /// <summary>
        /// SpaAuthCode.
        /// Key to retreive SpaAuthCode from the HttpContext.
        /// </summary>
        public const string SpaAuthCode = "SpaAuthCode";

        /// <summary>
        /// Defaults which is the value used by Microsoft.Identity.Web.UI.
        /// </summary>
        public const string ResetPasswordPath = "/MicrosoftIdentity/Account/ResetPassword";

        /// <summary>
        /// Defaults to the value used by Microsoft.Identity.Web.UI.
        /// </summary>
        public const string ErrorPath = "/MicrosoftIdentity/Account/Error";

        /// <summary>
        /// Used to convey the original location of the user before
        /// the remote challenge was triggered up to the access denied page.
        /// </summary>
        public const string ReturnUrl = "ReturnUrl";

        // IssuerMetadata
        internal const string TenantDiscoveryEndpoint = "tenant_discovery_endpoint";
        internal const string ApiVersion = "api-version";
        internal const string Metadata = "metadata";

        // Metadata
        internal const string PreferredNetwork = "preferred_network";
        internal const string PreferredCache = "preferred_cache";
        internal const string Aliases = "aliases";

        // AadIssuerValidator
#pragma warning disable S1075 // URIs should not be hardcoded
        internal const string AzureADIssuerMetadataUrl = "https://login.microsoftonline.com/common/discovery/instance?authorization_endpoint=https://login.microsoftonline.com/common/oauth2/v2.0/authorize&api-version=1.1";
#pragma warning restore S1075 // URIs should not be hardcoded
        internal const string FallbackAuthority = "https://login.microsoftonline.com/";
        internal const string OidcEndpoint = "/.well-known/openid-configuration";

        // RegisterValidAudience
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string Version = "ver";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string V1 = "1.0";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string V2 = "2.0";

        // ClaimsPrincipalExtension
        internal const string MsaTenantId = "9188040d-6c67-4c5b-b112-36a304b66dad";
        internal const string Consumers = "consumers";
        internal const string Organizations = "organizations";
        internal const string Common = "common";

        // ClientInfo
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string ClientInfo = "client_info";
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.OWIN
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string One = "1";

        // Certificates
        internal const string MediaTypePksc12 = "application/x-pkcs12";
        internal const string PersonalUserCertificateStorePath = "CurrentUser/My";

        // Miscellaneous
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string UserAgent = "User-Agent";
        internal const string JwtSecurityTokenUsedToCallWebApi = "JwtSecurityTokenUsedToCallWebAPI";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string PreferredUserName = "preferred_username";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string NameClaim = "name";
        internal const string Consent = "consent";
        internal const string ConsentUrl = "consentUri";
        internal const string Scopes = "scopes";
        internal const string ProposedAction = "proposedAction";
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.MicrosoftGraph
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string Authorization = "Authorization";
        internal const string ApplicationJson = "application/json";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string ISessionStore = "ISessionStore";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string True = "True";
        internal const string InvalidClient = "invalid_client";
        internal const string InvalidKeyError = "AADSTS700027";
        internal const string SignedAssertionInvalidTimeRange = "AADSTS700024";
        internal const string CertificateHasBeenRevoked = "AADSTS7000214";
        internal const string CertificateIsOutsideValidityWindow = "AADSTS1000502";
        internal const string ClientAssertionContainsInvalidSignature = "AADSTS7000274";
        internal const string CertificateWasRevoked = "AADSTS7000277";
        internal const string ApplicationNotFound = "AADSTS700016";
        internal const string InvalidClientSecret = "AADSTS7000215";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string CiamAuthoritySuffix = ".ciamlogin.com";
        internal const string TestSlice = "dc";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string ExtensionOptionsServiceProviderKey = "ID_WEB_INTERNAL_SERVICE_PROVIDER";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string AgentIdentityKey = "IDWEB_AGENT_IDENTITY";
        internal const string AgentAcquisitionContext = "IDWEB_AGENT_ACQUISITION_CONTEXT";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string UsernameKey = "IDWEB_USERNAME";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string UserIdKey = "IDWEB_USER_ID";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string FmiPathForClientAssertion = "IDWEB_FMI_PATH_FOR_CLIENT_ASSERTION";
        /*
         * Used by Microsoft.Identity.Web.AgentIdentities
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string MicrosoftIdentityOptionsParameter = "IDWEB_FMI_MICROSOFT_IDENTITY_OPTIONS";

        /*
         * SDK-to-SDK channel: set by Microsoft.Identity.Web.OidcFic to forward the outer request's
         * MSAL OpenTelemetry tags enricher onto the inner FIC client-assertion token request, so the
         * inner acquisition's metrics carry the same enrichment tags as the outer request.
         * Value is an Action&lt;ExecutionResult, IList&lt;KeyValuePair&lt;string, object&gt;&gt;&gt;.
         * Any changes to this member (including removal) can cause runtime failures. Treat as a public member.
         */
        internal const string OtelTagsEnricherKey = "IDWEB_OTEL_TAGS_ENRICHER";

        /// <summary>
        /// Error codes indicating certificate or signed assertion issues that warrant retry with a new certificate.
        /// </summary>
        internal static readonly IReadOnlyCollection<string> CertificateAuthFailureStsErrorCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            InvalidKeyError,                    // AADSTS700027 - Client assertion contains an invalid signature
            SignedAssertionInvalidTimeRange,    // AADSTS700024 - Signed assertion invalid time range
            CertificateHasBeenRevoked,          // AADSTS7000214 - Certificate has been revoked
            CertificateIsOutsideValidityWindow, // AADSTS1000502 - Certificate is outside validity window
            ClientAssertionContainsInvalidSignature, // AADSTS7000274 - Client assertion contains an invalid signature
            CertificateWasRevoked,              // AADSTS7000277 - Certificate was revoked
        };

        /// <summary>
        /// HTTP status codes which may indicate that a certificate based authentication failure occurred.
        /// </summary>
        /*
         * Used by Microsoft.Identity.Web.DownstreamApi
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal static readonly IReadOnlyCollection<HttpStatusCode> AuthFailureHttpStatusCodes = new HashSet<HttpStatusCode>()
        {
            HttpStatusCode.BadRequest,
            HttpStatusCode.Unauthorized,
            HttpStatusCode.Forbidden,
            (HttpStatusCode)495, // nginx "SSL Certificate Error"
            (HttpStatusCode)496, // nginx "SSL Certificate Required"
        };

        /// <summary>
        /// Error codes indicating permanent configuration errors that should not trigger retry.
        /// </summary>
        internal static readonly IReadOnlyCollection<string> s_nonRetryableConfigErrorCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            InvalidClientSecret,  // AADSTS7000215 - Wrong client secret
            ApplicationNotFound,  // AADSTS700016 - Application with identifier not found
        };

        /// <summary>
        /// Key for client assertion in token acquisition options.
        /// </summary>
        internal const string ClientAssertion = "IDWEB_CLIENT_ASSERTION";

        internal const string ExtraBodyParametersKey = "EXTRA_BODY_PARAMETERS";

        internal const string IntegratedWindowsAuthenticationKey = "Microsoft.Identity.Web.IntegratedWindowsAuthentication";

        // Blazor challenge URI
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string BlazorChallengeUri = "MicrosoftIdentity/Account/Challenge?redirectUri=";

        // Microsoft Graph
        /*
         * Used by Microsoft.Identity.Web.GraphServiceClient, Microsoft.Identity.Web.MicrosoftGraph
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string UserReadScope = "user.read";
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.GraphServiceClient, Microsoft.Identity.Web.MicrosoftGraph
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string GraphBaseUrlV1 = "https://graph.microsoft.com/v1.0";
        internal const string DefaultGraphScope = "https://graph.microsoft.com/.default";

        // Telemetry headers
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.OWIN
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string TelemetryHeaderKey = "x-client-brkrver";

        // Authorize for scopes attributes
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string XReturnUrl = "x-ReturnUrl";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string XRequestedWith = "X-Requested-With";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string XmlHttpRequest = "XMLHttpRequest";
        internal const string RequiredScopesSetting = "@setting";

        // AccountController.Challenge parameters
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string LoginHintParameter = "loginHint";
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string DomainHintParameter = "domainHint";

        // Backup authentication system
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.OWIN
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string XAnchorMailbox = "x-anchormailbox";
        /*
         * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.OWIN
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal const string Upn = "upn";

        /// <summary>
        /// The name of the MTLS_PoP Protocol (Token, along with certificate proof-of-possession).
        /// </summary>
        internal const string TokenBindingProtocolScheme = "MTLS_POP";

        /// <summary>
        /// The name of the MTLS-only protocol (no tokens)
        /// </summary>
        internal const string MtlsProtocolScheme = "MTLS";
    }
}
