#include "../../abi.h"

#include <windows.h>
#include <bcrypt.h>
#include <wincred.h>

#include <cstring>

namespace {
    wchar_t target_name[] = L"dev.konosuke.libooth/encryption-key";

    constexpr wchar_t mutex_name[] =
        L"Local\\dev.konosuke.libooth.encryption-key";

    int32_t get_or_create_secret_key(uint8_t* buffer) {
        PCREDENTIALW credential = nullptr;

        if (CredReadW(target_name, CRED_TYPE_GENERIC, 0, &credential)) {
            if (credential->CredentialBlobSize != LIBOOTH_SECRET_KEY_SIZE) {
                CredFree(credential);
                return LIBOOTH_ERROR;
            }

            std::memcpy(buffer, credential->CredentialBlob, LIBOOTH_SECRET_KEY_SIZE);
            SecureZeroMemory(credential->CredentialBlob, LIBOOTH_SECRET_KEY_SIZE);
            CredFree(credential);

            return LIBOOTH_SUCCESS;
        }

        if (GetLastError() != ERROR_NOT_FOUND) {
            return LIBOOTH_ERROR;
        }

        if (!BCRYPT_SUCCESS(BCryptGenRandom(
            nullptr,
            buffer,
            LIBOOTH_SECRET_KEY_SIZE,
            BCRYPT_USE_SYSTEM_PREFERRED_RNG
        ))) {
            return LIBOOTH_ERROR;
        }

        CREDENTIALW new_credential{};
        new_credential.Type = CRED_TYPE_GENERIC;
        new_credential.TargetName = target_name;
        new_credential.CredentialBlobSize = LIBOOTH_SECRET_KEY_SIZE;
        new_credential.CredentialBlob = buffer;
        new_credential.Persist = CRED_PERSIST_LOCAL_MACHINE;

        if (!CredWriteW(&new_credential, 0)) {
            SecureZeroMemory(buffer, LIBOOTH_SECRET_KEY_SIZE);
            return LIBOOTH_ERROR;
        }

        return LIBOOTH_SUCCESS;
    }
}

int32_t get_secret_key(uint8_t* buffer, int32_t buffer_size) {
    if (buffer == nullptr || buffer_size < LIBOOTH_SECRET_KEY_SIZE) {
        return LIBOOTH_ERROR;
    }

    const auto mutex = CreateMutexW(nullptr, FALSE, mutex_name);

    if (mutex == nullptr) {
        return LIBOOTH_ERROR;
    }

    if (const auto wait_result = WaitForSingleObject(mutex, 5000);
        wait_result != WAIT_OBJECT_0 && wait_result != WAIT_ABANDONED) {
        CloseHandle(mutex);
        return LIBOOTH_ERROR;
    }

    const int32_t result = get_or_create_secret_key(buffer);

    ReleaseMutex(mutex);
    CloseHandle(mutex);

    return result;
}
