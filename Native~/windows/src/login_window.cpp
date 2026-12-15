#include "login_window.h"

#include <utility>

namespace {
    constexpr wchar_t class_name[] = L"LiboothLoginWindow";
    constexpr wchar_t window_title[] = L"Log in to BOOTH";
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
        0,
        class_name,
        window_title,
        WS_OVERLAPPEDWINDOW,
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

    completion_ = callback;

    ShowWindow(window, SW_SHOW);

    return true;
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
        case WM_CREATE: {
            CreateWindowExW(
                0,
                L"STATIC",
                L"shhh... let's not leak our hard work",
                WS_CHILD | WS_VISIBLE | SS_CENTER | SS_CENTERIMAGE,
                0,
                0,
                480,
                720,
                window_,
                nullptr,
                nullptr,
                nullptr
            );

            return 0;
        }

        case WM_CLOSE: {
            const auto instance = reinterpret_cast<HINSTANCE>(
                GetWindowLongPtrW(window_, GWLP_HINSTANCE)
            );

            if (DestroyWindow(window_)) {
                UnregisterClassW(class_name, instance);
            }

            return 0;
        }

        case WM_NCDESTROY: {
            const HWND window = std::exchange(window_, nullptr);
            const LoginCallback callback =
                    std::exchange(completion_, nullptr);

            SetWindowLongPtrW(window, GWLP_USERDATA, 0);

            const LRESULT result =
                    DefWindowProc(window, message, w_param, l_param);

            if (callback != nullptr) {
                callback(LIBOOTH_CANCELLED, 0, nullptr, nullptr);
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
