#pragma once

#ifdef VRINPUTEMULATORWRAPPER_EXPORTS
#define VRINPUTEMULATORWRAPPER_API __declspec(dllexport)
#else
#define VRINPUTEMULATORWRAPPER_API __declspec(dllimport)
#endif

#include <stdint.h>
#include <stdbool.h>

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

// Structure for virtual device info
struct VirtualDeviceInfo
{
    uint32_t virtualDeviceId;
    uint32_t openvrDeviceId;
    int deviceType;
    char deviceSerial[128]; // Buffer for the device serial string
};

// Structure for controller state that matches Valve.VR.VRControllerState_t
struct VirtualControllerState
{
    uint32_t unPacketNum;
    uint64_t ulButtonPressed;
    uint64_t ulButtonTouched;
    // VRControllerAxis_t rAxis[5] - we'll use a flat array for simplicity
    float rAxis[10]; // 5 axes with x,y values each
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
    
    // Compositor frame handling
    VRINPUTEMULATORWRAPPER_API bool InitializeCompositorListener(uint32_t deviceId);
    VRINPUTEMULATORWRAPPER_API bool ShutdownCompositorListener(uint32_t deviceId);
    VRINPUTEMULATORWRAPPER_API bool IsCompositorListenerActive(uint32_t deviceId);
    VRINPUTEMULATORWRAPPER_API uint32_t GetLastFrameCount(uint32_t deviceId);

    // Device management
    VRINPUTEMULATORWRAPPER_API uint32_t CreateVirtualDevice(int deviceType, const char* serial);
    VRINPUTEMULATORWRAPPER_API bool RemoveVirtualDevice(uint32_t deviceId);
    VRINPUTEMULATORWRAPPER_API bool PublishVirtualDevice(uint32_t deviceId);

    // Pose updates
    VRINPUTEMULATORWRAPPER_API bool UpdateVirtualDevicePose(uint32_t deviceId, VirtualDevicePose* pose);
    
    // Device properties
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDeviceProperty(uint32_t deviceId, int propertyId, int32_t value);
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDevicePropertyUint64(uint32_t deviceId, int propertyId, uint64_t value);
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDevicePropertyFloat(uint32_t deviceId, int propertyId, float value);
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDevicePropertyBool(uint32_t deviceId, int propertyId, bool value);
    VRINPUTEMULATORWRAPPER_API bool SetVirtualDevicePropertyString(uint32_t deviceId, int propertyId, const char* value);

    // Device information functions
    VRINPUTEMULATORWRAPPER_API uint32_t GetVirtualDeviceCount();
    VRINPUTEMULATORWRAPPER_API bool GetVirtualDeviceInfo(uint32_t deviceId, VirtualDeviceInfo* info);
    VRINPUTEMULATORWRAPPER_API bool GetVirtualDevicePose(uint32_t deviceId, VirtualDevicePose* pose);
    VRINPUTEMULATORWRAPPER_API bool GetVirtualControllerState(uint32_t deviceId, VirtualControllerState* state);

    // Utility functions
    VRINPUTEMULATORWRAPPER_API const char* GetEmulatorLastError();
    VRINPUTEMULATORWRAPPER_API void ClearLastError();
}
