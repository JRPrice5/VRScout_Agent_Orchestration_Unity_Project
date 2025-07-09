using UnityEngine;
using CLOVR.VRInputEmulator;
using System.Collections;
using System;
using Valve.VR;

namespace CLOVR
{
    /// <summary>
    /// Test script for creating and controlling virtual VR devices
    /// </summary>
    public class VirtualDeviceTest : MonoBehaviour
    {
        [SerializeField]
        private Transform deviceTransform;
        
        [SerializeField]
        private VRInputEmulatorInterface.VirtualDeviceType deviceType = VRInputEmulatorInterface.VirtualDeviceType.Controller;
        
        private VirtualDevicePoseManager poseManager;
        private uint hmdDeviceId = uint.MaxValue;
        private uint controllerDeviceId = uint.MaxValue;
        private bool hmdCreated = false;
        private bool controllerCreated = false;
        
        // Rate limiting
        [SerializeField]
        private float updateRate = 90f; // Update rate in Hz (90Hz is typical for VR)
        private float updateInterval;
        private float lastUpdateTime;
        
        // Performance optimization
        [SerializeField]
        private bool enableAdaptiveRateLimiting = true;
        [SerializeField]
        private float minUpdateRate = 30f; // Minimum update rate when not moving
        private Vector3 lastPosition;
        private Quaternion lastRotation;
        private float movementThreshold = 0.001f; // Minimum movement to trigger full rate update
        
        // GPU optimization settings
        [SerializeField]
        private bool limitFrameRate = true;
        [SerializeField]
        private int targetFrameRate = 90;
        [SerializeField]
        private bool useVSync = true;
        [SerializeField]
        private bool reduceRenderingWhenIdle = true;
        private float idleRenderInterval = 0.1f; // Render at 10fps when idle
        private float lastRenderTime;

        private void Start()
        {
            // Calculate update interval from rate
            updateInterval = 1f / updateRate;
            lastUpdateTime = Time.time;
            lastRenderTime = Time.time;
            
            // Initialize position and rotation tracking
            if (deviceTransform != null)
            {
                lastPosition = deviceTransform.position;
                lastRotation = deviceTransform.rotation;
            }
            
            // Apply GPU optimization settings
            if (limitFrameRate)
            {
                QualitySettings.vSyncCount = useVSync ? 1 : 0;
                Application.targetFrameRate = targetFrameRate;
            }
            
            // Start the coroutine for reduced rendering when idle
            if (reduceRenderingWhenIdle)
            {
                StartCoroutine(MonitorGPUUsage());
            }
            
            // Get or create the pose manager
            poseManager = GetComponent<VirtualDevicePoseManager>();
            if (poseManager == null)
            {
                poseManager = gameObject.AddComponent<VirtualDevicePoseManager>();
            }
            
            // Initialize connection
            if (poseManager.InitializeEmulatorConnection())
            {
                Debug.Log("Successfully connected to VR Input Emulator");
                
                // Check if we're still connected (double-check)
                if (poseManager.IsConnectedToEmulator())
                {
                    Debug.Log("Connection verified. Creating virtual device...");
                    
                    // First create a virtual HMD (required by SteamVR)
                    hmdDeviceId = poseManager.CreateVirtualDevice(VRInputEmulatorInterface.VirtualDeviceType.HMD);
                    hmdCreated = (hmdDeviceId != uint.MaxValue);
                    
                    if (hmdCreated)
                    {
                        Debug.Log($"Created virtual HMD with ID: {hmdDeviceId}");
                        
                        // Set all required HMD properties before publishing
                        if (SetRequiredHmdProperties(hmdDeviceId))
                        {
                            // Publish the HMD to make it visible to OpenVR
                            if (poseManager.PublishVirtualDevice(hmdDeviceId))
                            {
                                Debug.Log("Successfully published virtual HMD");
                                hmdCreated = true;
                                
                                // Start the compositor listener for the HMD
                                // This is critical for SteamVR to recognize frame submissions
                                if (poseManager.StartCompositorListener(hmdDeviceId))
                                {
                                    Debug.Log("Successfully started compositor listener for HMD");
                                    
                                    // Create a virtual controller
                                    controllerDeviceId = poseManager.CreateVirtualDevice(VRInputEmulatorInterface.VirtualDeviceType.Controller);
                                    controllerCreated = (controllerDeviceId != uint.MaxValue);
                                    
                                    if (controllerCreated)
                                    {
                                        Debug.Log($"Created virtual Controller with ID: {controllerDeviceId}");
                                        
                                        // Set all required controller properties before publishing
                                        if (SetRequiredDeviceProperties(controllerDeviceId))
                                        {
                                            // Publish the controller to make it visible to OpenVR
                                            if (poseManager.PublishVirtualDevice(controllerDeviceId))
                                            {
                                                Debug.Log($"Published virtual Controller with ID: {controllerDeviceId}");
                                            }
                                            else
                                            {
                                                Debug.LogError("Failed to publish virtual Controller");
                                            }
                                           }
                                        else
                                        {
                                            Debug.LogError("Failed to set required controller properties");
                                        }
                                    }
                                    else
                                    {
                                        Debug.LogError("Failed to create virtual Controller");
                                    }
                                }
                                else
                                {
                                    Debug.LogError("Failed to publish virtual HMD");
                                }
                            }
                            else
                                {
                                Debug.LogError("Failed to set required HMD properties");
                            }
                        }
                        else
                        {
                            Debug.LogError($"Failed to create virtual HMD. Error: {VRInputEmulatorInterface.GetLastError()}");
                        }
                    }
                    else
                    {
                        Debug.LogError($"Failed to create virtual HMD. Error: {VRInputEmulatorInterface.GetLastError()}");
                    }
                }
                else
                {
                    Debug.LogError("Connection check failed. VR Input Emulator service may not be running.");
                }
            }
            else
            {
                Debug.LogError($"Failed to connect to VR Input Emulator. Error: {VRInputEmulatorInterface.GetLastError()}");
            }
        }

        private void Update()
        {
            // Only update if we have valid devices and transform
            if ((!hmdCreated && !controllerCreated) || deviceTransform == null)
            {
                return;
            }
            
            // If we're using reduced rendering when idle, only render at the specified interval
            if (reduceRenderingWhenIdle)
            {
                bool isMoving = false;
                
                if (deviceTransform != null)
                {
                    Vector3 position = deviceTransform.position;
                    Quaternion rotation = deviceTransform.rotation;
                    
                    isMoving = Vector3.Distance(position, lastPosition) > movementThreshold ||
                               Quaternion.Angle(rotation, lastRotation) > 0.5f;
                }
                
                // If not moving and we've rendered recently, skip this frame
                if (!isMoving && Time.time - lastRenderTime < idleRenderInterval)
                {
                    return;
                }
                
                // Update the last render time
                lastRenderTime = Time.time;
            }
            
            // Update the device poses
            if (Time.time - lastUpdateTime >= updateInterval)
            {
                // Get the current position and rotation
                Vector3 position = deviceTransform.position;
                Quaternion rotation = deviceTransform.rotation;
                
                // Calculate velocity and angular velocity
                Vector3 velocity = Vector3.zero;
                Vector3 angularVelocity = Vector3.zero;
                
                if (Time.deltaTime > 0)
                {
                    velocity = (position - lastPosition) / Time.deltaTime;
                    
                    // Calculate angular velocity (simplified)
                    Quaternion deltaRotation = rotation * Quaternion.Inverse(lastRotation);
                    float angle;
                    Vector3 axis;
                    deltaRotation.ToAngleAxis(out angle, out axis);
                    
                    // Convert from degrees to radians
                    angle *= Mathf.Deg2Rad;
                    
                    // Adjust for the case where the angle is very small
                    if (!float.IsNaN(angle) && !float.IsInfinity(angle))
                    {
                        angularVelocity = axis * angle / Time.deltaTime;
                    }
                }
                
                // Update both device poses
                if (hmdCreated)
                {
                    // For HMD, position it slightly above the controller
                    Vector3 hmdPosition = position + new Vector3(0, 0.15f, 0);
                    poseManager.UpdateVirtualDevicePose(VRInputEmulatorInterface.VirtualDeviceType.HMD, hmdPosition, rotation, velocity, angularVelocity);
                    
                    // Keep HMD active to prevent standby
                    KeepHmdActive(hmdDeviceId);
                }
                
                if (controllerCreated)
                {
                    poseManager.UpdateVirtualDevicePose(VRInputEmulatorInterface.VirtualDeviceType.Controller, position, rotation, velocity, angularVelocity);
                }
                
                // Log update attempt
                if (Time.frameCount % 300 == 0)
                {
                    Debug.Log($"Updating pose at time {Time.time}, position: {position}, rotation: {rotation.eulerAngles}");
                }
                
                // Cache the current transform data for next comparison
                lastPosition = position;
                lastRotation = rotation;
                
                // Update the timestamp for rate limiting
                lastUpdateTime = Time.time;
            }
        }

        private void OnDestroy()
        {
            // Clean up when the script is destroyed
            if (poseManager != null && (hmdCreated || controllerCreated))
            {
                poseManager.CleanupVirtualDevices();
            }
            
            // Reset application settings
            QualitySettings.vSyncCount = 1; // Default VSync
            Application.targetFrameRate = -1; // Default frame rate
        }
        
        /// <summary>
        /// Keeps the HMD active and prevents it from going to standby
        /// </summary>
        /// <param name="deviceId">The HMD device ID</param>
        private void KeepHmdActive(uint deviceId)
        {
            try
            {
                // Create a fresh pose to ensure it's active
                VRInputEmulatorInterface.VirtualDevicePose pose = new VRInputEmulatorInterface.VirtualDevicePose();
                
                // Force the device to stay active with explicit values
                pose.deviceIsConnected = true;
                pose.poseIsValid = true;
                pose.trackingResult = 1; // TrackingResult_Running_OK
                
                // Set current position (head height)
                pose.posX = 0.0;
                pose.posY = 1.6;
                pose.posZ = 0.0;
                
                // Identity quaternion
                pose.rotX = 0.0;
                pose.rotY = 0.0;
                pose.rotZ = 0.0;
                pose.rotW = 1.0;
                
                // Zero velocities
                pose.velX = 0.0;
                pose.velY = 0.0;
                pose.velZ = 0.0;
                pose.angVelX = 0.0;
                pose.angVelY = 0.0;
                pose.angVelZ = 0.0;
                
                // Set time offset to current time
                pose.poseTimeOffset = 0.0;
                
                // Force update the pose to keep it active
                VRInputEmulatorInterface.UpdatePose(deviceId, ref pose);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Error keeping HMD active: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Sets all the required device properties for the virtual HMD
        /// </summary>
        /// <param name="deviceId">The device ID to set properties for</param>
        /// <returns>True if all properties were set successfully</returns>
        private bool SetRequiredHmdProperties(uint deviceId)
        {
            try
            {
                bool success = true;
                
                // String properties
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1000, "CLOVR_Virtual_HMD"); // Prop_TrackingSystemName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1001, "1.0.0"); // Prop_ModelNumber_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1002, "CLOVR Virtual HMD"); // Prop_SerialNumber_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1003, "CLOVR"); // Prop_RenderModelName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1005, "CLOVR"); // Prop_ManufacturerName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1037, "vr_hmd"); // Prop_InputProfilePath_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1054, "CLOVR_Virtual_HMD"); // Prop_ActualTrackingSystemName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1010, false); // Prop_DeviceIsWireless_Bool
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1011, false); // Prop_DeviceIsCharging_Bool
                success &= VRInputEmulatorInterface.SetDevicePropertyFloat(deviceId, 1012, 1.0f); // Prop_DeviceBatteryPercentage_Float
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 2000, true); // Prop_ReportsTimeSinceVSync_Bool
                success &= VRInputEmulatorInterface.SetDevicePropertyFloat(deviceId, 2001, 0.102f); // Prop_SecondsFromVsyncToPhotons_Float
                success &= VRInputEmulatorInterface.SetDevicePropertyFloat(deviceId, 2002, 90.0f); // Prop_DisplayFrequency_Float

                // Set the device connection status and wake it from standby
                VRInputEmulatorInterface.VirtualDevicePose pose = new VRInputEmulatorInterface.VirtualDevicePose();

                // Initialize the pose with proper tracking state
                pose.deviceIsConnected = true;
                pose.poseIsValid = true;
                pose.trackingResult = 1; // TrackingResult_Running_OK

                // Set initial position and orientation (identity)
                pose.posX = 0.0;
                pose.posY = 1.6; // Head height
                pose.posZ = 0.0;

                // Identity quaternion (w=1, x=y=z=0)
                pose.rotX = 0.0;
                pose.rotY = 0.0;
                pose.rotZ = 0.0;
                pose.rotW = 1.0;

                // Set velocities to zero initially
                pose.velX = 0.0;
                pose.velY = 0.0;
                pose.velZ = 0.0;
                pose.angVelX = 0.0;
                pose.angVelY = 0.0;
                pose.angVelZ = 0.0;

                // Update the pose to activate the device
                success &= VRInputEmulatorInterface.UpdatePose(deviceId, ref pose);

                if (success)
                {
                    Debug.Log("Successfully activated HMD and set initial pose");
                }
                else
                {
                    Debug.LogError("Failed to activate HMD pose");
                }

                if (success)
                {
                    Debug.Log("Successfully set all HMD properties");
                }
                else
                {
                    Debug.LogError("Failed to set one or more HMD properties");
                }

                return success;
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Error setting HMD properties: {ex.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Sets all the required device properties for the virtual controller
        /// </summary>
        /// <param name="deviceId">The device ID to set properties for</param>
        /// <returns>True if all properties were set successfully</returns>
        private bool SetRequiredDeviceProperties(uint deviceId)
        {
            try
            {
                Debug.Log("Setting controller device properties...");
                bool success = true;

                // Minimal essential properties for Vive-style controller
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1000, "lighthouse"); // Prop_TrackingSystemName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1001, "Vive Controller MV"); // Prop_ModelNumber_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1003, "vr_controller_vive_1_5"); // Prop_RenderModelName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1004, false); // Prop_WillDriftInYaw_Bool
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1005, "HTC"); // Prop_ManufacturerName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1006, "1465809478 htcvrsoftware@firmware-win32 2016-06-13 FPGA 1.6/0/0 VRC 1465809477 Radio 1466630404"); // Prop_FirmwareVersion_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1007, "product 129 rev 1.5.0 lot 2000/0/0 0"); // Prop_HardwareRevision_String
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1010, true); // Prop_DeviceIsWireless_Bool

                // Uint64 properties
                success &= VRInputEmulatorInterface.SetDevicePropertyUint64(deviceId, 1017, 2164327680); // Prop_HardwareRevision_Uint64
                success &= VRInputEmulatorInterface.SetDevicePropertyUint64(deviceId, 1018, 1465809478); // Prop_FirmwareVersion_Uint64
                success &= VRInputEmulatorInterface.SetDevicePropertyUint64(deviceId, 3001, 12884901895); // Prop_SupportedButtons_Uint64

                // Int32 properties
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 1029, 2); // Prop_DeviceClass_Int32 = Controller (2)
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3002, 1); // Prop_Axis0Type_Int32 = Trackpad
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3003, 3); // Prop_Axis1Type_Int32 = Trigger
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3004, 0); // Prop_Axis2Type_Int32 = None
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3005, 0); // Prop_Axis3Type_Int32 = None
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3006, 0); // Prop_Axis4Type_Int32 = None
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 3007, 0); // Prop_ControllerRoleHint_Int32

                // Icon properties
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5000, "icons");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5001, "{htc}controller_status_off.png");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5002, "{htc}controller_status_searching.gif");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5003, "{htc}controller_status_searching_alert.gif");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5004, "{htc}controller_status_ready.png");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5005, "{htc}controller_status_ready_alert.png");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5006, "{htc}controller_status_error.png");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5007, "{htc}controller_status_standby.png");
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 5008, "{htc}controller_status_ready_low.png");

                // Set the device connection status
                VRInputEmulatorInterface.VirtualDevicePose pose = new VRInputEmulatorInterface.VirtualDevicePose();
                if (VRInputEmulatorInterface.GetDevicePose(deviceId, ref pose))
                {
                    pose.deviceIsConnected = true;
                    pose.poseIsValid = true;
                    success &= VRInputEmulatorInterface.UpdatePose(deviceId, ref pose);
                }
                else
                {
                    Debug.LogError("Failed to get device pose");
                    success = false;
                }

                if (success)
                {
                    Debug.Log("Successfully set all device properties");
                }
                else
                {
                    Debug.LogError("Failed to set one or more device properties");
                }

                return success;
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Error setting device properties: {ex.Message}");
                return false;
            }
        }

        private bool SetSimpleControllerProperties(uint deviceId)
        {
            try
            {
                bool success = true;

                // Minimal required properties for a generic controller
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1000, "generic"); // Prop_TrackingSystemName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1001, "Simple Controller"); // Prop_ModelNumber_String
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1003, "vr_controller_generic"); // Prop_RenderModelName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1004, false); // Prop_WillDriftInYaw_Bool
                success &= VRInputEmulatorInterface.SetDevicePropertyString(deviceId, 1005, "Virtual"); // Prop_ManufacturerName_String
                success &= VRInputEmulatorInterface.SetDevicePropertyBool(deviceId, 1010, true); // Prop_DeviceIsWireless_Bool

                // Device class: Controller (2)
                success &= VRInputEmulatorInterface.SetDeviceProperty(deviceId, 1029, 2); // Prop_DeviceClass_Int32

                // Supported buttons (optional, but recommended for input mapping)
                success &= VRInputEmulatorInterface.SetDevicePropertyUint64(deviceId, 3001, 0xFFFFFFFF); // Prop_SupportedButtons_Uint64

                // Set the device connection status
                VRInputEmulatorInterface.VirtualDevicePose pose = new VRInputEmulatorInterface.VirtualDevicePose();
                if (VRInputEmulatorInterface.GetDevicePose(deviceId, ref pose))
                {
                    pose.deviceIsConnected = true;
                    pose.poseIsValid = true;
                    success &= VRInputEmulatorInterface.UpdatePose(deviceId, ref pose);
                }
                else
                {
                    Debug.LogError("Failed to get device pose");
                    success = false;
                }

                if (success)
                    Debug.Log("Successfully set simple controller properties");
                else
                    Debug.LogError("Failed to set simple controller properties");

                return success;
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Error setting simple controller properties: {ex.Message}");
                return false;
            }
        }
        
        // Coroutine to monitor GPU usage and adjust rendering settings accordingly
        private IEnumerator MonitorGPUUsage()
        {
            while (true)
            {
                // Check if there's significant movement
                bool isMoving = false;
                
                if (deviceTransform != null)
                {
                    Vector3 currentPosition = deviceTransform.position;
                    Quaternion currentRotation = deviceTransform.rotation;
                    
                    isMoving = Vector3.Distance(currentPosition, lastPosition) > movementThreshold ||
                               Quaternion.Angle(currentRotation, lastRotation) > 0.5f;
                }
                
                // Adjust frame rate based on movement
                if (limitFrameRate)
                {
                    if (isMoving)
                    {
                        // When moving, use the target frame rate
                        Application.targetFrameRate = targetFrameRate;
                    }
                    else
                    {
                        // When idle, reduce the frame rate to save GPU resources
                        Application.targetFrameRate = Mathf.Min(30, targetFrameRate / 3);
                    }
                }
                
                // Wait before checking again
                yield return new WaitForSeconds(0.5f);
            }
        }
    }
}
