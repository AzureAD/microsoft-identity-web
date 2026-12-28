# Microsoft.Identity.Web.Azure

[![NuGet](https://img.shields.io/nuget/v/Microsoft.Identity.Web.Azure.svg?style=flat-square&label=nuget)](https://www.nuget.org/packages/Microsoft.Identity.Web.Azure/)

This package enables ASP.NET Core web apps and web APIs to use the Azure SDKs with the Microsoft identity platform (formerly Azure AD v2.0).

## Features

- **MicrosoftIdentityTokenCredential** - Provides seamless integration between Microsoft.Identity.Web and Azure SDK's TokenCredential, enabling your application to use Azure services with Microsoft Entra ID (formerly Azure Active Directory) authentication.
- Supports both user delegated and application permission scenarios
- Works with the standard Azure SDK authentication flow
- Is transient: each dependency-injection resolution receives its own credential and mutable options.
- Provides `WithOptions(...)` to create client-owned credentials with isolated acquisition configuration.

## Installation

```sh
dotnet add package Microsoft.Identity.Web.Azure
```

## Usage

### Basic setup

1. Register the Azure Token Credential in your service collection:

```cshap
// In your Startup.cs or Program.cs
using Azure.Storage.Blobs;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;

public void ConfigureServices(IServiceCollection services)
{
    // Register Microsoft Identity Web
    services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
      .AddMicrosoftIdentityWebAppAuthentication(Configuration)
      .EnableTokenAcquisitionToCallDownstreamApi();

    services.AddInMemoryTokenCaches() // or others

    // Add the Azure Token Credential
    services.AddMicrosoftIdentityAzureTokenCredential();
}
```

### Using with Azure SDK clients

Once registered, the MicrosoftIdentityAzureTokenCredential can be injected directly into your controllers or services:
Use `WithOptions(...)` before constructing each Azure SDK client. Do not share a mutable
credential across clients with different user, application, or agent identities.
See [credential ownership and configuration](docs/calling-downstream-apis/azure-sdks.md#credential-ownership-and-configuration).

// Direct injection into a controller or Razor Page

```csharp
using Azure.Core;
using Microsoft.Identity.Abstractions;

[Authorize]
public class BlobController : Controller
{
    private readonly TokenCredential _tokenCredential;

    public BlobController(
        MicrosoftIdentityTokenCredential tokenCredential)
    {
        _tokenCredential = tokenCredential.WithOptions(
            new AuthorizationHeaderProviderOptions { RequestAppToken = true });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadBlob(string containerName, string blobName)
    {
        try
        {
            BlobContainerClient containerClient = new BlobContainerClient(new Uri($"https://storageaccountname.blob.core.windows.net/{containerName}"), _tokenCredential);

            var blobClient = containerClient.GetBlobClient(blobName);

            // Check if blob exists
            if (!await blobClient.ExistsAsync())
            {
                return NotFound($"Blob '{blobName}' not found in container '{containerName}'");
            }

            // Download the blob content
            var response = await blobClient.DownloadContentAsync();
            string content = response.Value.Content.ToString();

            return Content(content);
        }
        catch (Exception ex)
        {
            return StatusCode(500, $"Error accessing blob: {ex.Message}");
        }
    }
}
```

For Razor Pages, you can similarly inject the client directly:

```csharp
using Azure.Core;
using Microsoft.Identity.Abstractions;

public class BlobModel : PageModel
{
    private readonly TokenCredential _tokenCredential;

    public BlobModel(MicrosoftIdentityTokenCredential tokenCredential)
    {
        _tokenCredential = tokenCredential.WithOptions(
            new AuthorizationHeaderProviderOptions { RequestAppToken = false });
    }

    public async Task<IActionResult> OnGetAsync(string containerName, string blobName)
    {
        BlobContainerClient containerClient = new BlobContainerClient(new Uri($"https://storageaccountname.blob.core.windows.net/{containerName}"), _tokenCredential);
        // ...rest of the implementation
    }
}
```

### How does this differ

Azure SDK clients are usually reused, but the token-acquisition dependencies and delegated user
context can be scoped to a request. Transient credential registration does not make those
dependencies safe to capture in a singleton client. Reuse clients only within the lifetime of
their dependencies and configure a separate `WithOptions(...)` credential for each identity.

### Advanced scenarios

#### Using with specific authentication schemes

If your application has multiple authentication schemes, you can specify which one to use:
// Configure the token credential to use a specific authentication scheme
tokenCredential.Options.AcquireTokenOptions.AuthenticationOptionsName = OpenIdConnectDefaults.AuthenticationScheme;

#### Custom configuration

You can customize the token acquisition behavior:

```cs
// Configure additional options
tokenCredential.Options.AcquireTokenOptions.CorrelationId = Guid.NewGuid();
tokenCredential.Options.AcquireTokenOptions.Tenant = "GUID";
var configuredCredential = tokenCredential.WithOptions(tokenCredential.Options);
```

Configure legacy `Options` only before creating the client-owned snapshot. Later changes to
the original options do not affect `configuredCredential`.

## Credential Status (v4)

| Credential | Status | Guidance |
|------------|--------|----------|
| `MicrosoftIdentityTokenCredential` | Recommended | Create a separate `WithOptions(...)` credential for each user, app, or agent identity before constructing the Azure SDK client. |
| `TokenAcquirerTokenCredential` | Obsolete | Replace with `MicrosoftIdentityTokenCredential`. See [migration guide](https://aka.ms/ms-id-web/v3-to-v4). |
| `TokenAcquirerAppTokenCredential` | Obsolete | Replace with `MicrosoftIdentityTokenCredential.WithOptions(new AuthorizationHeaderProviderOptions { RequestAppToken = true })`. See [migration guide](https://aka.ms/ms-id-web/v3-to-v4). |

## Integration with Azure SDKs

This package enables integration with [Azure SDKs for .NET](https://learn.microsoft.com/dotnet/azure/sdk/azure-sdk-for-dotnet), including but not limited to:

- Azure Storage (Blobs, Queues, Tables, Files)
- Azure Key Vault (although you might rather want to use the DefaultCrentialLoader for credentials)
- Azure Service Bus
- Azure Cosmos DB
- Azure Event Hubs
- Azure Monitor

See [Azure SDK for .NET packages](https://learn.microsoft.com/dotnet/azure/sdk/packages#libraries-using-azurecore)
for the list of packages.

## Related packages

- [Microsoft.Identity.Web](https://www.nuget.org/packages/Microsoft.Identity.Web/)
- [Microsoft.Identity.Web.UI](https://www.nuget.org/packages/Microsoft.Identity.Web.UI/)
- [Microsoft.Identity.Web.MicrosoftGraph](https://www.nuget.org/packages/Microsoft.Identity.Web.MicrosoftGraph/)

## Learn more

- [Microsoft Identity Web documentation](https://aka.ms/ms-identity-web)
- [Azure SDK documentation](https://docs.microsoft.com/azure/developer/azure-sdk/)
- [Microsoft identity platform documentation](https://docs.microsoft.com/azure/active-directory/develop/)
