cmake_minimum_required(VERSION 3.21)

project(inputleap_wire_oracle LANGUAGES CXX)

enable_testing()

set(INPUTLEAP_SOURCE_DIR
    "${CMAKE_CURRENT_LIST_DIR}/../../refrences/input-leap"
    CACHE PATH "Path to the fixed InputLeap reference checkout")
set(INPUTLEAP_BUILD_DIR
    "/tmp/inputleap-baseline.3UF3xq"
    CACHE PATH "Path to the matching InputLeap build tree")

set(SYNLIB "${INPUTLEAP_BUILD_DIR}/src/lib/inputleap/libsynlib.a")
if(NOT EXISTS "${SYNLIB}")
    message(FATAL_ERROR "Build the fixed InputLeap reference first: ${SYNLIB} is missing")
endif()

add_executable(inputleap-wire-oracle main.cpp)
target_compile_features(inputleap-wire-oracle PRIVATE cxx_std_17)
target_compile_definitions(inputleap-wire-oracle PRIVATE
    INPUTLEAP_USE_GULRAK_FILESYSTEM=0
    SYSAPI_UNIX=1
    WINAPI_CARBON=1
    _THREAD_SAFE
)
target_include_directories(inputleap-wire-oracle PRIVATE
    "${INPUTLEAP_SOURCE_DIR}/src/lib"
    "${INPUTLEAP_BUILD_DIR}/src/lib"
    "${INPUTLEAP_SOURCE_DIR}/ext/gulrak-filesystem/include"
)

target_link_libraries(inputleap-wire-oracle PRIVATE
    "${INPUTLEAP_BUILD_DIR}/src/lib/server/libserver.a"
    "${SYNLIB}"
    "${INPUTLEAP_BUILD_DIR}/src/lib/net/libnet.a"
    "${INPUTLEAP_BUILD_DIR}/src/lib/io/libio.a"
    "${INPUTLEAP_BUILD_DIR}/src/lib/base/libbase.a"
    "${INPUTLEAP_BUILD_DIR}/src/lib/common/libcommon.a"
    "${INPUTLEAP_BUILD_DIR}/src/lib/mt/libmt.a"
    "${INPUTLEAP_BUILD_DIR}/src/lib/arch/libarch.a"
    "-framework Foundation"
)

add_test(NAME inputleap-wire-oracle COMMAND inputleap-wire-oracle)
