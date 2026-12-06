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

static_assert(sizeof(IdWebDownstreamApiOptionsOverrides::forceRefresh) == 4);
static_assert(sizeof(void*) != 8 || sizeof(IdWebDownstreamApiOptionsOverrides) == 168);

namespace
{
    using Header = IdWebDownstreamAuthorizationHeaderResult;
    using Response = IdWebDownstreamApiResult;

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
    };

    std::string readFile(const std::string& path, bool trimNewline = false)
    {
        std::ifstream file(path, std::ios::binary);
        if (!file)
        {
            throw std::runtime_error("Cannot read an input file.");
        }

        std::string value(std::istreambuf_iterator<char>(file), {});
        if (trimNewline)
        {
            while (!value.empty() && (value.back() == '\r' || value.back() == '\n'))
            {
                value.pop_back();
            }
        }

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
            if (++i == argc)
            {
                throw std::runtime_error("Missing option value.");
            }

            if (option == "--config") { configurationPath = argv[i]; }
            else if (option == "--user-token-file") { inputs.userToken = readFile(argv[i], true); }
            else if (option == "--certificate-file") { inputs.certificate = readFile(argv[i], true); }
            else if (option == "--client-id") { inputs.clientId = argv[i]; }
            else if (option == "--assertion-file") { inputs.clientAssertion = readFile(argv[i], true); }
            else if (option == "--client-claims-file") { inputs.clientClaims = readFile(argv[i]); }
            else if (option == "--tenant") { inputs.tenant = argv[i]; }
            else if (option == "--scope") { inputs.scope = argv[i]; }
            else { throw std::runtime_error("Unknown option."); }
        }

        if (inputs.certificate.empty() != inputs.clientId.empty())
        {
            throw std::runtime_error("Supply both --certificate-file and --client-id for the runtime certificate scenario.");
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

    bool showHeader(const Header* result)
    {
        std::cout << "  Status: " << result->httpResponseStatusCode << "\n  Correlation: "
            << (result->correlationId ? result->correlationId : "(none)") << '\n';
        if (result->httpResponseStatusCode != 200)
        {
            std::cout << "  Acquisition failed; provider diagnostics are not printed.\n";
            return false;
        }

        // Apply result->authorizationHeader to a host-owned HTTP request before its owner is destroyed.
        std::cout << "  Authorization header acquired (not printed).\n";
        return true;
    }

    bool showResponse(const Response* result)
    {
        std::cout << "  Status: " << result->httpResponseStatusCode << "\n  Correlation: "
            << (result->correlationId ? result->correlationId : "(none)") << '\n';
        // Response bodies, error details and WWW-Authenticate can contain sensitive data.
        if (result->httpResponseStatusCode < 200 || result->httpResponseStatusCode >= 300)
        {
            std::cout << "  Downstream call failed; response and provider diagnostics are not printed.\n";
            return false;
        }

        std::cout << "  Downstream response received (not printed).\n";
        return true;
    }

    bool scenario1()
    {
        std::cout << "\nScenario 1: configured certificate, app-only header\n";
        IdWebDownstreamAuthorizationHeaderInput input{};
        IdWeb::ResultPtr<Header> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return showHeader(result.get());
    }

    bool scenario2()
    {
        std::cout << "\nScenario 2: asynchronous app-only header\n";
        IdWebDownstreamAuthorizationHeaderInput input{};
        Completion<Header> completion;
        IdWebGetAuthorizationHeaderUnauthenticatedAsync(&input, "App", complete<Header>, &completion);
        IdWeb::ResultPtr<Header> result(completion.wait());
        return showHeader(result.get());
    }

    bool scenario3(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 3: user OBO header\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token-file with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        IdWeb::ResultPtr<Header> result(IdWebGetAuthorizationHeader(&user, &input, "Obo"));
        return showHeader(result.get());
    }

    bool scenario4(const Inputs& inputs)
    {
        std::cout << "\nScenario 4: certificate-generated custom assertion claims\n";
        if (inputs.clientClaims.empty())
        {
            std::cout << "  Skipped: supply --client-claims-file.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        input.overrides.clientAssertionClaims = inputs.clientClaims.c_str();
        input.overrides.forceRefresh = 1;
        IdWeb::ResultPtr<Header> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return showHeader(result.get());
    }

    bool scenario5(const Inputs& inputs)
    {
        std::cout << "\nScenario 5: request-local client certificate, tenant and resource\n";
        if (inputs.certificate.empty())
        {
            std::cout << "  Skipped: supply --client-id and --certificate-file.\n";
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
        IdWeb::ResultPtr<Header> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return showHeader(result.get());
    }

    bool scenario6(const Inputs& inputs)
    {
        std::cout << "\nScenario 6: host-signed application assertion\n";
        if (inputs.clientAssertion.empty())
        {
            std::cout << "  Skipped: supply --assertion-file matching the configured client ID.\n";
            return true;
        }

        IdWebDownstreamAuthorizationHeaderInput input{};
        input.overrides.signedClientAssertion = inputs.clientAssertion.c_str();
        input.overrides.forceRefresh = 1;
        IdWeb::ResultPtr<Header> result(IdWebGetAuthorizationHeaderUnauthenticated(&input, "App"));
        return showHeader(result.get());
    }

    bool scenario7()
    {
        std::cout << "\nScenario 7: app-only downstream API call\n";
        IdWebDownstreamApiInput input{};
        IdWeb::ResultPtr<Response> result(IdWebCallDownstreamApiUnauthenticated(&input, "App"));
        return showResponse(result.get());
    }

    bool scenario8()
    {
        std::cout << "\nScenario 8: asynchronous app-only downstream API call\n";
        IdWebDownstreamApiInput input{};
        Completion<Response> completion;
        IdWebCallDownstreamApiUnauthenticatedAsync(&input, "App", complete<Response>, &completion);
        IdWeb::ResultPtr<Response> result(completion.wait());
        return showResponse(result.get());
    }

    bool scenario9(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 9: user OBO downstream API call\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token-file with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamApiInput input{};
        IdWeb::ResultPtr<Response> result(IdWebCallDownstreamApi(&user, &input, "Obo"));
        return showResponse(result.get());
    }

    bool scenario10(const Inputs& inputs, const IdWebValidationResult& user)
    {
        std::cout << "\nScenario 10: asynchronous user OBO downstream API call\n";
        if (inputs.userToken.empty())
        {
            std::cout << "  Skipped: supply --user-token-file with a host-authenticated JWT.\n";
            return true;
        }

        IdWebDownstreamApiInput input{};
        Completion<Response> completion;
        IdWebCallDownstreamApiAsync(&user, &input, "Obo", complete<Response>, &completion);
        IdWeb::ResultPtr<Response> result(completion.wait());
        return showResponse(result.get());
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
        return succeeded ? 0 : 1;
    }
    catch (const std::exception& error)
    {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
