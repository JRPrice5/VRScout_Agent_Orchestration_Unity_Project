#pragma once

#ifdef VRINPUTEMULATORWRAPPER_EXPORTS
#define VRINPUTEMULATORWRAPPER_API __declspec(dllexport)
#else
#define VRINPUTEMULATORWRAPPER_API __declspec(dllimport)
#endif

#include <stdint.h>

// Structure for pose data that matches Unity's expectations
struct VirtualDevicePose
{
    double poseTimeOffset;
    
    // Position (x, y, z)
    double posX, posY, posZ;
    
    // Rotation quaternion (x, y, z, w)
    double rotX, rotY, rotZ, rotW;
    
    // Velocity (x, y, z)
    double velX, velY, velZ;
    
    // Angular velocity (x, y, z)
    double angVelX, angVelY, angVelZ;
    
    // Tracking state
    bool poseIsValid;
    bool deviceIsConnected;
    int trackingResult;
};

// Device types
enum VirtualDeviceType
{
    VDT_HMD = 0,
    VDT_Controller = 1,
    VDT_Tracker = 2
};

extern "C" {
    // Connection management
    VRINPUTEMULATORWRAPPER_API bool InitializeEmulator();
    VRINPUTEMULATORWRAPPER_API void ShutdownEmulator();
    VRINPUTEMULATORWRAPPER_API bool IsConnected();

    // Device management
    VRINPUTEMULATORWRAPPER_API uint32_t CreateVirtualDevice(int deviceType, const char* serial);
    VRINPUTEMULATORWRAPPER_API bool RemoveVirtualDevice(uint32_t deviceId);
    VRINPUTEMULATORWRAPPER_API bool PublishVirtualDevice(uint32_t deviceId);

    // Pose updates
    VRINPUTEMULATORWRAPPER_API bool UpdateVirtualDevicePose(uint32_t deviceId, VirtualDevicePose* pose);
    
    // Device properties
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDeviceProperty(uint32_t deviceId, int propertyId, int value);

    // Utility functions
    VRINPUTEMULATORWRAPPER_API const char* GetEmulatorLastError();
    VRINPUTEMULATORWRAPPER_API void ClearLastError();
}
