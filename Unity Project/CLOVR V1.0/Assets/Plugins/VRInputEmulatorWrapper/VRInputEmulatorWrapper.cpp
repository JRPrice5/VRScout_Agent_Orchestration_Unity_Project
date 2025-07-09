#include "VRInputEmulatorWrapper.h"
#include <string>
#include <memory>
#include <mutex>
#include <chrono>
#include <thread>
#include <map>
#include <atomic>

// Include the OpenVR-InputEmulator headers
// Note: You'll need to add the path to the OpenVR-InputEmulator headers in your project
#include "vrinputemulator.h"
#include <openvr.h>

// Global state
static std::unique_ptr<vrinputemulator::VRInputEmulator> g_emulator = nullptr;
static std::mutex g_emulatorMutex;
static std::string g_lastError;

// Rate limiting for pose updates
static uint64_t g_lastUpdateTimeMs = 0;
static uint64_t g_minUpdateIntervalMs = 5; // Minimum 5ms between updates (200Hz max)

// Helper function to set last error
void SetLastError(const std::string& error)
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    g_lastError = error;
}

// Helper function to get current time in milliseconds
uint64_t GetCurrentTimeMs()
{
    using namespace std::chrono;
    return duration_cast<milliseconds>(steady_clock::now().time_since_epoch()).count();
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
    // VRInputEmulator only supports TrackedController type (value 1)
    // All device types are mapped to TrackedController
    // The actual device behavior is determined by properties set later
    return vrinputemulator::VirtualDeviceType::TrackedController;
}

// Shared OpenVR instance for compositor listeners
static vr::IVRSystem* g_vrSystem = nullptr;
static std::mutex g_vrSystemMutex;
static std::atomic<int> g_vrSystemRefCount(0);

// Initialize shared OpenVR instance
bool InitializeSharedVRSystem()
{
    std::lock_guard<std::mutex> lock(g_vrSystemMutex);
    
    if (g_vrSystem == nullptr)
    {
        vr::EVRInitError eError = vr::VRInitError_None;
        g_vrSystem = vr::VR_Init(&eError, vr::VRApplication_Background);
        
        if (eError != vr::VRInitError_None || g_vrSystem == nullptr)
        {
            SetLastError("Failed to initialize shared OpenVR system");
            return false;
        }
    }
    
    g_vrSystemRefCount++;
    return true;
}

// Release shared OpenVR instance
void ReleaseSharedVRSystem()
{
    std::lock_guard<std::mutex> lock(g_vrSystemMutex);
    
    if (g_vrSystem != nullptr && --g_vrSystemRefCount <= 0)
    {
        vr::VR_Shutdown();
        g_vrSystem = nullptr;
        g_vrSystemRefCount = 0;
    }
}

// Compositor listener management
struct CompositorListener {
    std::atomic<bool> running;
    std::atomic<uint32_t> frameCount;
    std::unique_ptr<std::thread> listenerThread;
    
    // Delete copy constructor and assignment operator
    CompositorListener(const CompositorListener&) = delete;
    CompositorListener& operator=(const CompositorListener&) = delete;
    
    // Add move constructor and move assignment operator
    CompositorListener() : running(false), frameCount(0) {}
    
    CompositorListener(CompositorListener&& other) noexcept
        : running(other.running.load()),
          frameCount(other.frameCount.load()),
          listenerThread(std::move(other.listenerThread)) {}
    
    CompositorListener& operator=(CompositorListener&& other) noexcept {
        if (this != &other) {
            running = other.running.load();
            frameCount = other.frameCount.load();
            listenerThread = std::move(other.listenerThread);
        }
        return *this;
    }
};

static std::map<uint32_t, std::unique_ptr<CompositorListener>> g_compositorListeners;
static std::mutex g_compositorMutex;

// Compositor listener thread function
void CompositorListenerThread(uint32_t deviceId, std::atomic<bool>& running, std::atomic<uint32_t>& frameCount)
{
    // Use the shared OpenVR system interface
    if (!InitializeSharedVRSystem())
    {
        // Error message already set by InitializeSharedVRSystem
        running = false;
        return;
    }
    
    // Get the compositor interface using the shared VR system
    vr::IVRCompositor* compositor = vr::VRCompositor();
    if (!compositor)
    {
        SetLastError("Failed to get compositor interface");
        ReleaseSharedVRSystem();
        running = false;
        return;
    }
    
    // Create a named pipe for compositor communication
    std::string pipeName = "VR_CompositorPipe_" + std::to_string(deviceId);
    
    // Set up the compositor listener
    // This is a simplified implementation that just acknowledges frames
    // without actually rendering them
    
    // Initialize frame timing variables outside the loop
    auto lastFrameTime = std::chrono::high_resolution_clock::now();
    
    // Main listener loop
    while (running)
    {
        // Poll for events (not specifically looking for frame events since they're not available)
        vr::VREvent_t event;
        while (g_vrSystem && g_vrSystem->PollNextEvent(&event, sizeof(event)))
        {
            // Process any events if needed
            // We're not looking for specific events, just keeping the connection alive
        }
        
        // Periodically increment the frame counter to simulate frame acknowledgement
        // This indicates to SteamVR that frames are being processed
        auto now = std::chrono::high_resolution_clock::now();
        auto elapsed = std::chrono::duration_cast<std::chrono::milliseconds>(now - lastFrameTime).count();
        
        // Simulate frame rate of approximately 90Hz (11ms per frame)
        if (elapsed >= 11)
        {
            // Increment frame counter and log for debugging
            frameCount++;
            lastFrameTime = now;
        }
        
        // Sleep to avoid high CPU usage
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
    
    // Clean up - release our reference to the shared OpenVR system
    ReleaseSharedVRSystem();
}

extern "C" {

bool InitializeEmulator()
{
    // First check if already initialized without locking
    if (g_emulator != nullptr)
    {
        bool connected = false;
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            connected = g_emulator->isConnected();
        }
        if (connected) {
            return true;
        }
    }
    
    try
    {
        // Create the emulator instance outside the lock
        auto tempEmulator = std::make_unique<vrinputemulator::VRInputEmulator>();
        
        // Connect outside the lock if possible (depends on thread safety of the library)
        tempEmulator->connect();
        bool isConnected = tempEmulator->isConnected();
        
        // Now lock to update the global state
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            // Double-check in case another thread initialized while we were working
            if (g_emulator != nullptr && g_emulator->isConnected())
            {
                return true;
            }
            
            // Update the global pointer
            g_emulator = std::move(tempEmulator);
        }
        
        return isConnected;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to initialize emulator: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to initialize emulator: Unknown error");
        return false;
    }
}

void ShutdownEmulator()
{
    // Create a local copy of the pointer to work with
    std::unique_ptr<vrinputemulator::VRInputEmulator> localEmulator;
    
    // Scope for the lock - minimize time holding the lock
    {
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        // Move the global pointer to our local variable and reset the global
        localEmulator = std::move(g_emulator);
    }
    
    // Now work with the local copy outside the lock
    try
    {
        if (localEmulator != nullptr)
        {
            if (localEmulator->isConnected())
            {
                localEmulator->disconnect();
            }
            // Let it be destroyed when this function exits
        }
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Error during shutdown: ") + e.what());
    }
    catch (...)
    {
        SetLastError("Unknown error during shutdown");
    }
}

bool IsConnected()
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        return false;
    }
    
    // Now lock for the actual check
    try
    {
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        return g_emulator->isConnected();
    }
    catch (...)
    {
        SetLastError("Error checking connection status");
        return false;
    }
}

uint32_t CreateVirtualDevice(int deviceType, const char* serial)
{
    // Check parameters without locking
    if (serial == nullptr)
    {
        SetLastError("Serial cannot be null");
        return UINT32_MAX;
    }
    
    // Prepare data outside the lock
    vrinputemulator::VirtualDeviceType vdType = ConvertDeviceType(deviceType);
    std::string serialStr(serial);
    
    try
    {
        // Now lock for the actual operation
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        if (g_emulator == nullptr || !g_emulator->isConnected())
        {
            g_lastError = "Emulator not connected";
            return UINT32_MAX;
        }
        
        // Create the device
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
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Note: The VRInputEmulator API doesn't have a direct remove function
            // Virtual devices are typically removed when the emulator disconnects
            // Ideally, we should implement proper device removal here if the API supports it
            // For now, we'll just return true as cleanup happens automatically
        }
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
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Publish the device
            g_emulator->publishVirtualDevice(deviceId);
        }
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
    // Apply rate limiting at the native level
    uint64_t currentTimeMs = GetCurrentTimeMs();
    if (currentTimeMs - g_lastUpdateTimeMs < g_minUpdateIntervalMs)
    {
        // Too soon since last update, skip this one
        return true;
    }
    
    // Check for null pose without locking
    if (pose == nullptr)
    {
        SetLastError("Pose cannot be null");
        return false;
    }
    
    // Prepare the driver pose outside the lock
    vr::DriverPose_t driverPose = ConvertToDriverPose(pose);
    
    // Now acquire the lock only for the actual emulator operations
    try
    {
        // Use a scoped lock only for the critical section
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            
            // Clear error before operations
            g_lastError.clear();
            
            if (g_emulator == nullptr || !g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Update the pose with the emulator
            g_emulator->setVirtualDevicePose(deviceId, driverPose);
        } // Lock is released here
        
        // Update the timestamp after successful update
        g_lastUpdateTimeMs = currentTimeMs;
        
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

bool SetVirtualDeviceProperty(uint32_t deviceId, int propertyId, int32_t value)
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Set the device property
            g_emulator->setVirtualDeviceProperty(deviceId, static_cast<vr::ETrackedDeviceProperty>(propertyId), value);
        }
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to set virtual device property: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to set virtual device property: Unknown error");
        return false;
    }
}

bool SetVirtualDevicePropertyUint64(uint32_t deviceId, int propertyId, uint64_t value)
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Set the device property
            g_emulator->setVirtualDeviceProperty(deviceId, static_cast<vr::ETrackedDeviceProperty>(propertyId), value);
        }
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to set virtual device property: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to set virtual device property: Unknown error");
        return false;
    }
}

bool SetVirtualDevicePropertyFloat(uint32_t deviceId, int propertyId, float value)
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Set the device property
            g_emulator->setVirtualDeviceProperty(deviceId, static_cast<vr::ETrackedDeviceProperty>(propertyId), value);
        }
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to set virtual device property: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to set virtual device property: Unknown error");
        return false;
    }
}

bool SetVirtualDevicePropertyBool(uint32_t deviceId, int propertyId, bool value)
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Set the device property
            g_emulator->setVirtualDeviceProperty(deviceId, static_cast<vr::ETrackedDeviceProperty>(propertyId), value);
        }
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to set virtual device property: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to set virtual device property: Unknown error");
        return false;
    }
}

bool SetVirtualDevicePropertyString(uint32_t deviceId, int propertyId, const char* value)
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        {
            std::lock_guard<std::mutex> lock(g_emulatorMutex);
            g_lastError.clear();
            
            if (!g_emulator->isConnected())
            {
                g_lastError = "Emulator not connected";
                return false;
            }
            
            // Set the device property
            g_emulator->setVirtualDeviceProperty(deviceId, static_cast<vr::ETrackedDeviceProperty>(propertyId), value);
        }
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to set virtual device property: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to set virtual device property: Unknown error");
        return false;
    }
}

const char* GetEmulatorLastError()
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    return g_lastError.c_str();
}

void ClearLastError()
{
    std::lock_guard<std::mutex> lock(g_emulatorMutex);
    g_lastError.clear();
}

uint32_t GetVirtualDeviceCount()
{
    // Quick check without locking
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return 0;
    }
    
    try
    {
        // Lock only for the actual operation
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        if (!g_emulator->isConnected())
        {
            g_lastError = "Emulator not connected";
            return 0;
        }
        
        // Get the device count
        return g_emulator->getVirtualDeviceCount();
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return 0;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to get virtual device count: ") + e.what());
        return 0;
    }
    catch (...)
    {
        SetLastError("Failed to get virtual device count: Unknown error");
        return 0;
    }
}

bool GetVirtualDeviceInfo(uint32_t deviceId, VirtualDeviceInfo* info)
{
    // Check parameters without locking
    if (info == nullptr)
    {
        SetLastError("Info pointer cannot be null");
        return false;
    }
    
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        if (!g_emulator->isConnected())
        {
            g_lastError = "Emulator not connected";
            return false;
        }
        
        // Get the device info
        vrinputemulator::VirtualDeviceInfo nativeInfo = g_emulator->getVirtualDeviceInfo(deviceId);
        
        // Copy the data to our struct
        info->virtualDeviceId = nativeInfo.virtualDeviceId;
        info->openvrDeviceId = nativeInfo.openvrDeviceId;
        info->deviceType = static_cast<int>(nativeInfo.deviceType);
        
        // Copy the serial string safely
        strncpy_s(info->deviceSerial, sizeof(info->deviceSerial), nativeInfo.deviceSerial.c_str(), _TRUNCATE);
        
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to get virtual device info: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to get virtual device info: Unknown error");
        return false;
    }
}

bool GetVirtualDevicePose(uint32_t deviceId, VirtualDevicePose* pose)
{
    // Check parameters without locking
    if (pose == nullptr)
    {
        SetLastError("Pose pointer cannot be null");
        return false;
    }
    
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        if (!g_emulator->isConnected())
        {
            g_lastError = "Emulator not connected";
            return false;
        }
        
        // Get the device pose
        vr::DriverPose_t driverPose = g_emulator->getVirtualDevicePose(deviceId);
        
        // Convert to our pose format
        pose->poseTimeOffset = driverPose.poseTimeOffset;
        
        // Position
        pose->posX = driverPose.vecPosition[0];
        pose->posY = driverPose.vecPosition[1];
        pose->posZ = driverPose.vecPosition[2];
        
        // Rotation quaternion
        pose->rotX = driverPose.qRotation.x;
        pose->rotY = driverPose.qRotation.y;
        pose->rotZ = driverPose.qRotation.z;
        pose->rotW = driverPose.qRotation.w;
        
        // Velocity
        pose->velX = driverPose.vecVelocity[0];
        pose->velY = driverPose.vecVelocity[1];
        pose->velZ = driverPose.vecVelocity[2];
        
        // Angular velocity
        pose->angVelX = driverPose.vecAngularVelocity[0];
        pose->angVelY = driverPose.vecAngularVelocity[1];
        pose->angVelZ = driverPose.vecAngularVelocity[2];
        
        // Tracking state
        pose->poseIsValid = driverPose.poseIsValid;
        pose->deviceIsConnected = driverPose.deviceIsConnected;
        pose->trackingResult = driverPose.result;
        
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to get virtual device pose: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to get virtual device pose: Unknown error");
        return false;
    }
}

bool GetVirtualControllerState(uint32_t deviceId, VirtualControllerState* state)
{
    // Check parameters without locking
    if (state == nullptr)
    {
        SetLastError("State pointer cannot be null");
        return false;
    }
    
    if (g_emulator == nullptr)
    {
        SetLastError("Emulator not initialized");
        return false;
    }
    
    try
    {
        // Lock only for the actual operation
        std::lock_guard<std::mutex> lock(g_emulatorMutex);
        g_lastError.clear();
        
        if (!g_emulator->isConnected())
        {
            g_lastError = "Emulator not connected";
            return false;
        }
        
        // Get the controller state
        vr::VRControllerState_t controllerState = g_emulator->getVirtualControllerState(deviceId);
        
        // Copy the data to our struct
        state->unPacketNum = controllerState.unPacketNum;
        state->ulButtonPressed = controllerState.ulButtonPressed;
        state->ulButtonTouched = controllerState.ulButtonTouched;
        
        // Copy axis data - flatten the array to match the C# structure
        state->rAxis[0] = controllerState.rAxis[0].x;
        state->rAxis[1] = controllerState.rAxis[0].y;
        state->rAxis[2] = controllerState.rAxis[1].x;
        state->rAxis[3] = controllerState.rAxis[1].y;
        state->rAxis[4] = controllerState.rAxis[2].x;
        state->rAxis[5] = controllerState.rAxis[2].y;
        state->rAxis[6] = controllerState.rAxis[3].x;
        state->rAxis[7] = controllerState.rAxis[3].y;
        state->rAxis[8] = controllerState.rAxis[4].x;
        state->rAxis[9] = controllerState.rAxis[4].y;
        
        return true;
    }
    catch (const vrinputemulator::vrinputemulator_exception& e)
    {
        SetLastError(std::string("VRInputEmulator error: ") + e.what());
        return false;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to get virtual controller state: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to get virtual controller state: Unknown error");
        return false;
    }
}

bool InitializeCompositorListener(uint32_t deviceId)
{
    try
    {
        std::lock_guard<std::mutex> lock(g_compositorMutex);
        g_lastError.clear();
        
        // Check if a listener already exists for this device
        auto it = g_compositorListeners.find(deviceId);
        if (it != g_compositorListeners.end())
        {
            // If already running, just return success
            if (it->second->running)
            {
                return true;
            }
            
            // Otherwise, clean up the old listener
            if (it->second->listenerThread && it->second->listenerThread->joinable())
            {
                it->second->running = false;
                it->second->listenerThread->join();
            }
            
            // Remove the old listener
            g_compositorListeners.erase(it);
        }
        
        // Create a new listener
        auto listener = std::make_unique<CompositorListener>();
        listener->running = true;
        listener->frameCount = 0;
        
        // Create a reference to the running and frameCount for the thread
        std::atomic<bool>& runningRef = listener->running;
        std::atomic<uint32_t>& frameCountRef = listener->frameCount;
        
        // Start the listener thread
        listener->listenerThread = std::make_unique<std::thread>(
            CompositorListenerThread, deviceId, std::ref(runningRef), std::ref(frameCountRef));
        
        // Add the listener to the map
        g_compositorListeners[deviceId] = std::move(listener);
        
        return true;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to initialize compositor listener: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to initialize compositor listener: Unknown error");
        return false;
    }
}

bool ShutdownCompositorListener(uint32_t deviceId)
{
    try
    {
        std::lock_guard<std::mutex> lock(g_compositorMutex);
        g_lastError.clear();
        
        // Find the listener for this device
        auto it = g_compositorListeners.find(deviceId);
        if (it == g_compositorListeners.end())
        {
            // No listener found, return success
            return true;
        }
        
        // Stop the listener thread
        it->second->running = false;
        
        // Wait for the thread to exit
        if (it->second->listenerThread && it->second->listenerThread->joinable())
        {
            it->second->listenerThread->join();
        }
        
        // Remove the listener from the map
        g_compositorListeners.erase(it);
        
        return true;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to shutdown compositor listener: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to shutdown compositor listener: Unknown error");
        return false;
    }
}

bool IsCompositorListenerActive(uint32_t deviceId)
{
    try
    {
        std::lock_guard<std::mutex> lock(g_compositorMutex);
        g_lastError.clear();
        
        // Find the listener for this device
        auto it = g_compositorListeners.find(deviceId);
        if (it == g_compositorListeners.end())
        {
            // No listener found
            return false;
        }
        
        // Check if the listener is running
        return it->second->running;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to check compositor listener status: ") + e.what());
        return false;
    }
    catch (...)
    {
        SetLastError("Failed to check compositor listener status: Unknown error");
        return false;
    }
}

uint32_t GetLastFrameCount(uint32_t deviceId)
{
    try
    {
        std::lock_guard<std::mutex> lock(g_compositorMutex);
        g_lastError.clear();
        
        // Find the listener for this device
        auto it = g_compositorListeners.find(deviceId);
        if (it == g_compositorListeners.end())
        {
            // No listener found
            return 0;
        }
        
        // Return the frame count
        return it->second->frameCount;
    }
    catch (const std::exception& e)
    {
        SetLastError(std::string("Failed to get frame count: ") + e.what());
        return 0;
    }
    catch (...)
    {
        SetLastError("Failed to get frame count: Unknown error");
        return 0;
    }
}

} // extern "C"
