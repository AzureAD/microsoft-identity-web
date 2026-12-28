// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Abstractions;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    public class ServiceCollectionExtensionForAzureCredsTests
    {
        [Fact]
        public void AddMicrosoftIdentityAzureTokenCredential_RegistersExpectedServices()
        {
            // Arrange
            var services = new ServiceCollection();

            // Act
            var result = services.AddMicrosoftIdentityAzureTokenCredential();

            // Assert
            Assert.Same(services, result);
            var descriptor = services.FirstOrDefault(s => s.ServiceType == typeof(MicrosoftIdentityTokenCredential));
            Assert.NotNull(descriptor);
            Assert.Equal(ServiceLifetime.Transient, descriptor.Lifetime);
        }

        [Fact]
        public void AddMicrosoftIdentityAzureTokenCredential_ResolvesOnlyWithinScope()
        {
            // Arrange
            var services = new ServiceCollection();

            // Mock the dependencies needed for MicrosoftIdentityTokenCredential
            services.AddScoped<ITokenAcquirerFactory>(sp => Substitute.For<ITokenAcquirerFactory>());
            services.AddScoped<Abstractions.IAuthenticationSchemeInformationProvider>(sp => Substitute.For<Abstractions.IAuthenticationSchemeInformationProvider>());

            // Act
            services.AddMicrosoftIdentityAzureTokenCredential();
            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            using var scope = serviceProvider.CreateScope();

            // Assert
            var first = scope.ServiceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>();
            var second = scope.ServiceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>();
            Assert.NotSame(first, second);
            Assert.NotSame(first.Options, second.Options);
            Assert.Throws<InvalidOperationException>(() => serviceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>());
        }

        [Fact]
        public async Task AddMicrosoftIdentityAzureTokenCredential_WithLogger_ReportsTokenModeChange()
        {
            // Arrange
            var services = new ServiceCollection();
            var acquirer = Substitute.For<ITokenAcquirer>();
            var result = new AcquireTokenResult("token", DateTimeOffset.UtcNow.AddHours(1), "tenant", "id-token", Array.Empty<string>(), Guid.Empty, "Bearer");
            acquirer.GetTokenForUserAsync(default!, default, default, default).ReturnsForAnyArgs(Task.FromResult(result));
            acquirer.GetTokenForAppAsync(default!, default, default).ReturnsForAnyArgs(Task.FromResult(result));
            var factory = Substitute.For<ITokenAcquirerFactory>();
            factory.GetTokenAcquirer(Arg.Any<string>()).Returns(acquirer);
            var logger = new TokenModeCapturingLogger();
            services.AddScoped(_ => factory);
            services.AddScoped(_ => Substitute.For<Abstractions.IAuthenticationSchemeInformationProvider>());
            services.AddSingleton<ILogger<MicrosoftIdentityTokenCredential>>(logger);
            services.AddMicrosoftIdentityAzureTokenCredential();
            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            using var scope = serviceProvider.CreateScope();
            var credential = scope.ServiceProvider.GetRequiredService<MicrosoftIdentityTokenCredential>();
            var context = new TokenRequestContext(new[] { "https://storage.azure.com/.default" });

            // Act
            await credential.GetTokenAsync(context, CancellationToken.None);
            credential.Options.RequestAppToken = true;
            await credential.GetTokenAsync(context, CancellationToken.None);

            // Assert
            Assert.Single(logger.Entries);
        }
    }
}
