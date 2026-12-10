// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class MergedOptionsTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("existing-secret")]
        public void ConfidentialClientApplicationOptions_ClientSecretRoundTrip_PreservesPrecedence(string? existingSecret)
        {
            // Arrange
            var options = new ConfidentialClientApplicationOptions();
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
            options.ClientSecret = "test-only-secret";
#pragma warning restore CS0618
            var mergedOptions = new MergedOptions { ClientSecret = existingSecret };

            // Act
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(options, mergedOptions);
            var roundTrippedOptions = mergedOptions.ConfidentialClientApplicationOptions;

            // Assert
            string expectedSecret = existingSecret ?? "test-only-secret";
            Assert.Equal(expectedSecret, mergedOptions.ClientSecret);
#pragma warning disable CS0618 // Intentionally verify the legacy MSAL options round trip.
            Assert.Equal(expectedSecret, roundTrippedOptions.ClientSecret);
#pragma warning restore CS0618
        }

        // application options
        private readonly string _appOptionsAuthority = "microsoftIdentityApplicationOptionsAuthority";
        private readonly string _appOptionsAzureRegion = "microsoftIdentityApplicationOptionsAzureRegion";
        private readonly string[] _appOptionsClientCapabilities = new string[] { "microsoftIdentityApplicationOptionsClientCapabilities" };
        private readonly string _appOptionsClientId = "microsoftIdentityApplicationOptionsClientId";
        private readonly string _appOptionsDomain = "microsoftIdentityApplicationOptionsDomain";
        private readonly string _appOptionsEditProfile = "microsoftIdentityApplicationOptionsEditProfilePolicyId";
        private readonly string _appOptionsErrorPath = "/microsoftIdentityApplicationOptionsErrorPath";
        private readonly IEnumerable<CredentialDescription> _appOptionsClientCredentials = new CredentialDescription[] { new CredentialDescription() { SourceType = CredentialSource.ClientSecret, ClientSecret = "blah" } };
        private readonly string _appOptionsInstance = "microsoftIdentityApplicationOptionsInstance";
        private readonly string _appOptionsResetPath = "/microsoftIdentityApplicationOptionsResetPasswordPath";
        private readonly string _appOptionsPasswordRestId = "microsoftIdentityApplicationOptionsResetPasswordPolicyId";
        private readonly string _appOptionsSuSiPolicyId = "microsoftIdentityApplicationOptionsSignUpSignInPolicyId";
        private readonly string _appOptionsTenantId = "microsoftIdentityApplicationOptionsTenantId";
        private readonly IEnumerable<CredentialDescription> _appOptionsTokenDecryptCreds = new CredentialDescription[] { new CredentialDescription() };

        // MS Identity options
        private readonly string _msIdentityOptionsAccessDeniedPath = "/microsoftIdentityOptionsAccessDeniedPath";
        private readonly string _msIdentityOptionsAuthority = "/microsoftIdentityOptionsAuthority";
        private readonly string _msIdentityCallbackPath = "/microsoftIdentityOptionsCallbackPath";
        private readonly string _msIdentityClaimsIssuer = "/microsoftIdentityOptionsClaimsIssuer";
        private readonly IEnumerable<CertificateDescription> _msIdentityClientCertificates = new CertificateDescription[] { new CertificateDescription() { } };
        private readonly IEnumerable<CredentialDescription> _msIdentityClientCredentials = new CredentialDescription[] { new CredentialDescription() { SourceType = CredentialSource.ClientSecret, ClientSecret = "blah" } };
        private readonly CertificatelessOptions _msIdentityClientCredsUsingMI = new CertificatelessOptions();
        private readonly string _msIdentityClientId = "/microsoftIdentityOptionsClientId";
        private readonly string _msIdentityClientSecret = "/microsoftIdentityOptionsClientSecret";
        private readonly string _msIdentityDomain = "/microsoftIdentityOptionsDomain";
        private readonly string _msIdentityEditProfile = "/microsoftIdentityOptionsEditProfilePolicyId";
        private readonly string _msIdentityForwardAuth = "/microsoftIdentityOptionsForwardAuthenticate";
        private readonly string _msIdentityForwardChallenge = "/microsoftIdentityOptionsForwardChallenge";
        private readonly string _msIdentityForwardDefault = "/microsoftIdentityOptionsForwardDefault";
        private readonly string _msIdentityForwardForbid = "/microsoftIdentityOptionsForwardForbid";
        private readonly string _msIdentityForwardSignIn = "/microsoftIdentityOptionsForwardSignIn";
        private readonly string _msIdentityForwardSignOut = "/microsoftIdentityOptionsForwardSignOut";
        private readonly string _msIdentityInstance = "/microsoftIdentityOptionsInstance";
        private readonly string _msIdentityMetadata = "/microsoftIdentityOptionsMetadataAddress";
        private readonly string _msIdentityPrompt = "/microsoftIdentityOptionsPrompt";
        private readonly string _msIdentityRemoteSignOutPath = "/microsoftIdentityOptionsRemoteSignOutPath";
        private readonly string _msIdentityResetPasswordId = "/microsoftIdentityOptionsResetPasswordPolicyId";
        private readonly string _msIdentityResource = "/microsoftIdentityOptionsResource";
        private readonly string _msIdentityResponseMode = "/microsoftIdentityOptionsResponseMode";
        private readonly string _msIdentityResponseType = "/microsoftIdentityOptionsResponseType";
        private readonly string _msIdentityReturnUrlParameter = "/microsoftIdentityOptionsReturnUrlParameter";
        private readonly string _msIdentitySignedOutCallbackPath = "/microsoftIdentityOptionsSignedOutCallbackPath";
        private readonly string _msIdentitySignedOutRedirectUri = "/microsoftIdentityOptionsSignedOutRedirectUri";
        private readonly string _msIdentitySignedInScheme = "/microsoftIdentityOptionsSignInScheme";
        private readonly string _msIdentitySignedOutScheme = "/microsoftIdentityOptionsSignOutScheme";
        private readonly string _msIdentitySuSiPolicyId = "/microsoftIdentityOptionsSignUpSignInPolicyId";
        private readonly string _msIdentityTenantId = "/microsoftIdentityOptionsTenantId";
        private readonly IEnumerable<CertificateDescription> _msIdentityTokenDecryptCertificates = new CertificateDescription[] { new CertificateDescription() { } };
        private readonly IEnumerable<CredentialDescription> _msIdentityTokenDecryptDescription = new CredentialDescription[] { new CredentialDescription() { SourceType = CredentialSource.ClientSecret, ClientSecret = "blah" } };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UpdateMergedOptionsFromMicrosoftIdentityApplicationOptions_Then_DefaultMicrosoftIdentityOptions_Test(bool microsoftIdentityApplicationOptionsFirst)
        {
            // Arrange
            MicrosoftIdentityApplicationOptions microsoftIdentityApplicationOptions = new MicrosoftIdentityApplicationOptions();
            microsoftIdentityApplicationOptions.AllowWebApiToBeAuthorizedByACL = true;
            microsoftIdentityApplicationOptions.Authority = _appOptionsAuthority;
            microsoftIdentityApplicationOptions.AzureRegion = _appOptionsAzureRegion;
            microsoftIdentityApplicationOptions.ClientCapabilities = _appOptionsClientCapabilities;
            microsoftIdentityApplicationOptions.ClientCredentials = _appOptionsClientCredentials;
            microsoftIdentityApplicationOptions.ClientId = _appOptionsClientId;
            microsoftIdentityApplicationOptions.Domain = _appOptionsDomain;
            microsoftIdentityApplicationOptions.EditProfilePolicyId = _appOptionsEditProfile;
            microsoftIdentityApplicationOptions.EnablePiiLogging = true;
            microsoftIdentityApplicationOptions.ErrorPath = _appOptionsErrorPath;
            microsoftIdentityApplicationOptions.Instance = _appOptionsInstance;
            microsoftIdentityApplicationOptions.ResetPasswordPath = _appOptionsResetPath;
            microsoftIdentityApplicationOptions.ResetPasswordPolicyId = _appOptionsPasswordRestId;
            microsoftIdentityApplicationOptions.SendX5C = true;
            microsoftIdentityApplicationOptions.SignUpSignInPolicyId = _appOptionsSuSiPolicyId;
            microsoftIdentityApplicationOptions.TenantId = _appOptionsTenantId;
            microsoftIdentityApplicationOptions.TokenDecryptionCredentials = _appOptionsTokenDecryptCreds;
            microsoftIdentityApplicationOptions.WithSpaAuthCode = true;

            // Act
            MergedOptions mergedOptions = new();
            if (microsoftIdentityApplicationOptionsFirst)
            {
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityApplicationOptions(microsoftIdentityApplicationOptions, mergedOptions);
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(new MicrosoftIdentityOptions(), mergedOptions);
            }
            else
            {
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(new MicrosoftIdentityOptions(), mergedOptions);
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityApplicationOptions(microsoftIdentityApplicationOptions, mergedOptions);
            }

            // Assert
            Assert.True(mergedOptions.AllowWebApiToBeAuthorizedByACL);
            Assert.Equal(_appOptionsAuthority, mergedOptions.Authority);
            Assert.Equal(_appOptionsAzureRegion, mergedOptions.AzureRegion);
            Assert.Equal(_appOptionsClientCapabilities, mergedOptions.ClientCapabilities!);
            Assert.Equal(_appOptionsClientId, mergedOptions.ClientId);
            Assert.Equal(_appOptionsDomain, mergedOptions.Domain);
            Assert.Equal(_appOptionsEditProfile, mergedOptions.EditProfilePolicyId);
            Assert.True(mergedOptions.EnablePiiLogging);
            Assert.Equal(_appOptionsErrorPath, mergedOptions.ErrorPath);
            Assert.Equal(_appOptionsClientCredentials, mergedOptions.ClientCredentials!);
            Assert.Equal(_appOptionsInstance, mergedOptions.Instance);
            Assert.Equal(_appOptionsResetPath, mergedOptions.ResetPasswordPath);
            Assert.Equal(_appOptionsPasswordRestId, mergedOptions.ResetPasswordPolicyId);
            Assert.True(mergedOptions.SendX5C);
            Assert.Equal(_appOptionsSuSiPolicyId, mergedOptions.SignUpSignInPolicyId);
            Assert.Equal(_appOptionsTenantId, mergedOptions.TenantId);
            Assert.Equal(_appOptionsTokenDecryptCreds, mergedOptions.TokenDecryptionCredentials!);
            Assert.True(mergedOptions.WithSpaAuthCode);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UpdateMergedOptionsFromMicrosoftIdentityOptions_ThenMicrosoftIdentityApplicationOptions_Test(bool microsoftIdentityOptionsFirst)
        {
            // Arrange
            MicrosoftIdentityOptions microsoftIdentityOptions = new MicrosoftIdentityOptions();
            microsoftIdentityOptions.AccessDeniedPath = _msIdentityOptionsAccessDeniedPath;
            microsoftIdentityOptions.AllowWebApiToBeAuthorizedByACL = true;
            microsoftIdentityOptions.Authority = _msIdentityOptionsAuthority;
            microsoftIdentityOptions.CallbackPath = _msIdentityCallbackPath;
            microsoftIdentityOptions.ClaimsIssuer = _msIdentityClaimsIssuer;
            microsoftIdentityOptions.ClientCertificates = _msIdentityClientCertificates;
            microsoftIdentityOptions.ClientCredentials = _msIdentityClientCredentials;
            microsoftIdentityOptions.ClientCredentialsUsingManagedIdentity = _msIdentityClientCredsUsingMI;
            microsoftIdentityOptions.ClientId = _msIdentityClientId;
            microsoftIdentityOptions.ClientSecret = _msIdentityClientSecret;
            microsoftIdentityOptions.DisableTelemetry = true;
            microsoftIdentityOptions.Domain = _msIdentityDomain;
            microsoftIdentityOptions.EditProfilePolicyId = _msIdentityEditProfile;
            microsoftIdentityOptions.ForwardAuthenticate = _msIdentityForwardAuth;
            microsoftIdentityOptions.ForwardChallenge = _msIdentityForwardChallenge;
            microsoftIdentityOptions.ForwardDefault = _msIdentityForwardDefault;
            microsoftIdentityOptions.ForwardForbid = _msIdentityForwardForbid;
            microsoftIdentityOptions.ForwardSignIn = _msIdentityForwardSignIn;
            microsoftIdentityOptions.ForwardSignOut = _msIdentityForwardSignOut;
            microsoftIdentityOptions.GetClaimsFromUserInfoEndpoint = true;
            microsoftIdentityOptions.Instance = _msIdentityInstance;
            microsoftIdentityOptions.LegacyCacheCompatibilityEnabled = true;
            microsoftIdentityOptions.MapInboundClaims = true;
            microsoftIdentityOptions.MetadataAddress = _msIdentityMetadata;
            microsoftIdentityOptions.Prompt = _msIdentityPrompt;
            microsoftIdentityOptions.RefreshOnIssuerKeyNotFound = true;
            microsoftIdentityOptions.RemoteSignOutPath = _msIdentityRemoteSignOutPath;
            microsoftIdentityOptions.RequireHttpsMetadata = true;
            microsoftIdentityOptions.ResetPasswordPolicyId = _msIdentityResetPasswordId;
            microsoftIdentityOptions.Resource = _msIdentityResource;
            microsoftIdentityOptions.ResponseMode = _msIdentityResponseMode;
            microsoftIdentityOptions.ResponseType = _msIdentityResponseType;
            microsoftIdentityOptions.ReturnUrlParameter = _msIdentityReturnUrlParameter;
            microsoftIdentityOptions.SaveTokens = true;
            microsoftIdentityOptions.SendX5C = true;
            microsoftIdentityOptions.SignedOutCallbackPath = _msIdentitySignedOutCallbackPath;
            microsoftIdentityOptions.SignedOutRedirectUri = _msIdentitySignedOutRedirectUri;
            microsoftIdentityOptions.SignInScheme = _msIdentitySignedInScheme;
            microsoftIdentityOptions.SignOutScheme = _msIdentitySignedOutScheme;
            microsoftIdentityOptions.SignUpSignInPolicyId = _msIdentitySuSiPolicyId;
            microsoftIdentityOptions.SkipUnrecognizedRequests = true;
            microsoftIdentityOptions.TenantId = _msIdentityTenantId;
            microsoftIdentityOptions.TokenDecryptionCertificates = _msIdentityTokenDecryptCertificates;
            //TODO: add another test for this case microsoftIdentityOptions.TokenDecryptionCredentials = _msIdentityTokenDecryptDescription;
            microsoftIdentityOptions.UsePkce = true;
            microsoftIdentityOptions.UseTokenLifetime = true;
            microsoftIdentityOptions.WithSpaAuthCode = true;

            // Act
            MergedOptions mergedOptions = new MergedOptions();
            if (microsoftIdentityOptionsFirst)
            {
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(microsoftIdentityOptions, mergedOptions);
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityApplicationOptions(new MicrosoftIdentityApplicationOptions(), mergedOptions);
            }
            else
            {
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityApplicationOptions(new MicrosoftIdentityApplicationOptions(), mergedOptions);
                MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(microsoftIdentityOptions, mergedOptions);
            }

            // Assert
            Assert.Equal(_msIdentityOptionsAccessDeniedPath, mergedOptions.AccessDeniedPath);
            Assert.Equal(_msIdentityOptionsAuthority, mergedOptions.Authority);
            Assert.Equal(_msIdentityCallbackPath, mergedOptions.CallbackPath);
            Assert.Equal(_msIdentityClaimsIssuer, mergedOptions.ClaimsIssuer);
            Assert.Null(mergedOptions.ClientCertificates);
            Assert.Equal(_msIdentityClientCredentials, mergedOptions.ClientCredentials!);
            Assert.Equal(_msIdentityClientCredsUsingMI, mergedOptions.ClientCredentialsUsingManagedIdentity);
            Assert.Equal(_msIdentityClientId, mergedOptions.ClientId);
            Assert.Null(mergedOptions.ClientSecret); // client secret no longer used directly, but through clientCredentials
            Assert.Equal(_msIdentityDomain, mergedOptions.Domain);
            Assert.Equal(_msIdentityEditProfile, mergedOptions.EditProfilePolicyId);
            Assert.Equal(_msIdentityForwardAuth, mergedOptions.ForwardAuthenticate);
            Assert.Equal(_msIdentityForwardChallenge, mergedOptions.ForwardChallenge);
            Assert.Equal(_msIdentityForwardDefault, mergedOptions.ForwardDefault);
            Assert.Equal(_msIdentityForwardForbid, mergedOptions.ForwardForbid);
            Assert.Equal(_msIdentityForwardSignIn, mergedOptions.ForwardSignIn);
            Assert.Equal(_msIdentityForwardSignOut, mergedOptions.ForwardSignOut);
            Assert.Equal(_msIdentityInstance, mergedOptions.Instance);
            Assert.Equal(_msIdentityMetadata, mergedOptions.MetadataAddress);
            Assert.Equal(_msIdentityPrompt, mergedOptions.Prompt);
            Assert.Equal(_msIdentityRemoteSignOutPath, mergedOptions.RemoteSignOutPath);
            Assert.Equal(_msIdentityResetPasswordId, mergedOptions.ResetPasswordPolicyId);
            Assert.Equal(_msIdentityResource, mergedOptions.Resource);
            Assert.Equal(_msIdentityResponseMode, mergedOptions.ResponseMode);
            Assert.Equal(_msIdentityResponseType, mergedOptions.ResponseType);
            Assert.Equal(_msIdentityReturnUrlParameter, mergedOptions.ReturnUrlParameter);
            Assert.Equal(_msIdentitySignedOutCallbackPath, mergedOptions.SignedOutCallbackPath);
            Assert.Equal(_msIdentitySignedOutRedirectUri, mergedOptions.SignedOutRedirectUri);
            Assert.Equal(_msIdentitySignedInScheme, mergedOptions.SignInScheme);
            Assert.Equal(_msIdentitySignedOutScheme, mergedOptions.SignOutScheme);
            Assert.Equal(_msIdentitySuSiPolicyId, mergedOptions.SignUpSignInPolicyId);
            Assert.Equal(_msIdentityTenantId, mergedOptions.TenantId);
            Assert.Equal(_msIdentityTokenDecryptCertificates, mergedOptions.TokenDecryptionCertificates!);
            Assert.Equal(_msIdentityTokenDecryptCertificates!.First(), mergedOptions.TokenDecryptionCredentials!.First());
            Assert.True(mergedOptions.AllowWebApiToBeAuthorizedByACL);
            Assert.True(mergedOptions.DisableTelemetry);
            Assert.True(mergedOptions.GetClaimsFromUserInfoEndpoint);
            Assert.True(mergedOptions.LegacyCacheCompatibilityEnabled);
            Assert.True(mergedOptions.MapInboundClaims);
            Assert.True(mergedOptions.RefreshOnIssuerKeyNotFound);
            Assert.True(mergedOptions.RequireHttpsMetadata);
            Assert.True(mergedOptions.SaveTokens);
            Assert.True(mergedOptions.SendX5C);
            Assert.True(mergedOptions.SkipUnrecognizedRequests);
            Assert.True(mergedOptions.UsePkce);
            Assert.True(mergedOptions.UseTokenLifetime);
            Assert.True(mergedOptions.WithSpaAuthCode);
        }

        [Theory]
        [InlineData("https://login.microsoftonline.com", "https://login.microsoftonline.com/")]
        [InlineData("https://login.microsoftonline.com/", "https://login.microsoftonline.com/")] // Already has trailing slash
        public void PrepareAuthorityInstanceForMsal_PreparesInstance_WhenInstanceIsSet(
            string instance,
            string expectedPreparedInstance)
        {
            // Arrange
            var options = new MergedOptions { Instance = instance, TenantId = "common" }; // TenantId is set, so Authority shouldn't be parsed

            // Act
            options.PrepareAuthorityInstanceForMsal();

            // Assert
            Assert.Equal(expectedPreparedInstance, options.PreparedInstance);
            Assert.Equal(instance, options.Instance); // Original Instance remains unchanged
        }

        [Fact]
        public void PrepareAuthorityInstanceForMsal_DoesNothing_WhenAuthorityAndInstanceAreNull()
        {
            // Arrange
            var options = new MergedOptions();

            // Act
            options.PrepareAuthorityInstanceForMsal();

            // Assert
            Assert.Null(options.Instance);
            Assert.Null(options.TenantId);
            Assert.Null(options.PreparedInstance);
        }

        [Fact]
        public void PrepareAuthorityInstanceForMsal_DoesNotParseAuthority_WhenInstanceAndTenantIdAreSet()
        {
            // Arrange
            var options = new MergedOptions
            {
                Authority = "https://login.microsoftonline.com/common", // Should be ignored
                Instance = "https://login.microsoftonline.us/",
                TenantId = "organizations"
            };

            // Act
            options.PrepareAuthorityInstanceForMsal();

            // Assert
            Assert.Equal("https://login.microsoftonline.us/", options.Instance); // Instance remains unchanged
            Assert.Equal("organizations", options.TenantId); // TenantId remains unchanged
            Assert.Equal("https://login.microsoftonline.us/", options.PreparedInstance); // PreparedInstance based on original Instance
        }

        [Fact]
        public void PrepareAuthorityInstanceForMsal_LeavesNullPreparedInstance_WhenNoConfigurationProvided()
        {
            // This test verifies the scenario from issue #2921 where a misconfigured key
            // (e.g., "ManagedIdentity " with trailing space instead of "ManagedIdentity")
            // results in null Instance and null Authority, which should leave PreparedInstance as null
            
            // Arrange
            var options = new MergedOptions();
            // Simulating the scenario where configuration keys have typos and don't bind correctly

            // Act
            options.PrepareAuthorityInstanceForMsal();

            // Assert
            Assert.Null(options.Instance);
            Assert.Null(options.TenantId);
            Assert.Null(options.Authority);
            Assert.Null(options.PreparedInstance);
        }

        [Fact]
        public async Task ConfidentialClientApplicationOptions_IsThreadSafe()
        {
            // Arrange
            var mergedOptions = new MergedOptions
            {
                ClientId = "test-client-id",
                ClientSecret = "test-client-secret",
                Instance = "https://login.microsoftonline.com/",
                TenantId = "test-tenant-id",
            };

            const int threadCount = 50;
            var barrier = new Barrier(threadCount);
            var results = new Microsoft.Identity.Client.ConfidentialClientApplicationOptions[threadCount];

            // Act
            var tasks = Enumerable.Range(0, threadCount).Select(i => Task.Run(() =>
            {
                barrier.SignalAndWait();
                results[i] = mergedOptions.ConfidentialClientApplicationOptions;
            })).ToArray();
            await Task.WhenAll(tasks);

            // Assert
            for (int i = 0; i < threadCount; i++)
            {
                Assert.NotNull(results[i]);
                Assert.Equal("test-client-id", results[i].ClientId);
#pragma warning disable CS0618 // Intentionally verify the legacy MSAL options round trip.
                Assert.Equal("test-client-secret", results[i].ClientSecret);
#pragma warning restore CS0618
                Assert.Equal("test-tenant-id", results[i].TenantId);
            }
        }
    }
}
