cmake_minimum_required(VERSION 3.25)
project(InputLeapWin32 LANGUAGES CXX RC)

if(NOT WIN32 OR NOT MSVC)
    message(FATAL_ERROR "InputLeapWin32 requires Windows and MSVC.")
endif()

if(NOT DEFINED CMAKE_MSVC_RUNTIME_LIBRARY)
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

add_subdirectory(third_party/iwmeiUI iwmeiui)
get_target_property(core_ui_source core-ui SOURCE_DIR)

add_executable(InputLeapUI WIN32 ui/main.cpp ui/app.rc)
target_compile_features(InputLeapUI PRIVATE cxx_std_17)
target_compile_options(InputLeapUI PRIVATE /utf-8)
target_compile_definitions(InputLeapUI PRIVATE IL_CORE_INTERNALS)
target_include_directories(InputLeapUI PRIVATE "${core_ui_source}/src/ui")
target_link_libraries(InputLeapUI PRIVATE iwmeiui::iwmeiui dwmapi shell32 ole32 comdlg32 advapi32)

add_custom_command(TARGET InputLeapUI POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different ${CMAKE_CURRENT_SOURCE_DIR}/ui/InputLeap.ico $<TARGET_FILE_DIR:InputLeapUI>/InputLeap.ico)
add_custom_command(TARGET InputLeapUI POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different ${CMAKE_CURRENT_SOURCE_DIR}/ui/InputLeapIcon.png $<TARGET_FILE_DIR:InputLeapUI>/InputLeapIcon.png)
