cmake_minimum_required(VERSION 3.10)
project(ImeTs LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# The sources contain UTF-8 Chinese comments: MSVC parses them as GBK(936) by default, which breaks preprocessing, so /utf-8 is required
if(MSVC)
    add_compile_options(/utf-8)
endif()

if(NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "TSF 文本服务必须是 64 位，与 ImeApp 一致")
endif()

# Statically link the C++/gcc runtime when building with MinGW so MyIMETs.dll is self-contained
# (the host process does not need to supply libstdc++-6.dll / libgcc_s_seh-1.dll, avoiding DLL load failures)
if(MINGW)
    set(CMAKE_SHARED_LINKER_FLAGS "${CMAKE_SHARED_LINKER_FLAGS} -static-libgcc -static-libstdc++")
endif()

add_library(ImeTs SHARED
    Server.cpp
    TextService.cpp
    InputSession.cpp
    Composer.cpp
    TfEditSession.cpp
    CandidateModel.cpp
    BuiltinProvider.cpp
    DisplayAttrs.cpp
    CandidateView.cpp
    PipeClient.cpp
)

target_compile_definitions(ImeTs PRIVATE UNICODE _UNICODE)
target_link_libraries(ImeTs PRIVATE ole32 uuid)

# Export the COM entry points via the .def at link time (MSVC does not export symbols by default; regsvr32 needs them)
target_sources(ImeTs PRIVATE ImeTs.def)

# Output MyIMETs.dll (no lib prefix).
# Note: use MyIMETs rather than ImeTs — ImeTs.dll may be loaded and locked by a host process (e.g. Doubao),
# and the linker cannot overwrite it; compiling and registering under a new name bypasses the file lock.
set_target_properties(ImeTs PROPERTIES
    PREFIX ""
    OUTPUT_NAME "MyIMETs"
)

# Put the artifact in build/ImeTs.dll (consistent with ImeHook)
set_target_properties(ImeTs PROPERTIES
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../build"
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../../build"
)

# ---------- unit tests ----------
enable_testing()
add_executable(ImeTsTests InputSessionTest.cpp InputSession.cpp)
target_compile_definitions(ImeTsTests PRIVATE UNICODE _UNICODE)
target_link_libraries(ImeTsTests PRIVATE ole32 uuid)
add_test(NAME ImeTsTests COMMAND ImeTsTests)

add_executable(ComposerTests ComposerTest.cpp Composer.cpp)
target_compile_definitions(ComposerTests PRIVATE UNICODE _UNICODE)
target_link_libraries(ComposerTests PRIVATE ole32 uuid)
add_test(NAME ComposerTests COMMAND ComposerTests)

add_executable(CandidateTests CandidateTest.cpp CandidateModel.cpp BuiltinProvider.cpp)
target_compile_definitions(CandidateTests PRIVATE UNICODE _UNICODE)
target_link_libraries(CandidateTests PRIVATE ole32 uuid)
add_test(NAME CandidateTests COMMAND CandidateTests)

add_executable(Phase5Tests Phase5Test.cpp DisplayAttrs.cpp CandidateView.cpp CandidateModel.cpp)
target_compile_definitions(Phase5Tests PRIVATE UNICODE _UNICODE)
target_link_libraries(Phase5Tests PRIVATE ole32 uuid)
add_test(NAME Phase5Tests COMMAND Phase5Tests)

add_executable(PipeTests PipeTest.cpp PipeClient.cpp BuiltinProvider.cpp)
target_compile_definitions(PipeTests PRIVATE UNICODE _UNICODE)
target_link_libraries(PipeTests PRIVATE ole32 uuid)
add_test(NAME PipeTests COMMAND PipeTests)

# pipe fault-tolerance tests: four engine failure classes — not started / zombie unresponsive / mid-session crash / cooldown retry —
# verifying the TSF host side never blocks, never crashes, and fails fast (hard requirement of the isolation model).
add_executable(PipeFaultTests PipeFaultTest.cpp PipeClient.cpp BuiltinProvider.cpp)
target_compile_definitions(PipeFaultTests PRIVATE UNICODE _UNICODE)
target_link_libraries(PipeFaultTests PRIVATE ole32 uuid)
add_test(NAME PipeFaultTests COMMAND PipeFaultTests)

# TSF host offline test: mocks ITfThreadMgr / ITfKeystrokeMgr (standard 4-arg) / ITfContext, etc.,
# running a full activate->keypress->compose->commit/cancel->deactivate loop to verify multiple-inheritance QI pointer adjustment and the key pipeline.
# Note: does not register with the system, does not enter any system process; purely local verification.
add_executable(TsfHostTests TsfHostTest.cpp TextService.cpp InputSession.cpp Composer.cpp
    TfEditSession.cpp CandidateModel.cpp BuiltinProvider.cpp DisplayAttrs.cpp
    CandidateView.cpp PipeClient.cpp Server.cpp)
target_compile_definitions(TsfHostTests PRIVATE UNICODE _UNICODE)
target_link_libraries(TsfHostTests PRIVATE ole32 uuid shlwapi)
add_test(NAME TsfHostTests COMMAND TsfHostTests)

# candidate-window drive-chain mock verification: compose->Show->commit/cancel->Hide full sequence (offline, no system registration)
add_executable(CandidateWindowTests CandidateWindowTest.cpp TextService.cpp InputSession.cpp
    Composer.cpp TfEditSession.cpp CandidateModel.cpp BuiltinProvider.cpp DisplayAttrs.cpp
    CandidateView.cpp PipeClient.cpp)
target_compile_definitions(CandidateWindowTests PRIVATE UNICODE _UNICODE)
target_link_libraries(CandidateWindowTests PRIVATE ole32 uuid shlwapi)
add_test(NAME CandidateWindowTests COMMAND CandidateWindowTests)