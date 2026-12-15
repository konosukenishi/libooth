#include "login_window.h"
#include "../../abi.h"

namespace {
    LoginWindow login_window;
}

int32_t open_login_window(LoginCallback callback) {
    if (!login_window.show(callback)) {
        return LIBOOTH_ERROR;
    }

    return LIBOOTH_SUCCESS;
}
