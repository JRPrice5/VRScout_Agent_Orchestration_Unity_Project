using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CLOVR.VRInputEmulator
{
    /// <summary>
    /// C# interface for the VRInputEmulatorWrapper native DLL
    /// </summary>
    public class VRInputEmulatorInterface
    {
        // Structure for pose data that matches the native VirtualDevicePose struct
        [StructLayout(LayoutKind.Sequential)]
        public struct VirtualDevicePose
        {
            public double poseTimeOffset;
            
            // Position (x, y, z)
            public double posX, posY, posZ;
            
            // Rotation quaternion (x, y, z, w)
            public double rotX, rotY, rotZ, rotW;
            
            // Velocity (x, y, z)
            public double velX, velY, velZ;
            
            // Angular velocity (x, y, z)
            public double angVelX, angVelY, angVelZ;
            
            // Tracking state
            [MarshalAs(UnmanagedType.I1)]
            public bool poseIsValid;
            
            [MarshalAs(UnmanagedType.I1)]
            public bool deviceIsConnected;
            
            public int trackingResult;
        }

        // Device types enum matching the native enum
        public enum VirtualDeviceType
        {
            HMD = 0,
            Controller = 1,
            Tracker = 2
        }

        // Import native functions from the DLL
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool InitializeEmulator();
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern void ShutdownEmulator();
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool IsConnected();
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern uint CreateVirtualDevice(int deviceType, string serial);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool RemoveVirtualDevice(uint deviceId);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool PublishVirtualDevice(uint deviceId);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool UpdateVirtualDevicePose(uint deviceId, ref VirtualDevicePose pose);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool SetVirtualDeviceProperty(uint deviceId, int propertyId, int value);
        
        [DllImport("VRInputEmulatorWrapper", EntryPoint = "GetEmulatorLastError")]
        private static extern IntPtr GetLastErrorInternal();
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern void ClearLastError();

        // Helper method to get the last error as a string
        public static string GetLastError()
        {
            IntPtr errorPtr = GetLastErrorInternal();
            if (errorPtr != IntPtr.Zero)
            {
                return Marshal.PtrToStringAnsi(errorPtr);
            }
            return string.Empty;
        }

        // Public wrapper methods with error handling
        public static bool Initialize()
        {
            try
            {
                return InitializeEmulator();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to initialize VR Input Emulator: {ex.Message}");
                return false;
            }
        }

        public static void Shutdown()
        {
            try
            {
                ShutdownEmulator();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error shutting down VR Input Emulator: {ex.Message}");
            }
        }

        public static bool CheckConnection()
        {
            try
            {
                return IsConnected();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error checking VR Input Emulator connection: {ex.Message}");
                return false;
            }
        }

        public static uint CreateDevice(VirtualDeviceType deviceType, string serial)
        {
            try
            {
                uint deviceId = CreateVirtualDevice((int)deviceType, serial);
                if (deviceId == uint.MaxValue)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to create virtual device: {error}");
                }
                return deviceId;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error creating virtual device: {ex.Message}");
                return uint.MaxValue;
            }
        }

        public static bool RemoveDevice(uint deviceId)
        {
            try
            {
                bool success = RemoveVirtualDevice(deviceId);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to remove virtual device: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error removing virtual device: {ex.Message}");
                return false;
            }
        }

        public static bool PublishDevice(uint deviceId)
        {
            try
            {
                bool success = PublishVirtualDevice(deviceId);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to publish virtual device: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error publishing virtual device: {ex.Message}");
                return false;
            }
        }

        public static bool UpdatePose(uint deviceId, ref VirtualDevicePose pose)
        {
            try
            {
                bool success = UpdateVirtualDevicePose(deviceId, ref pose);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to update virtual device pose: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error updating virtual device pose: {ex.Message}");
                return false;
            }
        }
        
        // OpenVR property IDs
        public enum EVRPropertyId
        {
            Prop_DeviceClass_Int32 = 1029
        }
        
        // OpenVR device classes
        public enum ETrackedDeviceClass
        {
            Invalid = 0,
            HMD = 1,
            Controller = 2,
            GenericTracker = 3,
            TrackingReference = 4,
            DisplayRedirect = 5
        }
        
        public static bool SetDeviceProperty(uint deviceId, EVRPropertyId propertyId, int value)
        {
            try
            {
                bool success = SetVirtualDeviceProperty(deviceId, (int)propertyId, value);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to set device property: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error setting device property: {ex.Message}");
                return false;
            }
        }
    }
}
