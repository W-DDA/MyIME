cmake_minimum_required(VERSION 3.20)
project(ImeHook C)

add_library(ImeHook SHARED hook.c)
target_compile_definitions(ImeHook PRIVATE IMEHOOK_EXPORTS)

# Key: strip MinGW's default "lib" prefix so the output is ImeHook.dll
set_target_properties(ImeHook PROPERTIES PREFIX "")

# Output into a shared directory so the C# side can find it
set_target_properties(ImeHook PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../build"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../build"
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../build"
)