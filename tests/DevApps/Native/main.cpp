// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#include "IdWeb.h"

#include <condition_variable>
#include <fstream>
#include <iostream>
#include <iterator>
#include <mutex>
#include <stdexcept>
#include <string>
#include <string_view>

#ifdef _WIN32
#include <windows.h>
#include <wincrypt.h>
#include <memory>
#endif

namespace
{

    struct Inputs
    {
        std::string configuration;
        std::string userToken;
        std::string certificate;
        std::string clientId;
        std::string clientAssertion;
        std::string clientClaims;
        std::string tenant;
        std::string scope;
        bool mtlsPop{};
    };

    std::string readFile(const std::string& path)
    {
        std::ifstream file(path, std::ios::binary);
        if (!file)
        {
            throw std::runtime_error("Cannot read an input file.");
        }

        std::string value(std::istreambuf_iterator<char>(file), {});
        return value;
    }

    Inputs readInputs(int argc, char** argv)
    {
        Inputs inputs;
        std::string configurationPath = "appsettings.json";
        int firstOption = 1;
        if (argc > 1 && argv[1][0] != '-')
        {
            configurationPath = argv[1];
            firstOption = 2;
        }

        for (int i = firstOption; i < argc; ++i)
        {
            std::string option = argv[i];
            if (option == "--mtls-pop")
            {
                inputs.mtlsPop = true;
                continue;
            }

            if (++i == argc)
            {
                throw std::runtime_error("Missing option value.");
            }

            if (option == "--config") { configurationPath = argv[i]; }
            else if (option == "--user-token") { inputs.userToken = argv[i]; }
            else if (option == "--certificate") { inputs.certificate = argv[i]; }
            else if (option == "--client-id") { inputs.clientId = argv[i]; }
            else if (option == "--assertion") { inputs.clientAssertion = argv[i]; }
            else if (option == "--client-claims") { inputs.clientClaims = argv[i]; }
            else if (option == "--tenant") { inputs.tenant = argv[i]; }
            else if (option == "--scope") { inputs.scope = argv[i]; }
            else { throw std::runtime_error("Unknown option."); }
        }

        if (inputs.certificate.empty() != inputs.clientId.empty())
        {
            throw std::runtime_error("Supply both --client-id and --certificate for the runtime certificate scenario.");
        }

        inputs.configuration = readFile(configurationPath);
        return inputs;
    }

    template<typename T> struct Completion
    {
        std::mutex mutex;
        std::condition_variable ready;
        T* result{};

        const T* wait()
        {
            std::unique_lock<std::mutex> lock(mutex);
            ready.wait(lock, [this] { return result != nullptr; });
            return result;
        }
    };

    template<typename T> void complete(T* result, void* context) noexcept
    {
        auto& state = *static_cast<Completion<T>*>(context);
        std::lock_guard<std::mutex> lock(state.mutex);
        state.result = result;
        state.ready.notify_one();
    }

    bool printAuthorizationHeader(const IdWebDownstreamAuthorizationHeaderResult* result)
    {
        std::cout << "  Status: " << result->httpResponseStatusCode << "\n  Correlation: "
            << (result->correlationId ? result->correlationId : "(none)") << '\n';
        if (result->httpResponseStatusCode != 200)
        {
            std::cout << "  Acquisition failed";
            std::cout << ", error description: " << (result->errorDescription ? result->errorDescription : "(none)");
            std::cout << ", metadata: " << (result->metadata ? result->metadata : "(none)");
            std::cout << '\n';
            return false;
        }

        const std::string_view header = result->authorizationHeader ? result->authorizationHeader : "";
        std::cout << "  Authorization header: " << header.substr(0, 15) << "..\n";
        return true;
    }

    bool printDownstreamApiResponse(const IdWebDownstreamApiResult* result)
    {
        std::cout << "  Status: " << result->httpResponseStatusCode << "\n  Correlation: "
            << (result->correlationId ? result->correlationId : "(none)") << '\n';
        // Response bodies, error details and WWW-Authenticate can contain sensitive data.
        if (result->httpResponseStatusCode < 200 || result->httpResponseStatusCode >= 300)
        {
            std::cout << "  Downstream call failed.\n";
            std::cout << ", error description: " << (result->errorDescription ? result->errorDescription : "(none)");
            std::cout << ", wwwAuthenticate: " << (result->wwwAuthenticate ? result->wwwAuthenticate : "(none)");
            std::cout << '\n';
            return false;
        }

        const std::string_view downstreamApiResponse = result->downstreamApiResult ? result->downstreamApiResult : "";
        std::cout << "  Downstream response: " << downstreamApiResponse.substr(0, 50) << "..\n";
        return true;
    }

    bool scenario1()
    {
        std::cout << "\nScenario 1: configured certificate, app-only header\n";
        IdWebDownstreamAuthorizationHeaderInput input{};
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return printAuthorizationHeader(result.get());
    }

    bool scenario2()
    {
        std::cout << "\nScenario 2: asynchronous app-only header\n";
        IdWebDownstreamAuthorizationHeaderInput input{};
        Completion<IdWebDownstreamAuthorizationHeaderResult> completion;
        IdWebGetAuthorizationHeaderUnauthenticatedAsync(&input, "App", complete<IdWebDownstreamAuthorizationHeaderResult>, &completion);
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(completion.wait());
        return printAuthorizationHeader(result.get());
    }

    bool scenario3(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 3: user OBO header\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeader(&user, &input, "Obo"));
        return printAuthorizationHeader(result.get());
    }

    bool scenario4(const Inputs& inputs)
    {
        std::cout << "\nScenario 4: certificate-generated custom assertion claims\n";
        if (inputs.clientClaims.empty())
        {
            std::cout << "  Skipped: supply --client-claims.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        input.overrides.clientAssertionClaims = inputs.clientClaims.c_str();
        input.overrides.forceRefresh = 1;
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return printAuthorizationHeader(result.get());
    }

    bool scenario5(const Inputs& inputs)
    {
        std::cout << "\nScenario 5: request-local client certificate, tenant and resource\n";
        if (inputs.certificate.empty())
        {
            std::cout << "  Skipped: supply --client-id and --certificate.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        input.overrides.managedIdentityClientId = inputs.clientId.c_str();
        input.overrides.managedIdentityBase64encodedCertificate = inputs.certificate.c_str();
        input.overrides.tenant = inputs.tenant.empty() ? nullptr : inputs.tenant.c_str();
        const char* scopes[] = { inputs.scope.c_str() };
        if (!inputs.scope.empty())
        {
            input.overrides.scopes = scopes;
            input.overrides.scopesCount = 1;
        }
        input.overrides.forceRefresh = 1;
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return printAuthorizationHeader(result.get());
    }

    bool scenario6(const Inputs& inputs)
    {
        std::cout << "\nScenario 6: host-signed application assertion\n";
        if (inputs.clientAssertion.empty())
        {
            std::cout << "  Skipped: supply --assertion matching the configured client ID.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        input.overrides.signedClientAssertion = inputs.clientAssertion.c_str();
        input.overrides.forceRefresh = 1;
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return printAuthorizationHeader(result.get());
    }

    bool scenario7()
    {
        std::cout << "\nScenario 7: app-only downstream API call\n";
        IdWebDownstreamApiInput input{};
        IdWeb::ResultPtr<IdWebDownstreamApiResult> result(IdWebCallDownstreamApiUnauthenticated(&input, "App"));
        return printDownstreamApiResponse(result.get());
    }

    bool scenario8()
    {
        std::cout << "\nScenario 8: asynchronous app-only downstream API call\n";
        IdWebDownstreamApiInput input{};
        Completion<IdWebDownstreamApiResult> completion;
        IdWebCallDownstreamApiUnauthenticatedAsync(&input, "App", complete<IdWebDownstreamApiResult>, &completion);
        IdWeb::ResultPtr<IdWebDownstreamApiResult> result(completion.wait());
        return printDownstreamApiResponse(result.get());
    }

    bool scenario9(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 9: user OBO downstream API call\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamApiInput input{};
        IdWeb::ResultPtr<IdWebDownstreamApiResult> result(IdWebCallDownstreamApi(&user, &input, "Obo"));
        return printDownstreamApiResponse(result.get());
    }

    bool scenario10(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 10: asynchronous user OBO downstream API call\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamApiInput input{};
        Completion<IdWebDownstreamApiResult> completion;
        IdWebCallDownstreamApiAsync(&user, &input, "Obo", complete<IdWebDownstreamApiResult>, &completion);
        IdWeb::ResultPtr<IdWebDownstreamApiResult> result(completion.wait());
        return printDownstreamApiResponse(result.get());
    }

    bool scenario11()
    {
        std::cout << "\nScenario 11: mTLS PoP application header and binding certificate\n";
        IdWebDownstreamAuthorizationHeaderInput input{};
        IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "MtlsPop"));
#ifdef _WIN32
        std::unique_ptr<const CERT_CONTEXT, decltype(&CertFreeCertificateContext)> certificate(
            static_cast<PCCERT_CONTEXT>(result->bindingCertificate), CertFreeCertificateContext);
        if (!printAuthorizationHeader(result.get()))
        {
            return false;
        }

        std::cout << "  Binding certificate returned: " << (certificate ? "yes" : "no") << '\n';
        return certificate != nullptr;
#else
        std::cout << "  Use the downstream API for SDK-owned certificate/TLS on this platform.\n";
        return printAuthorizationHeader(result.get());
#endif
    }

    bool scenario12()
    {
        std::cout << "\nScenario 12: mTLS PoP downstream API call\n";
        IdWebDownstreamApiInput input{};
        IdWeb::ResultPtr<IdWebDownstreamApiResult> result(IdWebCallDownstreamApiUnauthenticated(&input, "MtlsPop"));
        return printDownstreamApiResponse(result.get());
    }
}

int main(int argc, char** argv)
{
    try
    {
        Inputs inputs = readInputs(argc, argv);
        IdWeb::ResultPtr<IdWebControlResult> configured(IdWebConfigure(inputs.configuration.c_str(), nullptr));
        if (configured->errorCode != 0)
        {
            throw std::runtime_error("Configuration failed.");
        }

        IdWebValidationResult user{};
        user.httpResponseStatusCode = 200;
        user.subjectToken = inputs.userToken.empty() ? nullptr : inputs.userToken.c_str();
        bool succeeded = scenario1();
        succeeded = scenario2() && succeeded;
        succeeded = scenario3(inputs, user) && succeeded;
        succeeded = scenario4(inputs) && succeeded;
        succeeded = scenario5(inputs) && succeeded;
        succeeded = scenario6(inputs) && succeeded;
        succeeded = scenario7() && succeeded;
        succeeded = scenario8() && succeeded;
        succeeded = scenario9(inputs, user) && succeeded;
        succeeded = scenario10(inputs, user) && succeeded;

        if (inputs.mtlsPop)
        {
            succeeded = scenario11() && succeeded;
            succeeded = scenario12() && succeeded;
        }

        return succeeded ? 0 : 1;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
