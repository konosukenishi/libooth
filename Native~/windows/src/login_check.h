#pragma once

#include <windows.h>
#include <ole2.h>
#include <WebView2.h>
#include <wrl.h>

// Owned by the DLL-lifetime LoginWindow. All calls run on the UI thread.
class LoginCheck final {
public:
    static constexpr UINT completed = WM_APP + 2;

    void start(HWND window, ICoreWebView2Environment10* environment,
               ICoreWebView2ControllerOptions* options);
    void cancel();
    bool current(UINT_PTR id) const;

private:
    HRESULT navigate(UINT_PTR id, ICoreWebView2Controller* controller);
    void finish(UINT_PTR id, bool authenticated);

    HWND window_ = nullptr;
    UINT_PTR id_ = 0;
    Microsoft::WRL::ComPtr<ICoreWebView2Controller> controller_;
};
