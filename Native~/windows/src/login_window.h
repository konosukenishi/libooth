#pragma once

#include "../../abi.h"
#include "login_check.h"

#include <windows.h>
#include <ole2.h>
#include <WebView2.h>
#include <wrl.h>

#include <cstdint>

class LoginWindow final {
public:
    LoginWindow() = default;

    LoginWindow(const LoginWindow &) = delete;

    LoginWindow &operator=(const LoginWindow &) = delete;

    bool show(LoginCallback callback);

private:
    static LRESULT CALLBACK window_proc(
        HWND window,
        UINT message,
        WPARAM w_param,
        LPARAM l_param
    );

    LRESULT handle_message(
        UINT message,
        WPARAM w_param,
        LPARAM l_param
    );

    HRESULT initialize_webview();

    HRESULT on_environment_created(
        HRESULT result,
        ICoreWebView2Environment *environment
    );

    HRESULT on_controller_created(
        HRESULT result,
        ICoreWebView2Controller *controller
    );

    HRESULT on_navigation_completed(
        ICoreWebView2* sender,
        ICoreWebView2NavigationCompletedEventArgs* args
    );

    HRESULT resize_webview();

    HRESULT fail_webview();

    HWND window_ = nullptr;
    LoginCallback completion_ = nullptr;

    Microsoft::WRL::ComPtr<ICoreWebView2Controller> controller_;
    Microsoft::WRL::ComPtr<ICoreWebView2> webview_;
    EventRegistrationToken navigation_completed_token_{};
    EventRegistrationToken navigation_starting_token_{};
    Microsoft::WRL::ComPtr<ICoreWebView2Environment10> environment_;
    Microsoft::WRL::ComPtr<ICoreWebView2ControllerOptions> options_;
    LoginCheck login_check_;
    UINT64 navigation_id_ = 0;
    bool checking_ = false;

    uint64_t generation_ = 0;
    bool com_initialized_ = false;
    int32_t close_result_ = LIBOOTH_CANCELLED;
};
