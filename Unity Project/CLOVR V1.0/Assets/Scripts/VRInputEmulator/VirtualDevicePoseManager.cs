using System.Collections.Generic;
using UnityEngine;
using CLOVR.VRInputEmulator;
using Valve.VR;

namespace CLOVR
{
    /// <summary>
    /// Manages virtual VR devices through the VRInputEmulator interface
    /// </summary>
    public class VirtualDevicePoseManager : MonoBehaviour
    {
        // Dictionary to track created devices by their type
        private Dictionary<VRInputEmulatorInterface.VirtualDeviceType, uint> deviceIds = new Dictionary<VRInputEmulatorInterface.VirtualDeviceType, uint>();
        
        // Flag to track connection status
        private bool isConnected = false;

        // Serial number prefixes for different device types
        private const string HMD_SERIAL_PREFIX = "CLOVR_VIRTUAL_HMD_";
        private const string CONTROLLER_SERIAL_PREFIX = "CLOVR_VIRTUAL_CONTROLLER_";
        private const string TRACKER_SERIAL_PREFIX = "CLOVR_VIRTUAL_TRACKER_";

        private void OnEnable()
        {
            // Initialize connection on enable
            InitializeEmulatorConnection();
        }

        private void OnDisable()
        {
            // Clean up on disable
            CleanupVirtualDevices();
            VRInputEmulatorInterface.Shutdown();
            isConnected = false;
        }

        /// <summary>
        /// Initialize connection to the VR Input Emulator
        /// </summary>
        /// <returns>True if connection was successful</returns>
        public bool InitializeEmulatorConnection()
        {
            if (isConnected)
            {
                return true;
            }

            isConnected = VRInputEmulatorInterface.Initialize();
            
            if (isConnected)
            {
                Debug.Log("Successfully connected to VR Input Emulator");
            }
            else
            {
                Debug.LogError("Failed to connect to VR Input Emulator");
            }
            
            return isConnected;
        }

        /// <summary>
        /// Check if connected to the emulator
        /// </summary>
        public bool IsConnectedToEmulator()
        {
            return isConnected && VRInputEmulatorInterface.CheckConnection();
        }

        /// <summary>
        /// Create a virtual device of the specified type
        /// </summary>
        public uint CreateVirtualDevice(VRInputEmulatorInterface.VirtualDeviceType deviceType)
        {
            if (!IsConnectedToEmulator())
            {
                Debug.LogError("Not connected to VR Input Emulator");
                return uint.MaxValue;
            }

            // Generate a unique serial number for the device
            string serial = GenerateSerialForDeviceType(deviceType);
            
            // Create the device
            uint deviceId = VRInputEmulatorInterface.CreateDevice(deviceType, serial);
            
            if (deviceId != uint.MaxValue)
            {
                // Store the device ID
                deviceIds[deviceType] = deviceId;
                
                // Set the device class property before publishing
                ETrackedDeviceClass deviceClass;
                switch (deviceType)
                {
                    case VRInputEmulatorInterface.VirtualDeviceType.HMD:
                        deviceClass = ETrackedDeviceClass.HMD;
                        break;
                    case VRInputEmulatorInterface.VirtualDeviceType.Controller:
                        deviceClass = ETrackedDeviceClass.Controller;
                        break;
                    case VRInputEmulatorInterface.VirtualDeviceType.Tracker:
                        deviceClass = ETrackedDeviceClass.GenericTracker;
                        break;
                    default:
                        deviceClass = ETrackedDeviceClass.GenericTracker;
                        break;
                }
                
                // Set the device class property
                if (!VRInputEmulatorInterface.SetDeviceProperty(deviceId, (int)ETrackedDeviceProperty.Prop_DeviceClass_Int32, (int)deviceClass))
                {
                    Debug.LogError($"Failed to set device class property for {deviceType} device");
                    return uint.MaxValue;
                }
                
                Debug.Log($"Set device class property for {deviceType} device to {deviceClass}");
                
                // We don't automatically publish the device anymore
                // This allows setting additional properties before publishing
                Debug.Log($"Created virtual {deviceType} device with ID {deviceId}");
            }
            
            return deviceId;
        }

        /// <summary>
        /// Update the pose of a virtual device
        /// </summary>
        public bool UpdateVirtualDevicePose(VRInputEmulatorInterface.VirtualDeviceType deviceType, Vector3 position, Quaternion rotation, Vector3 velocity = default, Vector3 angularVelocity = default)
        {
            if (!IsConnectedToEmulator() || !deviceIds.ContainsKey(deviceType))
            {
                return false;
            }

            uint deviceId = deviceIds[deviceType];
            
            // Create pose data
            VRInputEmulatorInterface.VirtualDevicePose pose = new VRInputEmulatorInterface.VirtualDevicePose
            {
                // Position
                posX = position.x,
                posY = position.y,
                posZ = position.z,
                
                // Rotation (Unity to OpenVR coordinate conversion)
                rotX = rotation.x,
                rotY = rotation.y,
                rotZ = rotation.z,
                rotW = rotation.w,
                
                // Velocity
                velX = velocity.x,
                velY = velocity.y,
                velZ = velocity.z,
                
                // Angular velocity
                angVelX = angularVelocity.x,
                angVelY = angularVelocity.y,
                angVelZ = angularVelocity.z,
                
                // Tracking state - Always set these to true to ensure OpenVR recognizes the device as connected
                poseIsValid = true,
                deviceIsConnected = true,
                trackingResult = 1, // TrackingResult_Running_OK = 1 (from openvr.h)
                
                // Time offset
                poseTimeOffset = 0.0
            };
            
            // Update the pose
            return VRInputEmulatorInterface.UpdatePose(deviceId, ref pose);
        }

        /// <summary>
        /// Publish a virtual device to make it visible to OpenVR
        /// </summary>
        /// <param name="deviceId">The device ID to publish</param>
        /// <returns>True if the device was published successfully</returns>
        public bool PublishVirtualDevice(uint deviceId)
        {
            if (!IsConnectedToEmulator())
            {
                Debug.LogError("Not connected to VR Input Emulator");
                return false;
            }
            
            // Publish the device to make it visible to OpenVR
            if (!VRInputEmulatorInterface.PublishDevice(deviceId))
            {
                Debug.LogError($"Failed to publish virtual device with ID {deviceId}");
                return false;
            }
            
            Debug.Log($"Published virtual device with ID {deviceId}");
            return true;
        }
        
        /// <summary>
        /// Clean up all virtual devices
        /// </summary>
        public void CleanupVirtualDevices()
        {
            if (!isConnected)
            {
                return;
            }

            foreach (var entry in deviceIds)
            {
                VRInputEmulatorInterface.RemoveDevice(entry.Value);
                Debug.Log($"Removed virtual {entry.Key} device with ID {entry.Value}");
            }
            
            deviceIds.Clear();
        }

        /// <summary>
        /// Generate a unique serial number for a device type
        /// </summary>
        private string GenerateSerialForDeviceType(VRInputEmulatorInterface.VirtualDeviceType deviceType)
        {
            string prefix;
            
            switch (deviceType)
            {
                case VRInputEmulatorInterface.VirtualDeviceType.HMD:
                    prefix = HMD_SERIAL_PREFIX;
                    break;
                case VRInputEmulatorInterface.VirtualDeviceType.Controller:
                    prefix = CONTROLLER_SERIAL_PREFIX;
                    break;
                case VRInputEmulatorInterface.VirtualDeviceType.Tracker:
                    prefix = TRACKER_SERIAL_PREFIX;
                    break;
                default:
                    prefix = "CLOVR_VIRTUAL_DEVICE_";
                    break;
            }
            
            // Add a timestamp to make it unique
            return prefix + System.DateTime.Now.Ticks.ToString();
        }
    }
}
