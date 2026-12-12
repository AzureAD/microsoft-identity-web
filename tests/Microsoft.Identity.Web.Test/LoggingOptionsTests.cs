// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Logging;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    [CollectionDefinition(nameof(LoggingOptionsTests), DisableParallelization = true)]
    public class LoggingOptionsTestsCollection
    {
    }

    // IdentityModelEventSource settings are process-wide, so these tests don't run in parallel
    // and restore the original values when they finish.
    [Collection(nameof(LoggingOptionsTests))]
    public class LoggingOptionsTests
    {
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        public void Builder_SetsLogCompleteSecurityArtifact_OnlyWhenPiiLoggingIsEnabled(
            bool enablePiiLogging,
            bool logCompleteSecurityArtifact,
            bool expected)
        {
            RunWithIdentityModelLoggingRestored(() =>
            {
                IdentityModelEventSource.LogCompleteSecurityArtifact = false;

                _ = new TestAuthenticationBuilder(CreateSection(enablePiiLogging, logCompleteSecurityArtifact));

                Assert.Equal(expected, IdentityModelEventSource.LogCompleteSecurityArtifact);
            });
        }

        [Fact]
        public void Builder_DoesNotResetLogCompleteSecurityArtifact_SetInCode()
        {
            RunWithIdentityModelLoggingRestored(() =>
            {
                IdentityModelEventSource.LogCompleteSecurityArtifact = true;

                _ = new TestAuthenticationBuilder(CreateSection(enablePiiLogging: true, logCompleteSecurityArtifact: false));

                Assert.True(IdentityModelEventSource.LogCompleteSecurityArtifact);
            });
        }

        private static IConfigurationSection CreateSection(bool enablePiiLogging, bool logCompleteSecurityArtifact)
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AzureAd:EnablePiiLogging"] = enablePiiLogging.ToString(),
                    ["AzureAd:LogCompleteSecurityArtifact"] = logCompleteSecurityArtifact.ToString(),
                })
                .Build()
                .GetSection("AzureAd");
        }

        private static void RunWithIdentityModelLoggingRestored(System.Action test)
        {
            bool showPii = IdentityModelEventSource.ShowPII;
            bool logCompleteSecurityArtifact = IdentityModelEventSource.LogCompleteSecurityArtifact;
            try
            {
                test();
            }
            finally
            {
                IdentityModelEventSource.ShowPII = showPii;
                IdentityModelEventSource.LogCompleteSecurityArtifact = logCompleteSecurityArtifact;
            }
        }

        private sealed class TestAuthenticationBuilder : MicrosoftIdentityBaseAuthenticationBuilder
        {
            public TestAuthenticationBuilder(IConfigurationSection configurationSection)
                : base(new ServiceCollection(), configurationSection)
            {
            }
        }
    }
}
