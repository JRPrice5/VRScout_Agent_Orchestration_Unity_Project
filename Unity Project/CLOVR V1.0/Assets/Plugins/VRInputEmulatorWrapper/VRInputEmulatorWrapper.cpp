#include "VRInputEmulatorWrapper.h"
#include <string>
#include <memory>
#include <mutex>

// Include the OpenVR-InputEmulator headers
// Note: You'll need to add the path to the OpenVR-InputEmulator headers in your project
#include "vrinputemulator.h"
#include <openvr.h>

// Global state
static std::unique_ptr<vrinputemulator::VRInputEmulator> g_emulator = nullptr;
static std::mutex g_emulatorMutex;
static std::string g_lastError;

// Helper function to set last error
void SetLastError(const std::string& error)
{
    g_lastError = error;
}

// Helper function to convert VirtualDevicePose to vr::DriverPose_t
vr::DriverPose_t ConvertToDriverPose(const VirtualDevicePose* pose)
{
    vr::DriverPose_t driverPose = {};
    
    // Set pose time offset
    driverPose.poseTimeOffset = pose->poseTimeOffset;
    
    // Set position
    driverPose.vecPosition[0] = pose->posX;
    driverPose.vecPosition[1] = pose->posY;
    driverPose.vecPosition[2] = pose->posZ;
    
    // Set rotation quaternion
    driverPose.qRotation.x = pose->rotX;
    driverPose.qRotation.y = pose->rotY;
    driverPose.qRotation.z = pose->rotZ;
    driverPose.qRotation.w = pose->rotW;
    
    // Set velocity
    driverPose.vecVelocity[0] = pose->velX;
    driverPose.vecVelocity[1] = pose->velY;
    driverPose.vecVelocity[2] = pose->velZ;
    
    // Set angular velocity
    driverPose.vecAngularVelocity[0] = pose->angVelX;
    driverPose.vecAngularVelocity[1] = pose->angVelY;
    driverPose.vecAngularVelocity[2] = pose->angVelZ;
    
    // Set tracking state
    driverPose.poseIsValid = pose->poseIsValid;
    driverPose.deviceIsConnected = pose->deviceIsConnected;
    driverPose.result = static_cast<vr::ETrackingResult>(pose->trackingResult);
    
    // Set default values for other fields
    driverPose.willDriftInYaw = false;
    driverPose.shouldApplyHeadModel = false;
    
    // Initialize transformation matrices to identity
    driverPose.qWorldFromDriverRotation.w = 1.0;
    driverPose.qWorldFromDriverRotation.x = 0.0;
    driverPose.qWorldFromDriverRotation.y = 0.0;
    driverPose.qWorldFromDriverRotation.z = 0.0;
    
    driverPose.vecWorldFromDriverTranslation[0] = 0.0;
    driverPose.vecWorldFromDriverTranslation[1] = 0.0;
    driverPose.vecWorldFromDriverTranslation[2] = 0.0;
    
    driverPose.qDriverFromHeadRotation.w = 1.0;
    driverPose.qDriverFromHeadRotation.x = 0.0;
    driverPose.qDriverFromHeadRotation.y = 0.0;
    driverPose.qDriverFromHeadRotation.z = 0.0;
    
    driverPose.vecDriverFromHeadTranslation[0] = 0.0;
    driverPose.vecDriverFromHeadTranslation[1] = 0.0;
    driverPose.vecDriverFromHeadTranslation[2] = 0.0;
    
    // Initialize acceleration to zero
    driverPose.vecAcceleration[0] = 0.0;
    driverPose.vecAcceleration[1] = 0.0;
    driverPose.vecAcceleration[2] = 0.0;
    
    driverPose.vecAngularAcceleration[0] = 0.0;
    driverPose.vecAngularAcceleration[1] = 0.0;
    driverPose.vecAngularAcceleration[2] = 0.0;
    
    return driverPose;
}

// Helper function to convert device type
vrinputemulator::VirtualDeviceType ConvertDeviceType(int deviceType)
{
    switch (deviceType)
    {
    case VDT_HMD:
        return vrinputemulator::VirtualDeviceType::TrackedDeviceClass_HMD;
    case VDT_Controller:
        return vrinputemulator::VirtualDeviceType::TrackedDeviceClass_Controller;
    case VDT_Tracker:
        return vrinputemulator::VirtualDeviceType::TrackedDeviceClass_GenericTracker;
    default:
        return vrinputemulator::VirtualDeviceType::TrackedDeviceClass_Controller;
    }
}

extern "C" {

bool InitializeEmulator()
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        ClearLastError();
        
        if (g_emulator != nullptr)
        {
            // Already initialized
            return true;
        }
        
        g_emulator = std::make_unique<vrinputemulator::VRInputEmulator>();
        g_emulator->connect();
        
        return g_emulator->isConnected();
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to initialize emulator: ") + e.what());
        g_emulator.reset();
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to initialize emulator: Unknown error");
        g_emulator.reset();
        return false;
    }
}

void ShutdownEmulator()
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        if (g_emulator != nullptr)
        {
            g_emulator->disconnect();
            g_emulator.reset();
        }
        ClearLastError();
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Error during shutdown: ") + e.what());
    }
    catch (...)
    {
        SetLastError("Error during shutdown: Unknown error");
    }
}

bool IsConnected()
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        return g_emulator != nullptr && g_emulator->isConnected();
    }
    catch (...)
    {
        return false;
    }
}

uint32_t CreateVirtualDevice(int deviceType, const char* serial)
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        ClearLastError();
        
        if (g_emulator == nullptr || !g_emulator->isConnected())
        {
            SetLastError("Emulator not connected");
            return UINT32_MAX;
        }
        
        if (serial == nullptr)
        {
            SetLastError("Serial cannot be null");
            return UINT32_MAX;
        }
        
        vrinputemulator::VirtualDeviceType vdType = ConvertDeviceType(deviceType);
        std::string serialStr(serial);
        
        uint32_t deviceId = g_emulator->addVirtualDevice(vdType, serialStr);
        
        return deviceId;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return UINT32_MAX;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to create virtual device: ") + e.what());
        return UINT32_MAX;
    }
    catch (...)
    {
        SetLastError("Failed to create virtual device: Unknown error");
        return UINT32_MAX;
    }
}

bool RemoveVirtualDevice(uint32_t deviceId)
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        ClearLastError();
        
        if (g_emulator == nullptr || !g_emulator->isConnected())
        {
            SetLastError("Emulator not connected");
            return false;
        }
        
        // Note: The VRInputEmulator API doesn't have a direct remove function
        // Virtual devices are typically removed when the emulator disconnects
        // For now, we'll just return true as cleanup happens automatically
        return true;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to remove virtual device: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to remove virtual device: Unknown error");
        return false;
    }
}

bool PublishVirtualDevice(uint32_t deviceId)
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        ClearLastError();
        
        if (g_emulator == nullptr || !g_emulator->isConnected())
        {
            SetLastError("Emulator not connected");
            return false;
        }
        
        g_emulator->publishVirtualDevice(deviceId);
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to publish virtual device: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to publish virtual device: Unknown error");
        return false;
    }
}

bool UpdateVirtualDevicePose(uint32_t deviceId, VirtualDevicePose* pose)
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    
    try
    {
        ClearLastError();
        
        if (g_emulator == nullptr || !g_emulator->isConnected())
        {
            SetLastError("Emulator not connected");
            return false;
        }
        
        if (pose == nullptr)
        {
            SetLastError("Pose cannot be null");
            return false;
        }
        
        vr::DriverPose_t driverPose = ConvertToDriverPose(pose);
        g_emulator->setVirtualDevicePose(deviceId, driverPose);
        
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to update virtual device pose: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to update virtual device pose: Unknown error");
        return false;
    }
}

const char* GetLastError()
{
    return g_lastError.c_str();
}

void ClearLastError()
{
    g_lastError.clear();
}

} // extern "C"
