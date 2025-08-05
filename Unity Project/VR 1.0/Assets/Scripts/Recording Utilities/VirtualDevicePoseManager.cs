using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Runtime.InteropServices;

namespace XRT_OVR_Grabber
{
    /// <summary>
    /// Manages virtual device pose data transmission to OpenVR-InputEmulator during replay
    /// </summary>
    public class VirtualDevicePoseManager : MonoBehaviour
    {
        [Header("Virtual Device Settings")]
        [SerializeField]
        private bool enableVirtualDevices = true;
        
        [SerializeField]
        private string hmdSerial = "CLOVR_Virtual_HMD";
        
        [SerializeField]
        private string leftControllerSerial = "CLOVR_Virtual_LeftController";
        
        [SerializeField]
        private string rightControllerSerial = "CLOVR_Virtual_RightController";

        [Header("Connection Settings")]
        [SerializeField]
        private bool autoConnectOnStart = true;
        
        [SerializeField]
        private float connectionRetryInterval = 2.0f;

        [Header("Debug")]
        [SerializeField]
        private bool enableDebugLogging = true;

        // Virtual device IDs assigned by OpenVR-InputEmulator
        private uint hmdDeviceId = uint.MaxValue;
        private uint leftControllerDeviceId = uint.MaxValue;
        private uint rightControllerDeviceId = uint.MaxValue;

        // Connection state
        private bool isConnectedToEmulator = false;
        private bool isInitialized = false;
        private bool devicesCreated = false;

        // Reference to PoseReplayManager for integration
        private PoseReplayManager poseReplayManager;

        // Events
        public UnityEngine.Events.UnityEvent OnConnectedToEmulator;
        public UnityEngine.Events.UnityEvent OnDisconnectedFromEmulator;
        public UnityEngine.Events.UnityEvent OnVirtualDevicesCreated;
        public UnityEngine.Events.UnityEvent OnVirtualDevicesDestroyed;

        #region Native DLL Imports
        
        // These will be implemented in the C++/CLI wrapper DLL
        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern bool InitializeEmulator();

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern void ShutdownEmulator();

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern bool IsConnected();

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint CreateVirtualDevice(int deviceType, [MarshalAs(UnmanagedType.LPStr)] string serial);

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern bool RemoveVirtualDevice(uint deviceId);

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern bool UpdateVirtualDevicePose(uint deviceId, ref VirtualDevicePose pose);

        [DllImport("VRInputEmulatorWrapper", CallingConvention = CallingConvention.Cdecl)]
        private static extern bool PublishVirtualDevice(uint deviceId);

        #endregion

        #region Structs for Interop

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
            public bool poseIsValid;
            public bool deviceIsConnected;
            public int trackingResult; // Maps to ETrackingResult
        }

        // Device types for virtual device creation
        public enum VirtualDeviceType
        {
            HMD = 0,
            Controller = 1,
            Tracker = 2
        }

        #endregion

        #region Unity Lifecycle

        private void Awake()
        {
            // Find PoseReplayManager if not assigned
            if (poseReplayManager == null)
            {
                poseReplayManager = FindObjectOfType<PoseReplayManager>();
            }
        }

        private void Start()
        {
            if (autoConnectOnStart && enableVirtualDevices)
            {
                StartCoroutine(InitializeConnection());
            }
        }

        private void OnDestroy()
        {
            Cleanup();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                Cleanup();
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                Cleanup();
            }
        }

        #endregion

        #region Public Interface

        /// <summary>
        /// Manually initialize connection to OpenVR-InputEmulator
        /// </summary>
        public void InitializeEmulatorConnection()
        {
            if (!enableVirtualDevices)
            {
                LogDebug("Virtual devices are disabled");
                return;
            }

            StartCoroutine(InitializeConnection());
        }

        /// <summary>
        /// Disconnect from OpenVR-InputEmulator and cleanup
        /// </summary>
        public void DisconnectFromEmulator()
        {
            Cleanup();
        }

        /// <summary>
        /// Check if connected to emulator
        /// </summary>
        public bool IsConnectedToEmulator()
        {
            return isConnectedToEmulator && isInitialized;
        }

        /// <summary>
        /// Apply pose data from PoseReplayFrame to virtual devices
        /// </summary>
        public void ApplyPoseToVirtualDevices(PoseReplayFrame frame)
        {
            if (!IsConnectedToEmulator() || !devicesCreated)
            {
                return;
            }

            try
            {
                // Update HMD pose
                if (hmdDeviceId != uint.MaxValue)
                {
                    VirtualDevicePose hmdPose = ConvertUnityPoseToVirtual(
                        frame.hmdPosition, frame.hmdRotation, Vector3.zero, Vector3.zero);
                    UpdateVirtualDevicePose(hmdDeviceId, ref hmdPose);
                }

                // Update left controller pose
                if (leftControllerDeviceId != uint.MaxValue)
                {
                    VirtualDevicePose leftPose = ConvertUnityPoseToVirtual(
                        frame.leftControllerPosition, frame.leftControllerRotation, Vector3.zero, Vector3.zero);
                    UpdateVirtualDevicePose(leftControllerDeviceId, ref leftPose);
                }

                // Update right controller pose
                if (rightControllerDeviceId != uint.MaxValue)
                {
                    VirtualDevicePose rightPose = ConvertUnityPoseToVirtual(
                        frame.rightControllerPosition, frame.rightControllerRotation, Vector3.zero, Vector3.zero);
                    UpdateVirtualDevicePose(rightControllerDeviceId, ref rightPose);
                }
            }
            catch (Exception e)
            {
                LogError($"Error applying pose to virtual devices: {e.Message}");
            }
        }

        /// <summary>
        /// Enable or disable virtual device functionality
        /// </summary>
        public void SetVirtualDevicesEnabled(bool enabled)
        {
            enableVirtualDevices = enabled;
            
            if (!enabled && IsConnectedToEmulator())
            {
                Cleanup();
            }
            else if (enabled && !IsConnectedToEmulator())
            {
                InitializeEmulatorConnection();
            }
        }

        #endregion

        #region Private Implementation

        private IEnumerator InitializeConnection()
        {
            LogDebug("Attempting to connect to OpenVR-InputEmulator...");

            int retryCount = 0;
            const int maxRetries = 5;

            while (retryCount < maxRetries && !isConnectedToEmulator)
            {
                bool connectionSuccessful = false;
                Exception connectionError = null;
                
                try
                {
                    if (InitializeEmulator())
                    {
                        if (IsConnected())
                        {
                            isConnectedToEmulator = true;
                            isInitialized = true;
                            LogDebug("Successfully connected to OpenVR-InputEmulator");
                            OnConnectedToEmulator?.Invoke();
                            connectionSuccessful = true;
                        }
                    }
                }
                catch (Exception e)
                {
                    connectionError = e;
                }
                
                if (connectionError != null)
                {
                    LogError($"Connection attempt {retryCount + 1} failed: {connectionError.Message}");
                }
                
                if (connectionSuccessful)
                {
                    // Create virtual devices outside of try-catch
                    yield return StartCoroutine(CreateVirtualDevices());
                    break;
                }

                retryCount++;
                if (retryCount < maxRetries)
                {
                    LogDebug($"Retrying connection in {connectionRetryInterval} seconds... (Attempt {retryCount + 1}/{maxRetries})");
                    yield return new WaitForSeconds(connectionRetryInterval);
                }
            }

            if (!isConnectedToEmulator)
            {
                LogError("Failed to connect to OpenVR-InputEmulator after maximum retries. Virtual device functionality will be disabled.");
            }
        }

        private IEnumerator CreateVirtualDevices()
        {
            if (!IsConnectedToEmulator())
            {
                yield break;
            }

            LogDebug("Creating virtual devices...");

            Exception deviceCreationError = null;
            
            try
            {
                // Create HMD
                hmdDeviceId = CreateVirtualDevice((int)VirtualDeviceType.HMD, hmdSerial);
                if (hmdDeviceId != uint.MaxValue)
                {
                    PublishVirtualDevice(hmdDeviceId);
                    LogDebug($"Created virtual HMD with ID: {hmdDeviceId}");
                }
            }
            catch (Exception e)
            {
                deviceCreationError = e;
                LogError($"Error creating HMD: {e.Message}");
            }

            yield return new WaitForSeconds(0.1f);

            try
            {
                // Create left controller
                leftControllerDeviceId = CreateVirtualDevice((int)VirtualDeviceType.Controller, leftControllerSerial);
                if (leftControllerDeviceId != uint.MaxValue)
                {
                    PublishVirtualDevice(leftControllerDeviceId);
                    LogDebug($"Created virtual left controller with ID: {leftControllerDeviceId}");
                }
            }
            catch (Exception e)
            {
                deviceCreationError = e;
                LogError($"Error creating left controller: {e.Message}");
            }

            yield return new WaitForSeconds(0.1f);

            try
            {
                // Create right controller
                rightControllerDeviceId = CreateVirtualDevice((int)VirtualDeviceType.Controller, rightControllerSerial);
                if (rightControllerDeviceId != uint.MaxValue)
                {
                    PublishVirtualDevice(rightControllerDeviceId);
                    LogDebug($"Created virtual right controller with ID: {rightControllerDeviceId}");
                }
            }
            catch (Exception e)
            {
                deviceCreationError = e;
                LogError($"Error creating right controller: {e.Message}");
            }

            devicesCreated = (hmdDeviceId != uint.MaxValue || 
                            leftControllerDeviceId != uint.MaxValue || 
                            rightControllerDeviceId != uint.MaxValue);

            if (devicesCreated)
            {
                LogDebug("Virtual devices created successfully");
                OnVirtualDevicesCreated?.Invoke();
            }
            else
            {
                LogError("Failed to create any virtual devices");
            }
        }

        private void Cleanup()
        {
            if (devicesCreated)
            {
                LogDebug("Cleaning up virtual devices...");

                try
                {
                    if (hmdDeviceId != uint.MaxValue)
                    {
                        RemoveVirtualDevice(hmdDeviceId);
                        hmdDeviceId = uint.MaxValue;
                    }

                    if (leftControllerDeviceId != uint.MaxValue)
                    {
                        RemoveVirtualDevice(leftControllerDeviceId);
                        leftControllerDeviceId = uint.MaxValue;
                    }

                    if (rightControllerDeviceId != uint.MaxValue)
                    {
                        RemoveVirtualDevice(rightControllerDeviceId);
                        rightControllerDeviceId = uint.MaxValue;
                    }

                    devicesCreated = false;
                    OnVirtualDevicesDestroyed?.Invoke();
                }
                catch (Exception e)
                {
                    LogError($"Error during cleanup: {e.Message}");
                }
            }

            if (isInitialized)
            {
                try
                {
                    ShutdownEmulator();
                }
                catch (Exception e)
                {
                    LogError($"Error shutting down emulator: {e.Message}");
                }

                isConnectedToEmulator = false;
                isInitialized = false;
                OnDisconnectedFromEmulator?.Invoke();
            }
        }

        private VirtualDevicePose ConvertUnityPoseToVirtual(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity)
        {
            return new VirtualDevicePose
            {
                poseTimeOffset = 0.0,
                posX = position.x,
                posY = position.y,
                posZ = -position.z, // Unity uses left-handed, OpenVR uses right-handed
                rotX = -rotation.x,
                rotY = -rotation.y,
                rotZ = rotation.z,
                rotW = rotation.w,
                velX = velocity.x,
                velY = velocity.y,
                velZ = -velocity.z,
                angVelX = -angularVelocity.x,
                angVelY = -angularVelocity.y,
                angVelZ = angularVelocity.z,
                poseIsValid = true,
                deviceIsConnected = true,
                trackingResult = 200 // TrackingResult_Running_OK
            };
        }

        private void LogDebug(string message)
        {
            if (enableDebugLogging)
            {
                Debug.Log($"[VirtualDevicePoseManager] {message}");
            }
        }

        private void LogError(string message)
        {
            Debug.LogError($"[VirtualDevicePoseManager] {message}");
        }

        #endregion

        #region Integration with PoseReplayManager

        private void OnEnable()
        {
            // Subscribe to PoseReplayManager events if available
            if (poseReplayManager != null)
            {
                // We'll add event subscription here once we modify PoseReplayManager
            }
        }

        private void OnDisable()
        {
            // Unsubscribe from events
            if (poseReplayManager != null)
            {
                // We'll add event unsubscription here once we modify PoseReplayManager
            }
        }

        #endregion
    }
}
