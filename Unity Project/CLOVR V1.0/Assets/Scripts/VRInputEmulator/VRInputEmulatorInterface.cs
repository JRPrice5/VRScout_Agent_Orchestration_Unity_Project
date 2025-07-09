using System;
using System.Runtime.InteropServices;
using UnityEngine;
using Valve.VR;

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
        
        // Structure for virtual device info that matches the native VirtualDeviceInfo struct
        [StructLayout(LayoutKind.Sequential)]
        public struct VirtualDeviceInfo
        {
            public uint virtualDeviceId;
            public uint openvrDeviceId;
            public int deviceType;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string deviceSerial;
        }
        
        // We're using Valve.VR.VRControllerState_t instead of defining our own VirtualControllerState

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
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool SetVirtualDevicePropertyUint64(uint deviceId, int propertyId, ulong value);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool SetVirtualDevicePropertyFloat(uint deviceId, int propertyId, float value);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool SetVirtualDevicePropertyBool(uint deviceId, int propertyId, bool value);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool SetVirtualDevicePropertyString(uint deviceId, int propertyId, string value);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern uint GetVirtualDeviceCount();
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool GetVirtualDeviceInfo(uint deviceId, ref VirtualDeviceInfo info);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool GetVirtualDevicePose(uint deviceId, ref VirtualDevicePose pose);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool GetVirtualControllerState(uint deviceId, ref VRControllerState_t state);
        
        // Compositor frame handling
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool InitializeCompositorListener(uint deviceId);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool ShutdownCompositorListener(uint deviceId);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern bool IsCompositorListenerActive(uint deviceId);
        
        [DllImport("VRInputEmulatorWrapper")]
        private static extern uint GetLastFrameCount(uint deviceId);
        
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
        
        // We're using Valve.VR.ETrackedDeviceClass and property enums instead of defining our own
        
        public static bool SetDeviceProperty(uint deviceId, int propertyId, int value)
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
        
        public static bool SetDevicePropertyUint64(uint deviceId, int propertyId, ulong value)
        {
            try
            {
                bool success = SetVirtualDevicePropertyUint64(deviceId, (int)propertyId, value);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to set device property uint64: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error setting device property uint64: {ex.Message}");
                return false;
            }
        }
        
        public static bool SetDevicePropertyFloat(uint deviceId, int propertyId, float value)
        {
            try
            {
                bool success = SetVirtualDevicePropertyFloat(deviceId, (int)propertyId, value);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to set device property float: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error setting device property float: {ex.Message}");
                return false;
            }
        }
        
        public static bool SetDevicePropertyBool(uint deviceId, int propertyId, bool value)
        {
            try
            {
                bool success = SetVirtualDevicePropertyBool(deviceId, (int)propertyId, value);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to set device property bool: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error setting device property bool: {ex.Message}");
                return false;
            }
        }
        
        public static bool SetDevicePropertyString(uint deviceId, int propertyId, string value)
        {
            try
            {
                bool success = SetVirtualDevicePropertyString(deviceId, (int)propertyId, value);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to set device property string: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error setting device property string: {ex.Message}");
                return false;
            }
        }
        
        public static uint GetDeviceCount()
        {
            try
            {
                return GetVirtualDeviceCount();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting virtual device count: {ex.Message}");
                return 0;
            }
        }
        
        public static bool GetDeviceInfo(uint deviceId, ref VirtualDeviceInfo info)
        {
            try
            {
                bool success = GetVirtualDeviceInfo(deviceId, ref info);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to get virtual device info: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting virtual device info: {ex.Message}");
                return false;
            }
        }
        
        public static bool GetDevicePose(uint deviceId, ref VirtualDevicePose pose)
        {
            try
            {
                bool success = GetVirtualDevicePose(deviceId, ref pose);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to get virtual device pose: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting virtual device pose: {ex.Message}");
                return false;
            }
        }
        
        public static bool GetControllerState(uint deviceId, ref VRControllerState_t state)
        {
            try
            {
                bool success = GetVirtualControllerState(deviceId, ref state);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to get virtual controller state: {error}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting virtual controller state: {ex.Message}");
                return false;
            }
        }
        
        // Compositor frame handling public methods
        public static bool StartCompositorListener(uint deviceId)
        {
            try
            {
                bool success = InitializeCompositorListener(deviceId);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to start compositor listener: {error}");
                }
                else
                {
                    Debug.Log($"Started compositor listener for device {deviceId}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error starting compositor listener: {ex.Message}");
                return false;
            }
        }
        
        public static bool StopCompositorListener(uint deviceId)
        {
            try
            {
                bool success = ShutdownCompositorListener(deviceId);
                if (!success)
                {
                    string error = GetLastError();
                    Debug.LogError($"Failed to stop compositor listener: {error}");
                }
                else
                {
                    Debug.Log($"Stopped compositor listener for device {deviceId}");
                }
                return success;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error stopping compositor listener: {ex.Message}");
                return false;
            }
        }
        
        public static bool IsCompositorListenerRunning(uint deviceId)
        {
            try
            {
                return IsCompositorListenerActive(deviceId);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error checking compositor listener status: {ex.Message}");
                return false;
            }
        }
        
        public static uint GetCompositorFrameCount(uint deviceId)
        {
            try
            {
                return GetLastFrameCount(deviceId);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting compositor frame count: {ex.Message}");
                return 0;
            }
        }
    }
}
