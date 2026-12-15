cmake_minimum_required(VERSION 4.2)
project(LiboothNative LANGUAGES CXX)

add_library(LiboothNative SHARED
        src/login_window_api.cpp
        src/login_window.cpp
        src/secret_key_api.cpp
)

target_compile_features(LiboothNative PRIVATE cxx_std_17)

target_compile_definitions(LiboothNative PRIVATE
        LIBOOTH_BUILDING_DLL
        UNICODE
        _UNICODE
        WIN32_LEAN_AND_MEAN
        NOMINMAX
)

target_link_libraries(LiboothNative PRIVATE
        bcrypt
        advapi32
        user32
)
