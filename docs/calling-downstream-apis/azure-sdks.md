# Calling Azure SDKs with MicrosoftIdentityTokenCredential

This guide explains how to use `MicrosoftIdentityTokenCredential` from Microsoft.Identity.Web.Azure to authenticate Azure SDK clients (Storage, KeyVault, ServiceBus, etc.) with Microsoft Identity.

## Overview

The `MicrosoftIdentityTokenCredential` class implements Azure SDK's `TokenCredential` interface, enabling seamless integration between Microsoft.Identity.Web and Azure SDK clients. This allows you to use the same authentication configuration and token caching infrastructure across your entire application.

### Benefits

- **Unified Authentication**: Use the same auth configuration for web apps, APIs, and Azure services
- **Token Caching**: Automatic token caching and refresh
- **Delegated & App Permissions**: Support for both user and application tokens
- **Agent Identities**: Compatible with agent identities feature
- **Managed Identity**: Seamless integration with Azure Managed Identity

## Installation

Install the Azure integration package:

```bash
dotnet add package Microsoft.Identity.Web.Azure
```

Then install the Azure SDK client packages you need:

```bash
# Examples
dotnet add package Azure.Storage.Blobs
dotnet add package Azure.Security.KeyVault.Secrets
dotnet add package Azure.Messaging.ServiceBus
dotnet add package Azure.Data.Tables
```

## ASP.NET Core Setup

### 1. Configure Services

Add Azure token credential support:

```csharp
using Microsoft.Identity.Web;

var builder = WebApplication.CreateBuilder(args);

// Add authentication
builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"))
    .EnableTokenAcquisitionToCallDownstreamApi()
    .AddInMemoryTokenCaches();

// Add Azure token credential support
builder.Services.AddMicrosoftIdentityAzureTokenCredential();

builder.Services.AddControllersWithViews();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
```

### 2. Configure appsettings.json

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "your-tenant-id",
    "ClientId": "your-client-id",
    "ClientCredentials": [
      {
        "SourceType": "SignedAssertionFromManagedIdentity"
      }
    ]
  }
}
```

## Using MicrosoftIdentityTokenCredential

### Credential ownership and configuration

`AddMicrosoftIdentityAzureTokenCredential()` registers a transient credential, so each
dependency-injection resolution receives its own mutable options. Existing code that configures
`credential.Options` continues to work, but explicitly sharing that mutable credential also shares
its identity selection. Do not change those options after passing the credential to a client.
When logging is configured, the credential logs a warning (event ID 700,
`AzureCredentialTokenModeChanged`) the first time `Options.RequestAppToken` differs from the value
used by an earlier token acquisition on the same instance. The warning cannot detect a change made
before the credential's first acquisition, so treat it as a diagnostic, not as protection.

Prefer `WithOptions(...)` when constructing an Azure SDK client. It returns a `TokenCredential`
with a snapshot of the acquisition configuration, including its user/app mode, authentication
scheme, managed identity, and option dictionaries. Later changes to the supplied options or the
original credential do not reconfigure existing clients. Values stored inside `ExtraParameters`
must themselves be immutable. Values that token acquisition writes back to its options, such as an
automatically generated long-running web API session key, are not retained or exposed by a
configured credential. Supply a stable `LongRunningWebApiSessionKey`, or call the token-acquisition
API directly when you need that value.

Create separate configured credentials for delegated, app-only, and agent identities:

```csharp
using Microsoft.Identity.Abstractions;

var userCredential = credential.WithOptions(
    new AuthorizationHeaderProviderOptions { RequestAppToken = false });
var appCredential = credential.WithOptions(
    new AuthorizationHeaderProviderOptions { RequestAppToken = true });
```

Changing the DI lifetime does not make an explicitly shared mutable credential safe.
Use the configured credentials above when clients with different identities coexist.

### Inject and Use with Azure SDK Clients

This code sample shows how to use MicrosoftIdentityTokenCredential with the Blob Storage. The same principle applies to all Azure SDKs

```csharp
using Azure.Storage.Blobs;
using Azure.Core;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[Authorize]
public class StorageController : Controller
{
    private readonly TokenCredential _credential;
    private readonly IConfiguration _configuration;
    
    public StorageController(
        MicrosoftIdentityTokenCredential credential,
        IConfiguration configuration)
    {
        _credential = credential.WithOptions(new AuthorizationHeaderProviderOptions());
        _configuration = configuration;
    }
    
    public async Task<IActionResult> ListBlobs()
    {
        // Create Azure SDK client with credential
        var blobClient = new BlobServiceClient(
            new Uri($"https://{_configuration["StorageAccountName"]}.blob.core.windows.net"),
            _credential);
        
        var container = blobClient.GetBlobContainerClient("mycontainer");
        var blobs = new List<string>();
        
        await foreach (var blob in container.GetBlobsAsync())
        {
            blobs.Add(blob.Name);
        }
        
        return View(blobs);
    }
}
```

## Delegated Permissions (User Tokens)

Call Azure services on behalf of signed-in user.

### Azure Storage Example

```csharp
using Azure.Storage.Blobs;
using Azure.Core;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

[Authorize]
public class FileController : Controller
{
    private readonly TokenCredential _credential;
    
    public FileController(MicrosoftIdentityTokenCredential credential)
    {
        _credential = credential.WithOptions(
            new AuthorizationHeaderProviderOptions { RequestAppToken = false });
    }
    
    public async Task<IActionResult> UploadFile(IFormFile file)
    {
        // This configured credential always requests delegated tokens.
        var blobClient = new BlobServiceClient(
            new Uri("https://myaccount.blob.core.windows.net"),
            _credential);
        
        var container = blobClient.GetBlobContainerClient("uploads");
        await container.CreateIfNotExistsAsync();
        
        var blob = container.GetBlobClient(file.FileName);
        await blob.UploadAsync(file.OpenReadStream(), overwrite: true);
        
        return Ok($"File {file.FileName} uploaded");
    }
}
```


## Application Permissions (App-Only Tokens)

Call Azure services with application permissions (no user context).

### Configuration

```csharp
using Azure.Core;
using Microsoft.Identity.Abstractions;

public class AzureService
{
    private readonly TokenCredential _credential;
    
    public AzureService(MicrosoftIdentityTokenCredential credential)
    {
        _credential = credential.WithOptions(
            new AuthorizationHeaderProviderOptions { RequestAppToken = true });
    }
    
    public async Task<List<string>> ListBlobsAsync()
    {
        var blobClient = new BlobServiceClient(
            new Uri("https://myaccount.blob.core.windows.net"),
            _credential);
        
        var container = blobClient.GetBlobContainerClient("data");
        var blobs = new List<string>();
        
        await foreach (var blob in container.GetBlobsAsync())
        {
            blobs.Add(blob.Name);
        }
        
        return blobs;
    }
}
```

### Daemon Application Example

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;
using Azure.Storage.Blobs;

class Program
{
    static async Task Main(string[] args)
    {
        // Build service provider
        var tokenAcquirerFactory = TokenAcquirerFactory.GetDefaultInstance();
        tokenAcquirerFactory.Services.AddMicrosoftIdentityAzureTokenCredential();
        var sp = tokenAcquirerFactory.Build();
        
        // Get credential
        var credential = sp.GetRequiredService<MicrosoftIdentityTokenCredential>()
            .WithOptions(new AuthorizationHeaderProviderOptions { RequestAppToken = true });
        
        // Use with Azure SDK
        var blobClient = new BlobServiceClient(
            new Uri("https://myaccount.blob.core.windows.net"),
            credential);
        
        var container = blobClient.GetBlobContainerClient("data");
        
        await foreach (var blob in container.GetBlobsAsync())
        {
            Console.WriteLine($"Blob: {blob.Name}");
        }
    }
}
```

## Using with Agent Identities

Configure agent identity options before creating a client-owned credential:

```csharp
using Microsoft.Identity.Web;
using Microsoft.Identity.Abstractions;

public class AgentService
{
    private readonly MicrosoftIdentityTokenCredential _credential;
    
    public AgentService(MicrosoftIdentityTokenCredential credential)
    {
        _credential = credential;
    }
    
    public async Task<List<string>> ListBlobsForAgentAsync(string agentIdentity)
    {
        var options = new AuthorizationHeaderProviderOptions { RequestAppToken = true };
        options.WithAgentIdentity(agentIdentity);
        var agentCredential = _credential.WithOptions(options);
        
        var blobClient = new BlobServiceClient(
            new Uri("https://myaccount.blob.core.windows.net"),
            agentCredential);
        
        var container = blobClient.GetBlobContainerClient("agent-data");
        var blobs = new List<string>();
        
        await foreach (var blob in container.GetBlobsAsync())
        {
            blobs.Add(blob.Name);
        }
        
        return blobs;
    }
    
    public async Task<string> GetSecretForAgentUserAsync(string agentIdentity, Guid userOid, string secretName)
    {
        var options = new AuthorizationHeaderProviderOptions();
        options.WithAgentUserIdentity(agentIdentity, userOid);
        var agentCredential = _credential.WithOptions(options);
        
        var secretClient = new SecretClient(
            new Uri("https://myvault.vault.azure.net"),
            agentCredential);
        
        var secret = await secretClient.GetSecretAsync(secretName);
        return secret.Value.Value;
    }
}
```

See [Agent Identities documentation](./AgentIdentities-Readme.md) for more details.

## FIC+Managed Identity Integration

`MicrosoftIdentityTokenCredential` works seamlessly with FIC+Azure Managed Identity:

### Configuration for Managed Identity

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "your-tenant-id",
    "ClientId": "your-client-id",
    "ClientCredentials": [
      {
        "SourceType": "SignedAssertionFromManagedIdentity"
      }
    ]
  }
}
```

### Using System-Assigned Managed Identity

```csharp
using Azure.Core;
using Microsoft.Identity.Abstractions;

// Uses the managed identity credential configuration above.

public class StorageService
{
    private readonly TokenCredential _credential;
    
    public StorageService(MicrosoftIdentityTokenCredential credential)
    {
        _credential = credential.WithOptions(
            new AuthorizationHeaderProviderOptions { RequestAppToken = true });
    }
    
    public async Task<List<string>> ListContainersAsync()
    {
        // Uses managed identity when running in Azure
        var blobClient = new BlobServiceClient(
            new Uri("https://myaccount.blob.core.windows.net"),
            _credential);
        
        var containers = new List<string>();
        await foreach (var container in blobClient.GetBlobContainersAsync())
        {
            containers.Add(container.Name);
        }
        
        return containers;
    }
}
```

### Using User-Assigned Managed Identity

```json
{
  "AzureAd": {
    "ClientCredentials": [
      {
        "SourceType": "SignedAssertionFromManagedIdentity",
        "ManagedIdentityClientId": "user-assigned-identity-client-id"
      }
    ]
  }
}
```

## OWIN Implementation

For ASP.NET applications using OWIN:

```csharp
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.OWIN;
using Owin;

public class Startup
{
    public void Configuration(IAppBuilder app)
    {
     app.SetDefaultSignInAsAuthenticationType(CookieAuthenticationDefaults.AuthenticationType);
     app.UseCookieAuthentication(new CookieAuthenticationOptions());

     OwinTokenAcquirerFactory factory = TokenAcquirerFactory.GetDefaultInstance<OwinTokenAcquirerFactory>();

     app.AddMicrosoftIdentityWebApp(factory);
     factory.Services
        .AddMicrosoftIdentityAzureTokenCredential();
      factory.Build();
    }
}
```

## Best Practices

### 1. Reuse Azure SDK Clients

Reuse Azure SDK clients within the lifetime of their token-acquisition dependencies and identity.
The transient credential registration does not make scoped dependencies safe for singleton clients.
A credential, including one returned by `WithOptions(...)`, keeps its scoped token-acquisition
dependencies. Do not resolve it from the root service provider, and do not capture it in singleton
clients registered with `AddAzureClients(...)` or another singleton factory.
Use `WithOptions(...)` before client construction to keep each client's acquisition configuration isolated.

### 2. Use Managed Identity in Production

```csharp
// ✅ Good: Certificateless auth with managed identity
{
  "ClientCredentials": [
    {
      "SourceType": "SignedAssertionFromManagedIdentity"
    }
  ]
}
```

### 3. Handle Azure SDK Exceptions

```csharp
using Azure;

try
{
    var blob = await blobClient.DownloadAsync();
}
catch (RequestFailedException ex) when (ex.Status == 404)
{
    // Blob not found
}
catch (RequestFailedException ex) when (ex.Status == 403)
{
    // Insufficient permissions
}
catch (RequestFailedException ex)
{
    _logger.LogError(ex, "Azure SDK call failed with status {Status}", ex.Status);
}
```

### 5. Use Configuration for URIs

```csharp
// ❌ Bad: Hardcoded URIs
var blobClient = new BlobServiceClient(new Uri("https://myaccount.blob.core.windows.net"), credential);

// ✅ Good: Configuration-driven
var storageUri = _configuration["Azure:Storage:Uri"];
var blobClient = new BlobServiceClient(new Uri(storageUri), credential);
```

## Troubleshooting

### Error: "ManagedIdentityCredential authentication failed"

**Cause**: Managed identity not enabled or misconfigured.

**Solution**:
- Enable managed identity on Azure resource (App Service, VM, etc.)
- For user-assigned identity, specify `ManagedIdentityClientId`
- Verify identity has required role assignments

### Error: "This request is not authorized to perform this operation"

**Cause**: Missing Azure RBAC role assignment.

**Solution**:
- Assign appropriate role to managed identity or user
- Example: "Storage Blob Data Contributor" for blob operations
- Wait up to 5 minutes for role assignments to propagate

### Token Acquisition Fails Locally

**Cause**: Managed identity only works in Azure.

**Solution**: Use different credential source locally:

```json
{
  "ClientCredentials": [
    {
      "SourceType": "ClientSecret",
      "ClientSecret": "secret-for-local-dev"
    }
  ]
}
```

### Scope Errors with Azure Resources

**Cause**: Incorrect scope format.

**Solution**: Use Azure resource-specific scopes:
- Storage: `https://storage.azure.com/user_impersonation` or `.default`
- KeyVault: `https://vault.azure.net/user_impersonation` or `.default`
- Service Bus: `https://servicebus.azure.net/user_impersonation` or `.default`

## Related Documentation

- [Azure SDK for .NET Documentation](https://learn.microsoft.com/dotnet/azure/sdk/overview)
- [Managed Identity Documentation](https://learn.microsoft.com/azure/active-directory/managed-identities-azure-resources/overview)
- [Credentials Configuration](../authentication/credentials/credentials-README.md)
- [Agent Identities](./AgentIdentities-Readme.md)
- [Calling Downstream APIs Overview](calling-downstream-apis-README.md)

---

**Next Steps**: Learn about [calling custom APIs](custom-apis.md) with IDownstreamApi and IAuthorizationHeaderProvider.
