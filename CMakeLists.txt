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

add_executable(InputLeapUI WIN32 src/ui/main.cpp src/ui/app.rc)
target_compile_features(InputLeapUI PRIVATE cxx_std_17)
target_compile_options(InputLeapUI PRIVATE /utf-8)
target_compile_definitions(InputLeapUI PRIVATE IL_CORE_INTERNALS)
target_include_directories(InputLeapUI PRIVATE "${core_ui_source}/src/ui")
target_link_libraries(InputLeapUI PRIVATE iwmeiui::iwmeiui dwmapi shell32 ole32 comdlg32 advapi32)

add_custom_command(TARGET InputLeapUI POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different ${CMAKE_CURRENT_SOURCE_DIR}/src/ui/InputLeap.ico $<TARGET_FILE_DIR:InputLeapUI>/InputLeap.ico)
add_custom_command(TARGET InputLeapUI POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different ${CMAKE_CURRENT_SOURCE_DIR}/src/ui/InputLeapIcon.png $<TARGET_FILE_DIR:InputLeapUI>/InputLeapIcon.png)

# 与代理同目录部署虚拟文件剪贴板宿主。
add_executable(InputLeapFileHost WIN32 src/clipboard-filehost/main.cpp)
target_compile_features(InputLeapFileHost PRIVATE cxx_std_17)
target_compile_options(InputLeapFileHost PRIVATE /utf-8)
target_compile_definitions(InputLeapFileHost PRIVATE UNICODE _UNICODE NOMINMAX)
target_link_libraries(InputLeapFileHost PRIVATE ole32 shell32 shlwapi uuid)
add_dependencies(InputLeapUI InputLeapFileHost)

# 仅供隔离会话下的跨进程剪贴板测试使用。
add_executable(InputLeapClipboardProbe EXCLUDE_FROM_ALL src/clipboard-filehost/probe.cpp)
target_compile_features(InputLeapClipboardProbe PRIVATE cxx_std_17)
target_compile_options(InputLeapClipboardProbe PRIVATE /utf-8)
target_compile_definitions(InputLeapClipboardProbe PRIVATE UNICODE _UNICODE)
target_link_libraries(InputLeapClipboardProbe PRIVATE ole32 uuid)
add_dependencies(InputLeapClipboardProbe InputLeapFileHost)
