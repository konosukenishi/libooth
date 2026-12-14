cmake_minimum_required(VERSION 4.2)
project(LiboothNative LANGUAGES CXX)

add_library(LiboothNative SHARED
        src/libooth_native.cpp
)

target_compile_features(LiboothNative PRIVATE cxx_std_17)
target_compile_definitions(LiboothNative PRIVATE
        LIBOOTH_BUILDING_DLL
)
