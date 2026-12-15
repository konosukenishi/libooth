#pragma once

#include "../../abi.h"

#include <windows.h>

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

    HWND window_ = nullptr;
    LoginCallback completion_ = nullptr;
};
