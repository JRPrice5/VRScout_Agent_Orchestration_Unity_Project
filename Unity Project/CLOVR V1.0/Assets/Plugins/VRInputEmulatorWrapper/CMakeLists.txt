cmake_minimum_required(VERSION 3.16)
project(VRInputEmulatorWrapper)

# Set C++ standard
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Define the library
add_library(VRInputEmulatorWrapper SHARED
    VRInputEmulatorWrapper.cpp
    VRInputEmulatorWrapper.h
)

# Set preprocessor definitions
target_compile_definitions(VRInputEmulatorWrapper PRIVATE VRINPUTEMULATORWRAPPER_EXPORTS)

# Find OpenVR
find_path(OPENVR_INCLUDE_DIR
    NAMES openvr.h
    PATHS
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/openvr/headers
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../../ThirdParty/openvr/headers
        "C:/Program Files/OpenVR/headers"
        "C:/OpenVR/headers"
    PATH_SUFFIXES openvr
)

find_library(OPENVR_LIBRARY
    NAMES openvr_api
    PATHS
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/openvr/lib/win64
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../../ThirdParty/openvr/lib/win64
        "C:/Program Files/OpenVR/lib/win64"
        "C:/OpenVR/lib/win64"
)

# Find VRInputEmulator (you'll need to adjust these paths)
find_path(VRINPUTEMULATOR_INCLUDE_DIR
    NAMES vrinputemulator.h
    PATHS
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/OpenVR-InputEmulator/client_api/include
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../../ThirdParty/OpenVR-InputEmulator/client_api/include
        "C:/Program Files/OpenVR-InputEmulator/include"
        "C:/OpenVR-InputEmulator/include"
)

find_library(VRINPUTEMULATOR_LIBRARY
    NAMES vrinputemulator
    PATHS
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/OpenVR-InputEmulator/client_api/lib
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../../ThirdParty/OpenVR-InputEmulator/client_api/lib
        "C:/Program Files/OpenVR-InputEmulator/lib"
        "C:/OpenVR-InputEmulator/lib"
)

# Find Boost (required by VRInputEmulator)
find_package(Boost REQUIRED COMPONENTS system)

# Include directories
target_include_directories(VRInputEmulatorWrapper PRIVATE
    ${OPENVR_INCLUDE_DIR}
    ${VRINPUTEMULATOR_INCLUDE_DIR}
    ${Boost_INCLUDE_DIRS}
)

# Link libraries
target_link_libraries(VRInputEmulatorWrapper
    ${OPENVR_LIBRARY}
    ${VRINPUTEMULATOR_LIBRARY}
    ${Boost_LIBRARIES}
)

# Set output directory to Unity Plugins folder
set_target_properties(VRInputEmulatorWrapper PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
    LIBRARY_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
    ARCHIVE_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
)

# Copy dependencies to output directory (you may need to adjust these paths)
if(WIN32)
    # Copy OpenVR DLL
    add_custom_command(TARGET VRInputEmulatorWrapper POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
        "${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/openvr/bin/win64/openvr_api.dll"
        $<TARGET_FILE_DIR:VRInputEmulatorWrapper>
        COMMENT "Copying OpenVR DLL"
    )
    
    # Copy VRInputEmulator DLL if it exists
    if(EXISTS "${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/OpenVR-InputEmulator/bin/vrinputemulator.dll")
        add_custom_command(TARGET VRInputEmulatorWrapper POST_BUILD
            COMMAND ${CMAKE_COMMAND} -E copy_if_different
            "${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/OpenVR-InputEmulator/bin/vrinputemulator.dll"
            $<TARGET_FILE_DIR:VRInputEmulatorWrapper>
            COMMENT "Copying VRInputEmulator DLL"
        )
    endif()
endif()

# Print found libraries for debugging
message(STATUS "OpenVR Include Dir: ${OPENVR_INCLUDE_DIR}")
message(STATUS "OpenVR Library: ${OPENVR_LIBRARY}")
message(STATUS "VRInputEmulator Include Dir: ${VRINPUTEMULATOR_INCLUDE_DIR}")
message(STATUS "VRInputEmulator Library: ${VRINPUTEMULATOR_LIBRARY}")
message(STATUS "Boost Include Dirs: ${Boost_INCLUDE_DIRS}")
message(STATUS "Boost Libraries: ${Boost_LIBRARIES}")
