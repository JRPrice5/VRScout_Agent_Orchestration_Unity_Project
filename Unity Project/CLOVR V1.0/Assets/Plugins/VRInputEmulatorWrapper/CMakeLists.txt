cmake_minimum_required(VERSION 3.10)
project(VRInputEmulatorWrapper)

# Set C++ standard
set(CMAKE_CXX_STANDARD 14)  # Use C++14 which is compatible with VS2015/v140
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Specify the v140 toolset (Visual Studio 2015) for compatibility with Boost 1.63.0
set(CMAKE_GENERATOR_TOOLSET "v140" CACHE STRING "Platform toolset" FORCE)

# Specify Windows SDK version if needed
set(CMAKE_VS_WINDOWS_TARGET_PLATFORM_VERSION "10.0.18362.0" CACHE STRING "Windows SDK version" FORCE)

# Set output directories for libraries and executables
set(CMAKE_ARCHIVE_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR})
set(CMAKE_LIBRARY_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR})
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR})

# Find OpenVR
find_path(OPENVR_INCLUDE_DIR
    NAMES openvr.h
    PATHS
        ${CMAKE_CURRENT_SOURCE_DIR}/../../../ThirdParty/openvr/headers
        "D:/C-Project/clovr/Unity Project/CLOVR V1.0/Assets/ThirdParty/openvr/headers"
        "C:/Program Files/OpenVR/headers"
        "C:/OpenVR/headers"
    PATH_SUFFIXES openvr
    REQUIRED
)

find_library(OPENVR_LIBRARY
    NAMES openvr_api
    PATHS
        "D:/C-Project/clovr/Unity Project/CLOVR V1.0/Assets/ThirdParty/openvr/lib/win64"
        "C:/Program Files/OpenVR/lib/win64"
        "C:/OpenVR/lib/win64"
    REQUIRED
)

# Find Boost (required by VRInputEmulator)
# Set Boost search paths to the specific installation
set(BOOST_ROOT "D:/C-Project/clovr/Unity Project/CLOVR V1.0/Assets/ThirdParty/boost_1_63_0")
set(BOOST_INCLUDEDIR "${BOOST_ROOT}")
set(BOOST_LIBRARYDIR "${BOOST_ROOT}/lib64-msvc-14.0")
set(Boost_USE_STATIC_LIBS ON)
set(Boost_USE_MULTITHREADED ON)
set(Boost_USE_STATIC_RUNTIME OFF)
set(Boost_NO_SYSTEM_PATHS ON)
set(Boost_DEBUG ON)

# Explicitly find all required Boost components
find_package(Boost 1.63.0 COMPONENTS system date_time REQUIRED)

# Manually specify Boost library paths if find_package doesn't work correctly
if(NOT Boost_FOUND OR NOT Boost_SYSTEM_FOUND OR NOT Boost_DATE_TIME_FOUND)
    message(STATUS "Manually setting Boost library paths")
    set(Boost_INCLUDE_DIRS "${BOOST_INCLUDEDIR}")
    set(Boost_LIBRARY_DIRS "${BOOST_LIBRARYDIR}")
    set(Boost_SYSTEM_LIBRARY "${BOOST_LIBRARYDIR}/libboost_system-vc140-mt-1_63.lib")
    set(Boost_DATE_TIME_LIBRARY "${BOOST_LIBRARYDIR}/libboost_date_time-vc140-mt-1_63.lib")
    set(Boost_LIBRARIES ${Boost_SYSTEM_LIBRARY} ${Boost_DATE_TIME_LIBRARY})
endif()

message(STATUS "Found Boost: ${Boost_INCLUDE_DIRS}")

# First, build the VRInputEmulator library from source
set(VRINPUTEMULATOR_SOURCE_DIR "D:/C-Project/clovr/Unity Project/CLOVR V1.0/Assets/ThirdParty/OpenVR-InputEmulator/lib_vrinputemulator")

# Build the VRInputEmulator library from source
add_library(vrinputemulator STATIC
    ${VRINPUTEMULATOR_SOURCE_DIR}/src/vrinputemulator.cpp
)

target_include_directories(vrinputemulator PUBLIC
    ${VRINPUTEMULATOR_SOURCE_DIR}/include
    ${OPENVR_INCLUDE_DIR}
    ${Boost_INCLUDE_DIRS}
)

target_link_libraries(vrinputemulator
    ${OPENVR_LIBRARY}
    ${Boost_LIBRARIES}
    "${BOOST_LIBRARYDIR}/libboost_date_time-vc140-mt-1_63.lib"
    "${BOOST_LIBRARYDIR}/libboost_system-vc140-mt-1_63.lib"
)

# Define export macro for VRInputEmulator
target_compile_definitions(vrinputemulator PRIVATE
    VRINPUTEMULATOR_EXPORTS
)

# Now define our wrapper library
add_library(VRInputEmulatorWrapper SHARED
    VRInputEmulatorWrapper.cpp
    VRInputEmulatorWrapper.h
)

# Set preprocessor definitions
target_compile_definitions(VRInputEmulatorWrapper PRIVATE 
    VRINPUTEMULATORWRAPPER_EXPORTS
)

# Include directories for wrapper
target_include_directories(VRInputEmulatorWrapper PRIVATE
    ${OPENVR_INCLUDE_DIR}
    ${VRINPUTEMULATOR_SOURCE_DIR}/include
    ${Boost_INCLUDE_DIRS}
)

# Add dependency to ensure vrinputemulator is built first
add_dependencies(VRInputEmulatorWrapper vrinputemulator)

# Link libraries
target_link_libraries(VRInputEmulatorWrapper
    ${OPENVR_LIBRARY}
    vrinputemulator
    ${Boost_LIBRARIES}
)

# Set output directory to Unity Plugins folder
set_target_properties(VRInputEmulatorWrapper PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
    LIBRARY_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
    ARCHIVE_OUTPUT_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
)

# Note: DLL copying removed as dependencies are statically linked

# Print found libraries for debugging
message(STATUS "OpenVR Include Dir: ${OPENVR_INCLUDE_DIR}")
message(STATUS "OpenVR Library: ${OPENVR_LIBRARY}")
message(STATUS "VRInputEmulator Include Dir: ${VRINPUTEMULATOR_INCLUDE_DIR}")
message(STATUS "VRInputEmulator Library: ${VRINPUTEMULATOR_LIBRARY}")
message(STATUS "Boost Include Dirs: ${Boost_INCLUDE_DIRS}")
message(STATUS "Boost Libraries: ${Boost_LIBRARIES}")
