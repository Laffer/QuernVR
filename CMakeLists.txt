cmake_minimum_required(VERSION 3.25)
project(QuernVR LANGUAGES CXX)

if(NOT MSVC OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "Quern VR requires the x64 Visual C++ toolchain.")
endif()

include(FetchContent)
set(DYNAMIC_LOADER OFF CACHE BOOL "Build the OpenXR loader as a shared library" FORCE)
set(BUILD_WITH_SYSTEM_JSONCPP OFF CACHE BOOL "Use system JsonCpp in the OpenXR loader" FORCE)
FetchContent_Declare(openxr_sdk
    URL https://codeload.github.com/KhronosGroup/OpenXR-SDK/zip/64f2b37c8c6da3d83c9b4d11865ba1fb752cb8ec
    URL_HASH SHA256=2f1b95799d0d70c8cfc7d1a477804f083b9ad90802aaf8e86abe357627bf19e5
    DOWNLOAD_EXTRACT_TIMESTAMP TRUE)
FetchContent_MakeAvailable(openxr_sdk)

add_library(QuernVRNative SHARED src/OpenXRBridge.cpp)
target_compile_features(QuernVRNative PRIVATE cxx_std_17)
target_compile_definitions(QuernVRNative PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(QuernVRNative PRIVATE /W4)
target_include_directories(QuernVRNative PRIVATE "${openxr_sdk_SOURCE_DIR}/include")
target_link_libraries(QuernVRNative PRIVATE d3d11 dxgi advapi32 ole32 shell32 OpenXR::openxr_loader)
set_target_properties(QuernVRNative PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY_RELEASE "${CMAKE_CURRENT_SOURCE_DIR}/bin")
