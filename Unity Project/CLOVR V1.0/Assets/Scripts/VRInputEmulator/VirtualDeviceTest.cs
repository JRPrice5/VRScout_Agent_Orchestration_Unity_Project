using UnityEngine;
using CLOVR.VRInputEmulator;
using System.Collections;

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
        private uint deviceId = uint.MaxValue;
        private bool deviceCreated = false;
        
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
                    
                    // Create the virtual device
                    deviceId = poseManager.CreateVirtualDevice(deviceType);
                    deviceCreated = (deviceId != uint.MaxValue);
                    
                    if (deviceCreated)
                    {
                        Debug.Log($"Created virtual {deviceType} with ID: {deviceId}");
                    }
                    else
                    {
                        Debug.LogError($"Failed to create virtual {deviceType}. Error: {VRInputEmulatorInterface.GetLastError()}");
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
            // Check if deviceTransform is assigned
            if (deviceTransform == null)
            {
                if (Time.frameCount % 300 == 0)
                {
                    Debug.LogError("deviceTransform is not assigned! Please assign a Transform in the Inspector.");
                }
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
            
            // Update the device pose if it was created successfully, but only at the specified rate
            if (deviceCreated && deviceTransform != null)
            {
                // Get current position and rotation
                Vector3 position = deviceTransform.position;
                Quaternion rotation = deviceTransform.rotation;
                
                // Determine if we need to update based on our rate limiting
                float currentInterval = updateInterval;
                
                // Apply adaptive rate limiting if enabled
                if (enableAdaptiveRateLimiting)
                {
                    // Check if there's significant movement
                    bool hasSignificantMovement = 
                        Vector3.Distance(position, lastPosition) > movementThreshold ||
                        Quaternion.Angle(rotation, lastRotation) > 0.5f;
                    
                    // Use slower update rate when not moving much
                    if (!hasSignificantMovement && minUpdateRate < updateRate)
                    {
                        currentInterval = 1f / minUpdateRate;
                    }
                }
                
                // Check if it's time to update based on our rate limiting
                if (Time.time - lastUpdateTime >= currentInterval)
                {
                    // Log update attempt
                    if (Time.frameCount % 300 == 0)
                    {
                        Debug.Log($"Updating pose at time {Time.time}, position: {position}, rotation: {rotation.eulerAngles}");
                    }
                    
                    // Cache the current transform data for next comparison
                    lastPosition = position;
                    lastRotation = rotation;
                    
                    // Get velocity (could be calculated from position changes over time for more accuracy)
                    Vector3 velocity = deviceTransform.GetComponent<Rigidbody>()?.velocity ?? Vector3.zero;
                    Vector3 angularVelocity = deviceTransform.GetComponent<Rigidbody>()?.angularVelocity ?? Vector3.zero;
                    
                    // Update the pose
                    bool success = poseManager.UpdateVirtualDevicePose(deviceType, position, rotation, velocity, angularVelocity);
                    
                    // Update the timestamp for rate limiting
                    lastUpdateTime = Time.time;
                    
                    if (success)
                    {
                        if (Time.frameCount % 300 == 0)
                        {
                            Debug.Log($"Successfully updated virtual device pose");
                        }
                    }
                    else
                    {
                        // Only log occasionally to avoid spamming the console
                        if (Time.frameCount % 300 == 0)
                        {
                            Debug.LogWarning("Failed to update virtual device pose: " + VRInputEmulatorInterface.GetLastError());
                        }
                    }
                }
            }
        }

        private void OnDestroy()
        {
            // Clean up when the script is destroyed
            if (poseManager != null)
            {
                poseManager.CleanupVirtualDevices();
            }
            
            // Reset application settings
            QualitySettings.vSyncCount = 1; // Default VSync
            Application.targetFrameRate = -1; // Default frame rate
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
