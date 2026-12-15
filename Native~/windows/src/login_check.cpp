#include "login_check.h"

#include <cwchar>

namespace {
    using Microsoft::WRL::Callback;
    using Microsoft::WRL::ComPtr;

    constexpr wchar_t library_url[] = L"https://accounts.booth.pm/library";

    HRESULT restrict_navigation(
        ICoreWebView2*, ICoreWebView2NavigationStartingEventArgs* args
    ) {
        BOOL redirected = FALSE;
        LPWSTR uri = nullptr;
        if (FAILED(args->get_IsRedirected(&redirected)) || redirected ||
            FAILED(args->get_Uri(&uri))) {
            return args->put_Cancel(TRUE);
        }
        const bool allowed = uri && std::wcscmp(uri, library_url) == 0;
        CoTaskMemFree(uri);
        return args->put_Cancel(!allowed);
    }

    bool library_loaded(ICoreWebView2* view, ICoreWebView2NavigationCompletedEventArgs* args) {
        BOOL success = FALSE;
        int status = 0;
        ComPtr<ICoreWebView2NavigationCompletedEventArgs2> response;
        LPWSTR uri = nullptr;
        if (FAILED(args->get_IsSuccess(&success)) || !success ||
            FAILED(args->QueryInterface(IID_PPV_ARGS(&response))) ||
            FAILED(response->get_HttpStatusCode(&status)) || status != 200 ||
            FAILED(view->get_Source(&uri))) {
            return false;
        }
        const bool matched = uri && std::wcscmp(uri, library_url) == 0;
        CoTaskMemFree(uri);
        return matched;
    }
}

bool LoginCheck::current(UINT_PTR id) const {
    return window_ && id == id_;
}

void LoginCheck::cancel() {
    if (window_) {
        KillTimer(window_, id_);
        window_ = nullptr;
    }
    if (controller_) {
        controller_->Close();
        controller_.Reset();
    }
}

void LoginCheck::finish(UINT_PTR id, bool authenticated) {
    if (current(id)) {
        // Close the controller outside the WebView2 event handler.
        PostMessageW(window_, completed, id, authenticated);
    }
}

void LoginCheck::start(HWND window, ICoreWebView2Environment10* environment,
                       ICoreWebView2ControllerOptions* options) {
    cancel();
    window_ = window;
    const UINT_PTR id = ++id_;
    const auto ready = Callback<ICoreWebView2CreateCoreWebView2ControllerCompletedHandler>(
        [this, id](HRESULT result, ICoreWebView2Controller* controller) -> HRESULT {
            if (!current(id)) {
                if (controller) controller->Close();
                return S_OK;
            }
            if (FAILED(result) || !controller || FAILED(navigate(id, controller))) {
                finish(id, false);
            }
            return S_OK;
        }
    );

    // Reuse the login view's InPrivate profile without exporting session data.
    if (!ready || !SetTimer(window, id, 15000, nullptr) ||
        FAILED(environment->CreateCoreWebView2ControllerWithOptions(window, options, ready.Get()))) {
        cancel();
    }
}

HRESULT LoginCheck::navigate(UINT_PTR id, ICoreWebView2Controller* controller) {
    controller_ = controller;
    ComPtr<ICoreWebView2> view;
    ComPtr<ICoreWebView2Settings> settings;
    if (FAILED(controller->put_IsVisible(FALSE)) ||
        FAILED(controller->get_CoreWebView2(&view)) ||
        FAILED(view->get_Settings(&settings)) ||
        FAILED(settings->put_IsScriptEnabled(FALSE))) {
        return E_FAIL;
    }

    const auto starting = Callback<ICoreWebView2NavigationStartingEventHandler>(restrict_navigation);
    const auto loaded = Callback<ICoreWebView2NavigationCompletedEventHandler>(
        [this, id](ICoreWebView2* sender, ICoreWebView2NavigationCompletedEventArgs* args) -> HRESULT {
            if (current(id)) finish(id, library_loaded(sender, args));
            return S_OK;
        }
    );
    EventRegistrationToken token{};
    if (!starting || !loaded ||
        FAILED(view->add_NavigationStarting(starting.Get(), &token)) ||
        FAILED(view->add_NavigationCompleted(loaded.Get(), &token))) {
        return E_FAIL;
    }
    return view->Navigate(library_url);
}
