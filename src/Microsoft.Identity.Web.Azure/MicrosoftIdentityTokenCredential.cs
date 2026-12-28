// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// Azure SDK token credential for tokens based on the <see cref="IAuthorizationHeaderProvider"/>
    /// service.
    /// </summary>
    public class MicrosoftIdentityTokenCredential : TokenCredential
    {
        private const int NoTokenMode = 0;
        private const int UserTokenMode = 1;
        private const int AppTokenMode = 2;

        // Defined locally rather than in the shared internal LoggingEventId so that this package keeps
        // working against older Microsoft.Identity.Web.TokenAcquisition versions.
        private static readonly EventId s_tokenModeChangedEventId = new EventId(700, "AzureCredentialTokenModeChanged");

        private static readonly Action<ILogger, string, string, Exception?> s_tokenModeChanged =
            LoggerMessage.Define<string, string>(
                LogLevel.Warning,
                s_tokenModeChangedEventId,
                "[MsIdWeb] MicrosoftIdentityTokenCredential.Options.RequestAppToken changed from {PreviousMode} to {CurrentMode} after the credential acquired a token. " +
                "Every Azure SDK client that uses this credential instance is affected. " +
                "Use a separate credential for each identity, for example by calling WithOptions.");

        private readonly ITokenAcquirerFactory _tokenAcquirerFactory;
        private readonly Abstractions.IAuthenticationSchemeInformationProvider _authenticationSchemeInformationProvider;
        private readonly ILogger? _logger;
        private int _firstTokenMode;
        private int _tokenModeChangeLogged;

        /// <summary>
        /// Constructor from an ITokenAcquisition service.
        /// </summary>
        /// <param name="tokenAcquirerFactory">Token acquisition factory</param>
        /// <param name="authenticationSchemeInformationProvider">Host for the token acquisition</param>
        public MicrosoftIdentityTokenCredential(ITokenAcquirerFactory tokenAcquirerFactory, Abstractions.IAuthenticationSchemeInformationProvider authenticationSchemeInformationProvider)
        {
            _tokenAcquirerFactory = tokenAcquirerFactory ?? throw new ArgumentNullException(nameof(tokenAcquirerFactory));
            _authenticationSchemeInformationProvider = authenticationSchemeInformationProvider ?? throw new ArgumentNullException(nameof(authenticationSchemeInformationProvider));
        }

        /// <summary>
        /// Constructor from an ITokenAcquisition service, with a logger used to report risky option changes.
        /// </summary>
        /// <param name="tokenAcquirerFactory">Token acquisition factory</param>
        /// <param name="authenticationSchemeInformationProvider">Host for the token acquisition</param>
        /// <param name="logger">Logger that receives a warning when <see cref="AuthorizationHeaderProviderOptions.RequestAppToken"/>
        /// on <see cref="Options"/> changes after this credential has acquired a token.</param>
        public MicrosoftIdentityTokenCredential(
            ITokenAcquirerFactory tokenAcquirerFactory,
            Abstractions.IAuthenticationSchemeInformationProvider authenticationSchemeInformationProvider,
            ILogger<MicrosoftIdentityTokenCredential> logger)
            : this(tokenAcquirerFactory, authenticationSchemeInformationProvider)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>
        /// Options used to configure the token acquisition behavior.
        /// </summary>
        /// <remarks>
        /// These options remain mutable for compatibility. Do not share a mutable credential between
        /// consumers with different identities. Use <see cref="WithOptions"/> to create a credential
        /// whose acquisition configuration is isolated from subsequent option changes.
        /// </remarks>
        public AuthorizationHeaderProviderOptions Options { get; } = new();

        /// <summary>
        /// Creates an Azure SDK credential with a snapshot of the supplied acquisition configuration.
        /// </summary>
        /// <param name="options">Options to copy before constructing the Azure SDK client.</param>
        /// <returns>A credential that is unaffected by subsequent changes to this credential's options
        /// or to the supplied acquisition configuration.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        /// <remarks>
        /// Create a separate configured credential for each identity. Values stored in
        /// <see cref="AcquireTokenOptions.ExtraParameters"/> must themselves be immutable.
        /// Values written back by token acquisition, such as an automatically generated
        /// long-running web API session key, are not retained or exposed. Supply a stable
        /// <see cref="AcquireTokenOptions.LongRunningWebApiSessionKey"/>, or use the token
        /// acquisition API directly when that writeback is required.
        /// The configured credential keeps the token-acquisition dependencies of this credential;
        /// do not use it beyond their lifetime.
        /// </remarks>
        /// <example>
        /// <code>
        /// TokenCredential appCredential = credential.WithOptions(
        ///     new AuthorizationHeaderProviderOptions { RequestAppToken = true });
        /// </code>
        /// </example>
        public TokenCredential WithOptions(AuthorizationHeaderProviderOptions options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            return new ConfiguredTokenCredential(this, CloneOptions(options));
        }

        /// <inheritdoc/>
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            return GetTokenAsync(requestContext, cancellationToken).GetAwaiter().GetResult();
        }

        /// <inheritdoc/>
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            ReportTokenModeChange(Options.RequestAppToken);
            return GetTokenAsync(requestContext, Options, cancellationToken);
        }

        private void ReportTokenModeChange(bool requestAppToken)
        {
            if (_logger is null)
            {
                return;
            }

            int currentMode = requestAppToken ? AppTokenMode : UserTokenMode;
            int firstMode = Interlocked.CompareExchange(ref _firstTokenMode, currentMode, NoTokenMode);
            if (firstMode != NoTokenMode
                && firstMode != currentMode
                && Interlocked.Exchange(ref _tokenModeChangeLogged, 1) == 0)
            {
                s_tokenModeChanged(_logger, DescribeTokenMode(firstMode), DescribeTokenMode(currentMode), null);
            }
        }

        private static string DescribeTokenMode(int mode) => mode == AppTokenMode ? "app" : "user";

        private async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, AuthorizationHeaderProviderOptions options, CancellationToken cancellationToken)
        {
            ITokenAcquirer tokenAcquirer = _tokenAcquirerFactory.GetTokenAcquirer(_authenticationSchemeInformationProvider.GetEffectiveAuthenticationScheme(options.AcquireTokenOptions.AuthenticationOptionsName));
            AcquireTokenResult result;
            if (options.RequestAppToken)
            {
                result = await tokenAcquirer.GetTokenForAppAsync(requestContext.Scopes.First(), options.AcquireTokenOptions, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                result = await tokenAcquirer.GetTokenForUserAsync(requestContext.Scopes, options.AcquireTokenOptions, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            return new AccessToken(result.AccessToken!, result.ExpiresOn);
        }

        // Uses the non-virtual base copy constructors so derived option types cannot return shared state.
        private static AuthorizationHeaderProviderOptions CloneOptions(AuthorizationHeaderProviderOptions options)
        {
            var clone = new AuthorizationHeaderProviderOptions(options)
            {
                RequestAppToken = options.RequestAppToken,
            };

            AcquireTokenOptions? source = options.AcquireTokenOptions;
            if (source is null)
            {
                clone.AcquireTokenOptions = new AcquireTokenOptions();
                return clone;
            }

            clone.AcquireTokenOptions = new AcquireTokenOptions(source)
            {
                ManagedIdentity = source.ManagedIdentity is null
                    ? null
                    : new ManagedIdentityOptions { UserAssignedClientId = source.ManagedIdentity.UserAssignedClientId },
            };
            OptionsDictionaryCloner.Copy(source, clone.AcquireTokenOptions);
            return clone;
        }

        private sealed class ConfiguredTokenCredential : TokenCredential
        {
            private readonly MicrosoftIdentityTokenCredential _credential;
            private readonly AuthorizationHeaderProviderOptions _options;

            public ConfiguredTokenCredential(MicrosoftIdentityTokenCredential credential, AuthorizationHeaderProviderOptions options)
            {
                _credential = credential;
                _options = options;
            }

            public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
            {
                return GetTokenAsync(requestContext, cancellationToken).GetAwaiter().GetResult();
            }

            public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
            {
                // Acquirers may update request options; never give them the stored configuration.
                return _credential.GetTokenAsync(requestContext, CloneOptions(_options), cancellationToken);
            }
        }
    }
}
