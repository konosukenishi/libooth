#include "login_window.h"

#include <shlobj.h>

#include <string>
#include <utility>

namespace {
    using Microsoft::WRL::Callback;
    using Microsoft::WRL::ComPtr;

    constexpr wchar_t class_name[] = L"LiboothLoginWindow";
    constexpr wchar_t window_title[] = L"Log in to BOOTH";
    constexpr wchar_t login_url[] = L"https://booth.pm/users/sign_in";

    constexpr UINT webview_error_message = WM_APP + 1;
    constexpr UINT navigation_changed = WM_APP + 3;
}

bool LoginWindow::show(LoginCallback callback) {
    if (window_ != nullptr || callback == nullptr) {
        return false;
    }

    HMODULE instance = nullptr;

    if (!GetModuleHandleExW(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
        GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        class_name,
        &instance
    )) {
        return false;
    }

    WNDCLASSW window_class{};
    window_class.lpfnWndProc = window_proc;
    window_class.hInstance = instance;
    window_class.lpszClassName = class_name;
    window_class.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    window_class.hbrBackground = GetSysColorBrush(COLOR_WINDOW);

    if (!RegisterClassW(&window_class) &&
        GetLastError() != ERROR_CLASS_ALREADY_EXISTS) {
        return false;
    }

    HWND window = CreateWindowExW(
        WS_EX_DLGMODALFRAME,
        class_name,
        window_title,
        WS_CAPTION | WS_SYSMENU | WS_THICKFRAME,
        CW_USEDEFAULT,
        CW_USEDEFAULT,
        480,
        720,
        nullptr,
        nullptr,
        instance,
        this
    );

    if (window == nullptr) {
        UnregisterClassW(class_name, instance);
        return false;
    }

    const HRESULT com_result = CoInitializeEx(
        nullptr,
        COINIT_APARTMENTTHREADED
    );

    if (FAILED(com_result)) {
        DestroyWindow(window);
        UnregisterClassW(class_name, instance);
        return false;
    }

    com_initialized_ = true;
    close_result_ = LIBOOTH_CANCELLED;
    ++generation_;

    const HRESULT result = initialize_webview();

    if (FAILED(result)) {
        DestroyWindow(window);
        UnregisterClassW(class_name, instance);
        return false;
    }

    completion_ = callback;

    ShowWindow(window, SW_SHOW);

    return true;
}

HRESULT LoginWindow::initialize_webview() {
    PWSTR local_app_data = nullptr;

    const HRESULT result = SHGetKnownFolderPath(
        FOLDERID_LocalAppData,
        KF_FLAG_DEFAULT,
        nullptr,
        &local_app_data
    );

    if (FAILED(result)) {
        return result;
    }

    const std::wstring data_directory = std::wstring(local_app_data) + L"\\Libooth\\WebView2";

    CoTaskMemFree(local_app_data);

    const uint64_t generation = generation_;

    const auto handler = Callback<ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler>(
        [this, generation](HRESULT status, ICoreWebView2Environment* environment) -> HRESULT {
            if (generation != generation_) {
                return S_OK;
            }

            return on_environment_created(status, environment);
        }
    );

    return CreateCoreWebView2EnvironmentWithOptions(
        nullptr, data_directory.c_str(), nullptr, handler.Get()
    );
}

HRESULT LoginWindow::on_environment_created(
    HRESULT result,
    ICoreWebView2Environment* environment
) {
    if (FAILED(result) || !environment) {
        return fail_webview();
    }

    ComPtr<ICoreWebView2Environment10> environment10;
    ComPtr<ICoreWebView2ControllerOptions> options;
    if (FAILED(environment->QueryInterface(IID_PPV_ARGS(&environment10))) ||
        FAILED(environment10->CreateCoreWebView2ControllerOptions(&options)) ||
        FAILED(options->put_IsInPrivateModeEnabled(TRUE))) {
        return fail_webview();
    }

    const uint64_t generation = generation_;
    const auto handler = Callback<ICoreWebView2CreateCoreWebView2ControllerCompletedHandler>(
        [this, generation](HRESULT status, ICoreWebView2Controller* controller) -> HRESULT {
            // The window may have been closed and reopened during initialization.
            if (generation != generation_) {
                if (controller) {
                    controller->Close();
                }
                return S_OK;
            }

            return on_controller_created(status, controller);
        }
    );

    environment_ = environment10;
    options_ = options;
    const HRESULT status = environment10->CreateCoreWebView2ControllerWithOptions(
        window_, options.Get(), handler.Get()
    );
    return FAILED(status) ? fail_webview() : S_OK;
}

HRESULT LoginWindow::on_controller_created(
    HRESULT result,
    ICoreWebView2Controller* controller
) {
    if (FAILED(result) || !controller) {
        return fail_webview();
    }

    controller_ = controller;
    if (FAILED(controller_->get_CoreWebView2(&webview_)) ||
        FAILED(resize_webview()) ||
        FAILED(controller_->put_IsVisible(TRUE))) {
        return fail_webview();
    }

    const auto starting = Callback<ICoreWebView2NavigationStartingEventHandler>(
        [this](ICoreWebView2* sender, ICoreWebView2NavigationStartingEventArgs* args) -> HRESULT {
            if (sender == webview_.Get()) {
                checking_ = false;
                args->get_NavigationId(&navigation_id_);
                PostMessageW(window_, navigation_changed, generation_, 0);
            }
            return S_OK;
        }
    );
    if (!starting || FAILED(webview_->add_NavigationStarting(
        starting.Get(), &navigation_starting_token_
    ))) {
        return fail_webview();
    }

    const auto handler = Callback<ICoreWebView2NavigationCompletedEventHandler>(
        this, &LoginWindow::on_navigation_completed
    );
    if (!handler || FAILED(webview_->add_NavigationCompleted(
        handler.Get(), &navigation_completed_token_
    ))) {
        return fail_webview();
    }

    return FAILED(webview_->Navigate(login_url)) ? fail_webview() : S_OK;
}

HRESULT LoginWindow::on_navigation_completed(
    ICoreWebView2* sender,
    ICoreWebView2NavigationCompletedEventArgs* args
) {
    if (sender != webview_.Get()) {
        return S_OK;
    }

    BOOL success = FALSE;
    const HRESULT result = args->get_IsSuccess(&success);
    if (FAILED(result)) {
        return result;
    }

    UINT64 id = 0;
    if (success && SUCCEEDED(args->get_NavigationId(&id)) && id == navigation_id_) {
        PostMessageW(window_, navigation_changed, generation_, id);
    }
    return S_OK;
}

HRESULT LoginWindow::resize_webview() {
    if (!controller_) {
        return S_OK;
    }

    RECT bounds{};
    if (!GetClientRect(window_, &bounds)) {
        return HRESULT_FROM_WIN32(GetLastError());
    }

    return controller_->put_Bounds(bounds);
}

HRESULT LoginWindow::fail_webview() {
    // Defer teardown until the WebView2 callback has returned.
    if (!PostMessageW(window_, webview_error_message, generation_, 0)) {
        return HRESULT_FROM_WIN32(GetLastError());
    }
    return S_OK;
}

LRESULT CALLBACK LoginWindow::window_proc(
    HWND window,
    UINT message,
    WPARAM w_param,
    LPARAM l_param
) {
    LoginWindow *self = nullptr;

    if (message == WM_NCCREATE) {
        const auto *create =
                reinterpret_cast<const CREATESTRUCTW *>(l_param);

        self = static_cast<LoginWindow *>(create->lpCreateParams);

        if (self == nullptr) {
            return FALSE;
        }

        SetLastError(ERROR_SUCCESS);

        if (SetWindowLongPtrW(
                window,
                GWLP_USERDATA,
                reinterpret_cast<LONG_PTR>(self)
            ) == 0 && GetLastError() != ERROR_SUCCESS) {
            return FALSE;
        }

        self->window_ = window;
    } else {
        self = reinterpret_cast<LoginWindow *>(
            GetWindowLongPtrW(window, GWLP_USERDATA)
        );
    }

    if (self != nullptr) {
        return self->handle_message(message, w_param, l_param);
    }

    return DefWindowProcW(window, message, w_param, l_param);
}

LRESULT LoginWindow::handle_message(
    UINT message,
    WPARAM w_param,
    LPARAM l_param
) {
    switch (message) {
        case WM_SIZE:
            if (FAILED(resize_webview())) {
                fail_webview();
            }
            return 0;

        case WM_MOVE:
            if (controller_) {
                controller_->NotifyParentWindowPositionChanged();
            }
            return 0;

        case navigation_changed:
            if (w_param != generation_) return 0;
            if (!l_param) {
                login_check_.cancel();
                SetWindowTextW(window_, window_title);
            } else if (static_cast<UINT64>(l_param) == navigation_id_) {
                checking_ = true;
                login_check_.start(window_, environment_.Get(), options_.Get());
            }
            return 0;

        case WM_TIMER:
            if (login_check_.current(w_param)) {
                login_check_.cancel();
                checking_ = false;
            }
            return 0;

        case LoginCheck::completed:
            if (checking_ && login_check_.current(w_param)) {
                login_check_.cancel();
                checking_ = false;
                if (l_param) {
                    SetWindowTextW(window_, L"Logged in to BOOTH");
                    OutputDebugStringW(L"[Libooth] BOOTH login detected.\n");
                }
            }
            return 0;

        case webview_error_message:
            if (w_param != generation_) {
                return 0;
            }
            close_result_ = LIBOOTH_ERROR;
            [[fallthrough]];
        case WM_CLOSE: {
            const auto instance = reinterpret_cast<HINSTANCE>(
                GetWindowLongPtrW(window_, GWLP_HINSTANCE)
            );

            if (DestroyWindow(window_)) {
                UnregisterClassW(class_name, instance);
            }

            return 0;
        }

        case WM_DESTROY:
            ++generation_;
            checking_ = false;
            login_check_.cancel();
            options_.Reset();
            environment_.Reset();
            if (webview_) {
                webview_->remove_NavigationStarting(navigation_starting_token_);
                navigation_starting_token_ = {};
                webview_->remove_NavigationCompleted(navigation_completed_token_);
                navigation_completed_token_ = {};
            }
            if (controller_) {
                controller_->Close();
            }
            webview_.Reset();
            controller_.Reset();
            if (com_initialized_) {
                com_initialized_ = false;
                CoUninitialize();
            }
            return 0;

        case WM_NCDESTROY: {
            const HWND window = std::exchange(window_, nullptr);
            const LoginCallback callback =
                    std::exchange(completion_, nullptr);

            SetWindowLongPtrW(window, GWLP_USERDATA, 0);

            const LRESULT result =
                    DefWindowProcW(window, message, w_param, l_param);

            if (callback != nullptr) {
                callback(close_result_, 0, nullptr, nullptr);
            }

            return result;
        }

        default:
            return DefWindowProcW(
                window_,
                message,
                w_param,
                l_param
            );
    }
}
