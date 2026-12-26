cmake_minimum_required(VERSION 4.2)
project(LiboothNative LANGUAGES CXX)

include(FetchContent)

set(WEBVIEW2_VERSION "1.0.3537.50")

FetchContent_Declare(
        webview2
        URL "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/${WEBVIEW2_VERSION}/microsoft.web.webview2.${WEBVIEW2_VERSION}.nupkg"
        URL_HASH
        SHA256=5ea526bbd728adda0da4d31219267e96460494a427e4894c4e09d9f320f4b9aa
        DOWNLOAD_NAME webview2.zip
)

FetchContent_MakeAvailable(webview2)

foreach(document IN ITEMS LICENSE.txt NOTICE.txt)
    configure_file(
            "${webview2_SOURCE_DIR}/${document}"
            "${CMAKE_CURRENT_SOURCE_DIR}/../../Plugins/Windows/WebView2-${document}"
            COPYONLY
    )
endforeach()

add_library(WebView2::Loader STATIC IMPORTED)

set_target_properties(WebView2::Loader PROPERTIES
        IMPORTED_LOCATION "${webview2_SOURCE_DIR}/build/native/x64/WebView2LoaderStatic.lib"
        INTERFACE_INCLUDE_DIRECTORIES "${webview2_SOURCE_DIR}/build/native/include"
        INTERFACE_LINK_LIBRARIES "shlwapi;version"
)

add_library(LiboothNative SHARED
        src/login_window_api.cpp
        src/login_window.cpp
        src/login_check.cpp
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
        ole32
        shell32
        WebView2::Loader
)
