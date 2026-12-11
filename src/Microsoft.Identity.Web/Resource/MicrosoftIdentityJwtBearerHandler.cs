// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Identity.Web.Resource
{
    /// <summary>
    /// Preserves claims validation when JWT bearer events are resolved from dependency injection.
    /// </summary>
    internal sealed class MicrosoftIdentityJwtBearerHandler : JwtBearerHandler
    {
        private readonly IMergedOptionsStore _mergedOptions;

        public MicrosoftIdentityJwtBearerHandler(
            IOptionsMonitor<JwtBearerOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
#if !NET8_0_OR_GREATER
            ISystemClock clock,
#endif
            IMergedOptionsStore mergedOptions)
#if NET8_0_OR_GREATER
            : base(options, new JwtBearerLoggerFactory(logger), encoder)
#else
            : base(options, new JwtBearerLoggerFactory(logger), encoder, clock)
#endif
        {
            _mergedOptions = mergedOptions;
        }

        protected override async Task InitializeEventsAsync()
        {
            await base.InitializeEventsAsync().ConfigureAwait(false);
            if (Options.EventsType == null || _mergedOptions.Get(Scheme.Name).AllowWebApiToBeAuthorizedByACL)
            {
                return;
            }

            // Decorate only this handler's resolved events; keep Options.Events as the consumer's delegation target.
            JwtBearerEvents events = Events;
            var protectedEvents = new JwtBearerEvents
            {
                OnMessageReceived = context => events.MessageReceived(context),
                OnAuthenticationFailed = context => events.AuthenticationFailed(context),
                OnChallenge = context => events.Challenge(context),
                OnForbidden = context => events.Forbidden(context),
                OnTokenValidated = context => context.Result?.Failure != null
                    ? Task.CompletedTask
                    : events.TokenValidated(context),
            };
            MicrosoftIdentityWebApiAuthenticationBuilderExtensions.ChainOnTokenValidatedEventForClaimsValidation(
                protectedEvents, Scheme.Name);
            Events = protectedEvents;
        }

        private sealed class JwtBearerLoggerFactory : ILoggerFactory
        {
            private readonly ILoggerFactory _factory;

            public JwtBearerLoggerFactory(ILoggerFactory factory)
            {
                _factory = factory;
            }

            public ILogger CreateLogger(string categoryName)
            {
                return _factory.CreateLogger(typeof(JwtBearerHandler).FullName!);
            }

            public void AddProvider(ILoggerProvider provider)
            {
                _factory.AddProvider(provider);
            }

            public void Dispose()
            {
                // The service provider owns the underlying factory.
            }
        }
    }
}
