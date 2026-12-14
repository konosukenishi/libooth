#pragma once

#include <stdint.h>

#if defined(_WIN32) && defined(LIBOOTH_BUILDING_DLL)
#define LIBOOTH_API __declspec(dllexport)
#else
#define LIBOOTH_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

enum {
    LIBOOTH_SUCCESS = 0,
    LIBOOTH_CANCELLED = 1,
    LIBOOTH_ERROR = -1
};

enum {
    LIBOOTH_SECRET_KEY_SIZE = 32
};

/**
 * @brief Reports the login result on the main thread.
 * @param result The login result code.
 * @param count The number of cookies.
 * @param origins The cookie origin URLs.
 * @param cookies The Set-Cookie header values.
 * @note Strings use null-terminated UTF-8.
 * @note Pointers remain valid only during the callback.
 * @note Cancellation and failure return zero cookies and null arrays.
 */
typedef void (*LoginCallback)(
    int32_t result,
    int32_t count,
    const char* const* origins,
    const char* const* cookies
);

/**
 * @brief Gets or creates the persistent encryption key.
 * @param buffer The output buffer.
 * @param buffer_size The buffer capacity in bytes.
 * @return LIBOOTH_SUCCESS on success or LIBOOTH_ERROR on failure.
 * @note The buffer must not be null.
 * @note The buffer capacity must be at least LIBOOTH_SECRET_KEY_SIZE.
 */
LIBOOTH_API int32_t get_secret_key(
    uint8_t* buffer,
    int32_t buffer_size
);

/**
 * @brief Opens the login window asynchronously.
 * @param callback The callback that receives the login result.
 * @return LIBOOTH_SUCCESS if accepted or LIBOOTH_ERROR if rejected.
 * @note This function must be called from the main thread.
 * @note The callback must not be null and must remain valid until completion.
 * @note An accepted operation invokes the callback exactly once.
 * @note A rejected operation does not invoke the callback.
 */
LIBOOTH_API int32_t open_login_window(LoginCallback callback);

#ifdef __cplusplus
}
#endif
