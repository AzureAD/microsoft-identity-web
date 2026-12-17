// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Diagnostics;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Identity.Web;

namespace CredentialsAcquirer;

internal static class UserTokenAcquisition
{
    internal static async Task<string> AcquireAsync(string instance, string tenantId,
        string frontendClientId, string apiScope, string redirectUri, X509Certificate2 certificate)
    {
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out Uri? callback) || !callback.IsLoopback
            || callback.Scheme is not ("http" or "https") || callback.AbsolutePath == "/"
            || callback.Query.Length != 0 || callback.Fragment.Length != 0)
        {
            throw new ArgumentException("The callback must be an absolute loopback HTTP(S) URL with a callback path.");
        }
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(callback.GetLeftPart(UriPartial.Authority));
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
            .AddMicrosoftIdentityWebApp(options =>
            {
                options.Instance = instance;
                options.TenantId = tenantId;
                options.ClientId = frontendClientId;
                options.ClientCredentials = [CertificateDescription.FromCertificate(certificate)];
                options.CallbackPath = callback.AbsolutePath;
                options.ResponseMode = "query";
                options.SaveTokens = false;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Events.OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    try
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await context.Response.WriteAsync("Authentication failed. You may close this window.");
                    }
                    finally
                    {
                        completion.TrySetException(new AuthenticationException("Authentication failed.", context.Failure));
                    }
                };
            }, cookies => cookies.Cookie.Name = "CredentialsAcquirer")
            .EnableTokenAcquisitionToCallDownstreamApi([apiScope])
            .AddInMemoryTokenCaches();
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception exception)
            {
                try
                {
                    if (!context.Response.HasStarted)
                    {
                        context.Response.StatusCode = StatusCodes.Status502BadGateway;
                        await context.Response.WriteAsync("Authentication failed. You may close this window.");
                    }
                }
                finally
                {
                    completion.TrySetException(new AuthenticationException("Authentication failed.", exception));
                }
            }
        });
        app.UseAuthentication();
        app.MapGet("/", async (HttpContext context, ITokenAcquisition acquisition) =>
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                await context.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme,
                    new AuthenticationProperties { RedirectUri = "/" });
                return;
            }
            string token = await acquisition.GetAccessTokenForUserAsync([apiScope], user: context.User);
            await context.Response.WriteAsync("Authentication completed. You may close this window.");
            completion.TrySetResult(token);
        });
        ConsoleCancelEventHandler cancel = (_, args) =>
        {
            args.Cancel = true;
            completion.TrySetCanceled();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            await app.StartAsync();
            string url = callback.GetLeftPart(UriPartial.Authority) + "/";
            await Console.Error.WriteLineAsync($"Opening {url} for interactive sign-in.");
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return await completion.Task.WaitAsync(TimeSpan.FromMinutes(5));
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            await app.StopAsync();
        }
    }
}
