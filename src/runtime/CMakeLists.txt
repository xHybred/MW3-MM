cmake_minimum_required(VERSION 3.20)
project(MW3ModRuntime C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(mw3mod SHARED
    src/dllmain.cpp
    src/adszoom.cpp
    src/blur.cpp
    src/coop.cpp
    src/crosshair.cpp
    src/overlay.cpp
    src/sway.cpp
    src/viewmodel.cpp
    src/weapon.cpp
    src/spread.cpp
    src/dvar.cpp
    src/flinch.cpp
    src/log.cpp
    src/netdiag.cpp
    src/settings.cpp
    src/proxy.cpp
    third_party/minhook/src/buffer.c
    third_party/minhook/src/hook.c
    third_party/minhook/src/trampoline.c
    third_party/minhook/src/hde/hde32.c
    third_party/minhook/src/hde/hde64.c
)

target_include_directories(mw3mod PRIVATE third_party/minhook/include)

target_compile_definitions(mw3mod PRIVATE
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    UNICODE
    _UNICODE
)

set_target_properties(mw3mod PROPERTIES OUTPUT_NAME "MW3Mod")

target_link_libraries(mw3mod PRIVATE kernel32 user32 ws2_32)

if(MSVC)
    target_compile_options(mw3mod PRIVATE /W4 /permissive- /EHsc)
    # The DLL ships without symbols, so a map file is the only way to turn a
    # crash address from a dump into a function name.
    target_link_options(mw3mod PRIVATE "/MAP:${CMAKE_BINARY_DIR}/MW3Mod.map")
endif()
