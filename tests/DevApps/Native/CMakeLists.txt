cmake_minimum_required(VERSION 3.20)
project(IdWebNativeConsole LANGUAGES CXX)

set(IDWEB_NATIVE_DIR "" CACHE PATH "Directory containing the published Native AOT library and Windows import library")
if(NOT IS_DIRECTORY "${IDWEB_NATIVE_DIR}")
    message(FATAL_ERROR "Publish IdWeb first and set IDWEB_NATIVE_DIR to its publish directory.")
endif()

add_library(IdWebNative SHARED IMPORTED)
if(WIN32)
    foreach(extension dll lib)
        if(NOT EXISTS "${IDWEB_NATIVE_DIR}/Microsoft.Identity.Web.NativeAOT.${extension}")
            message(FATAL_ERROR "Missing published Microsoft.Identity.Web.NativeAOT.${extension}")
        endif()
    endforeach()
    set_target_properties(IdWebNative PROPERTIES
        IMPORTED_LOCATION "${IDWEB_NATIVE_DIR}/Microsoft.Identity.Web.NativeAOT.dll"
        IMPORTED_IMPLIB "${IDWEB_NATIVE_DIR}/Microsoft.Identity.Web.NativeAOT.lib")
else()
    find_file(IDWEB_SHARED_LIBRARY
        NAMES Microsoft.Identity.Web.NativeAOT.so libMicrosoft.Identity.Web.NativeAOT.so
        PATHS "${IDWEB_NATIVE_DIR}" NO_DEFAULT_PATH REQUIRED)
    set_target_properties(IdWebNative PROPERTIES IMPORTED_LOCATION "${IDWEB_SHARED_LIBRARY}")
endif()

add_executable(IdWebNativeConsole main.cpp)
target_compile_features(IdWebNativeConsole PRIVATE cxx_std_17)
target_include_directories(IdWebNativeConsole PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}/../../../src/Microsoft.Identity.Web.NativeAOT/include")
if(WIN32)
    target_link_libraries(IdWebNativeConsole PRIVATE IdWebNative crypt32)
else()
    # Native AOT libraries lack a SONAME and may lack the lib prefix; link by exact filename.
    target_link_directories(IdWebNativeConsole PRIVATE "$<TARGET_FILE_DIR:IdWebNative>")
    target_link_libraries(IdWebNativeConsole PRIVATE "-l:$<TARGET_FILE_NAME:IdWebNative>")
    set_property(TARGET IdWebNativeConsole APPEND PROPERTY LINK_DEPENDS "$<TARGET_FILE:IdWebNative>")
endif()

configure_file(appsettings.json appsettings.json COPYONLY)
file(GENERATE
    OUTPUT "$<TARGET_FILE_DIR:IdWebNativeConsole>/appsettings.json"
    INPUT "${CMAKE_CURRENT_BINARY_DIR}/appsettings.json")

if(MSVC)
    target_compile_options(IdWebNativeConsole PRIVATE /W4 /WX)
else()
    target_compile_options(IdWebNativeConsole PRIVATE -Wall -Wextra -Werror)
endif()

if(WIN32)
    add_custom_command(TARGET IdWebNativeConsole POST_BUILD
        COMMAND "${CMAKE_COMMAND}" -E copy_if_different
            "$<TARGET_FILE:IdWebNative>" "$<TARGET_FILE_DIR:IdWebNativeConsole>")
else()
    set_target_properties(IdWebNativeConsole PROPERTIES BUILD_RPATH "$<TARGET_FILE_DIR:IdWebNative>")
endif()
