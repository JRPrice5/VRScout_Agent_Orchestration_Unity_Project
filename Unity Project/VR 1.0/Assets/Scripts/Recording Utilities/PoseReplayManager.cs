using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System.IO;
using System;
using System.Globalization;
using Valve.VR;

namespace XRT_OVR_Grabber
{
    /// <summary>
    /// Manages the replay of recorded pose data from CSV files
    /// </summary>
    public class PoseReplayManager : MonoBehaviour
    {
        [SerializeField]
        public string csvFilePath;

        [SerializeField]
        public bool isReplaying = false;

        [SerializeField]
        public float replaySpeed = 1.0f;

        [SerializeField]
        public bool loopReplay = false;

        [SerializeField]
        public int maxFrameRate = 60;

        // List to store all pose data from the CSV
        private List<PoseReplayFrame> poseFrames = new List<PoseReplayFrame>();
        
        // Current frame index during replay
        private int currentFrameIndex = 0;
        
        // Time tracking for replay
        private float replayStartTime = 0f;
        
        [SerializeField]
        [Tooltip("Current replay time in seconds. Can be adjusted to seek to specific points in the replay.")]
        [Range(0f, 3600f)] // Assuming max 1 hour of replay
        public float currentReplayTime = 0f;
        
        // Reference to SteamVR objects that will be controlled during replay
        [SerializeField]
        private GameObject hmdObject;
        
        [SerializeField]
        private GameObject leftControllerObject;
        
        [SerializeField]
        private GameObject rightControllerObject;

        // Reference to OpenVRDeviceController for OpenVR-InputEmulator integration
        [SerializeField]
        private OpenVRDeviceController openVRDeviceController;

        // Events
        public UnityEngine.Events.UnityEvent OnReplayComplete;
        public UnityEngine.Events.UnityEvent<PoseReplayFrame> OnPoseFrameApplied;
        
        // Events for controller button state changes
        public UnityEngine.Events.UnityEvent<bool> OnLeftTriggerStateChanged;
        public UnityEngine.Events.UnityEvent<bool> OnLeftGripStateChanged;
        public UnityEngine.Events.UnityEvent<bool> OnRightTriggerStateChanged;
        public UnityEngine.Events.UnityEvent<bool> OnRightGripStateChanged;
        
        // Picture frame replay properties
        [SerializeField]
        [Tooltip("Directory containing picture frames captured during recording")]
        public string pictureFrameDirectory;
        
        [SerializeField]
        [Tooltip("UI RawImage component to display the picture frames")]
        public RawImage pictureFrameDisplay;

        [SerializeField]
        private bool flipForThreeDView = true;
        
        // Current displayed picture timestamp
        private string currentPictureTimestamp = "";
        
        // Current displayed texture (for cleanup)
        private Texture2D currentTexture = null;
        
        // Timestamp offset for picture matching (in seconds)
        private float pictureTimestampOffset = 0f;
        
        // Picture base date
        private DateTime pictureBaseDate = DateTime.Now.Date;
        
        // Current button states
        private bool currentLeftTriggerState = false;
        private bool currentLeftGripState = false;
        private bool currentRightTriggerState = false;
        private bool currentRightGripState = false;

        // Start is called before the first frame update
        void Start()
        {
            // Apply frame rate limit if specified
            if (maxFrameRate > 0)
            {
                Application.targetFrameRate = maxFrameRate;
                Debug.Log($"Frame rate limited to {maxFrameRate} FPS");
            }
            // load pose data from csv file
            LoadPoseData(csvFilePath);
            
            // Calculate picture timestamp offset if picture directory is set
            if (!string.IsNullOrEmpty(pictureFrameDirectory) && Directory.Exists(pictureFrameDirectory))
            {
                CalculatePictureTimestampOffset();
            }
        }

        /// <summary>
        /// Loads pose data from a CSV file
        /// </summary>
        /// <param name="filePath">Path to the CSV file</param>
        /// <returns>True if loading was successful</returns>
        public bool LoadPoseData(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                Debug.LogError("Invalid CSV file path: " + filePath);
                return false;
            }

            csvFilePath = filePath;
            poseFrames.Clear();
            currentFrameIndex = 0;

            try
            {
                // Read all lines from the CSV file
                string[] lines = File.ReadAllLines(filePath);
                
                if (lines.Length < 2)
                {
                    Debug.LogError("CSV file is empty or contains only headers");
                    return false;
                }

                // Parse header to determine column indices
                string[] headers = lines[0].Split(',');
                Dictionary<string, int> columnIndices = ParseHeaderIndices(headers);
                
                // Parse each data line
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        PoseReplayFrame frame = ParsePoseFrame(line, columnIndices);
                        if (frame != null)
                        {
                            poseFrames.Add(frame);
                        }
                    }
                }
                
                // Debug the first few timestamps before normalization
                if (poseFrames.Count > 0)
                {   
                    // Check if all timestamps are the same
                    bool allSame = true;
                    float firstTime = poseFrames[0].timeStamp;
                    for (int i = 1; i < poseFrames.Count; i++)
                    {
                        if (Math.Abs(poseFrames[i].timeStamp - firstTime) > 0.0001f)
                        {
                            allSame = false;
                            break;
                        }
                    }
                    
                    if (allSame)
                    {
                        Debug.LogWarning("All timestamps appear to be identical! Generating artificial timestamps.");
                        // Create artificial timestamps (30 fps)
                        float frameTime = 1.0f / 30.0f;
                        for (int i = 0; i < poseFrames.Count; i++)
                        {
                            poseFrames[i].timeStamp = i * frameTime;
                        }
                    }
                    else
                    {
                        // Normalize timestamps to start from 0
                        float firstTimestamp = poseFrames[0].timeStamp;
                        for (int i = 0; i < poseFrames.Count; i++)
                        {
                            poseFrames[i].timeStamp -= firstTimestamp;
                        }
                    }
                    
                    Debug.Log($"Normalized timestamps. First: {poseFrames[0].timeStamp}, Last: {poseFrames[poseFrames.Count-1].timeStamp}");
                }

                // Update the Range attribute for currentReplayTime based on the actual duration
                if (poseFrames.Count > 0)
                {
                    float maxDuration = poseFrames[poseFrames.Count - 1].timeStamp;
                    // Use reflection to update the Range attribute at runtime
                    var field = this.GetType().GetField("currentReplayTime", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    var rangeAttribute = field.GetCustomAttributes(typeof(RangeAttribute), true)[0] as RangeAttribute;
                    
                    // Create a new RangeAttribute with the updated max value
                    System.Reflection.FieldInfo minMaxField = typeof(RangeAttribute).GetField("max", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (minMaxField != null)
                    {
                        minMaxField.SetValue(rangeAttribute, maxDuration);
                        Debug.Log($"Updated replay time slider range to [0, {maxDuration:F2}] seconds");
                    }
                }
                
                Debug.Log($"Successfully loaded {poseFrames.Count} pose frames from {filePath}");
                return poseFrames.Count > 0;
            }
            catch (Exception e)
            {
                Debug.LogError($"Error loading pose data: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Parses the header row to find column indices for different data points
        /// </summary>
        /// <remarks>
        /// Expected headers include: frame, time, hmd_pos_x, hmd_pos_y, hmd_pos_z, etc.
        /// Also supports: righthand_trigger_state_changed, righthand_grip_state_changed, lefthand_trigger_state_changed, lefthand_grip_state_changed
        /// </remarks>
        private Dictionary<string, int> ParseHeaderIndices(string[] headers)
        {
            Dictionary<string, int> indices = new Dictionary<string, int>();
            
            for (int i = 0; i < headers.Length; i++)
            {
                string header = headers[i].Trim().ToLower();
                
                // Store the index for each relevant column
                if (header.Contains("frame"))
                    indices["frame"] = i;
                else if (header.Contains("time"))
                {
                    indices["time"] = i;
                    Debug.Log($"Found timestamp column at index {i} with header '{header}'");
                }
                else if (header.Contains("hmd") && header.Contains("position_x"))
                    indices["hmd_pos_x"] = i;
                else if (header.Contains("hmd") && header.Contains("position_y"))
                    indices["hmd_pos_y"] = i;
                else if (header.Contains("hmd") && header.Contains("position_z"))
                    indices["hmd_pos_z"] = i;
                else if (header.Contains("hmd") && header.Contains("rotation_x"))
                    indices["hmd_rot_x"] = i;
                else if (header.Contains("hmd") && header.Contains("rotation_y"))
                    indices["hmd_rot_y"] = i;
                else if (header.Contains("hmd") && header.Contains("rotation_z"))
                    indices["hmd_rot_z"] = i;
                else if (header.Contains("hmd") && header.Contains("rotation_w"))
                    indices["hmd_rot_w"] = i;
                else if (header.Contains("left") && header.Contains("position_x"))
                    indices["left_pos_x"] = i;
                else if (header.Contains("left") && header.Contains("position_y"))
                    indices["left_pos_y"] = i;
                else if (header.Contains("left") && header.Contains("position_z"))
                    indices["left_pos_z"] = i;
                else if (header.Contains("left") && header.Contains("rotation_x"))
                    indices["left_rot_x"] = i;
                else if (header.Contains("left") && header.Contains("rotation_y"))
                    indices["left_rot_y"] = i;
                else if (header.Contains("left") && header.Contains("rotation_z"))
                    indices["left_rot_z"] = i;
                else if (header.Contains("left") && header.Contains("rotation_w"))
                    indices["left_rot_w"] = i;
                else if (header.Contains("right") && header.Contains("position_x"))
                    indices["right_pos_x"] = i;
                else if (header.Contains("right") && header.Contains("position_y"))
                    indices["right_pos_y"] = i;
                else if (header.Contains("right") && header.Contains("position_z"))
                    indices["right_pos_z"] = i;
                else if (header.Contains("right") && header.Contains("rotation_x"))
                    indices["right_rot_x"] = i;
                else if (header.Contains("right") && header.Contains("rotation_y"))
                    indices["right_rot_y"] = i;
                else if (header.Contains("right") && header.Contains("rotation_z"))
                    indices["right_rot_z"] = i;
                else if (header.Contains("right") && header.Contains("rotation_w"))
                    indices["right_rot_w"] = i;
                // Controller button state columns
                else if (header.Contains("righthand_trigger_state_changed"))
                    indices["right_trigger_state"] = i;
                else if (header.Contains("righthand_grip_state_changed"))
                    indices["right_grip_state"] = i;
                else if (header.Contains("lefthand_trigger_state_changed"))
                    indices["left_trigger_state"] = i;
                else if (header.Contains("lefthand_grip_state_changed"))
                    indices["left_grip_state"] = i;
            }
            
            return indices;
        }

        /// <summary>
        /// Parses a single line of CSV data into a PoseReplayFrame
        /// </summary>
        private PoseReplayFrame ParsePoseFrame(string line, Dictionary<string, int> columnIndices)
        {
            string[] values = line.Split(',');
            if (values.Length < columnIndices.Count)
            {
                return null;
            }

            PoseReplayFrame frame = new PoseReplayFrame();
            
            try
            {
                // Parse frame number and time
                if (columnIndices.ContainsKey("frame"))
                {
                    int frameIndex = columnIndices["frame"];
                    if (frameIndex < values.Length)
                    {
                        int.TryParse(values[frameIndex], out frame.frameNumber);
                    }
                    else
                    {
                        Debug.LogWarning($"Frame index {frameIndex} is out of bounds for values array with length {values.Length}");
                    }
                }
                
                // Handle both "time" and "timestamp" column names
                string timeKey = columnIndices.ContainsKey("time") ? "time" : 
                               (columnIndices.ContainsKey("timestamp") ? "timestamp" : null);
                
                if (timeKey != null)
                {
                    int timeIndex = columnIndices[timeKey];
                    if (timeIndex < values.Length)
                    {
                        string timeValue = values[timeIndex];
                        
                        bool success = float.TryParse(timeValue, out frame.timeStamp);
                        if (!success)
                        {
                            Debug.LogWarning($"Failed to parse timestamp: '{timeValue}'");
                            // Try with invariant culture
                            success = float.TryParse(timeValue, System.Globalization.NumberStyles.Float, 
                                System.Globalization.CultureInfo.InvariantCulture, out frame.timeStamp);
                            if (!success)
                            {
                                Debug.LogError($"Failed to parse timestamp even with invariant culture: '{timeValue}'");
                            }
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"Time index {timeIndex} is out of bounds for values array with length {values.Length}");
                    }
                }
                else
                {
                    Debug.LogWarning("No time or timestamp column found in CSV");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Error parsing frame number or timestamp: {e.Message}");
            }
            
            // Parse HMD data
            if (columnIndices.ContainsKey("hmd_pos_x") && 
                columnIndices.ContainsKey("hmd_pos_y") && 
                columnIndices.ContainsKey("hmd_pos_z"))
            {
                float x, y, z;
                float.TryParse(values[columnIndices["hmd_pos_x"]], out x);
                float.TryParse(values[columnIndices["hmd_pos_y"]], out y);
                float.TryParse(values[columnIndices["hmd_pos_z"]], out z);
                frame.hmdPosition = new Vector3(x, y, z);
            }
            
            if (columnIndices.ContainsKey("hmd_rot_x") && 
                columnIndices.ContainsKey("hmd_rot_y") && 
                columnIndices.ContainsKey("hmd_rot_z") && 
                columnIndices.ContainsKey("hmd_rot_w"))
            {
                float x, y, z, w;
                float.TryParse(values[columnIndices["hmd_rot_x"]], out x);
                float.TryParse(values[columnIndices["hmd_rot_y"]], out y);
                float.TryParse(values[columnIndices["hmd_rot_z"]], out z);
                float.TryParse(values[columnIndices["hmd_rot_w"]], out w);
                frame.hmdRotation = new Quaternion(x, y, z, w);
            }
            
            // Parse left controller data
            if (columnIndices.ContainsKey("left_pos_x") && 
                columnIndices.ContainsKey("left_pos_y") && 
                columnIndices.ContainsKey("left_pos_z"))
            {
                float x, y, z;
                float.TryParse(values[columnIndices["left_pos_x"]], out x);
                float.TryParse(values[columnIndices["left_pos_y"]], out y);
                float.TryParse(values[columnIndices["left_pos_z"]], out z);
                frame.leftControllerPosition = new Vector3(x, y, z);
            }
            
            if (columnIndices.ContainsKey("left_rot_x") && 
                columnIndices.ContainsKey("left_rot_y") && 
                columnIndices.ContainsKey("left_rot_z") && 
                columnIndices.ContainsKey("left_rot_w"))
            {
                float x, y, z, w;
                float.TryParse(values[columnIndices["left_rot_x"]], out x);
                float.TryParse(values[columnIndices["left_rot_y"]], out y);
                float.TryParse(values[columnIndices["left_rot_z"]], out z);
                float.TryParse(values[columnIndices["left_rot_w"]], out w);
                frame.leftControllerRotation = new Quaternion(x, y, z, w);
            }
            
            // Parse right controller data
            if (columnIndices.ContainsKey("right_pos_x") && 
                columnIndices.ContainsKey("right_pos_y") && 
                columnIndices.ContainsKey("right_pos_z"))
            {
                float x, y, z;
                float.TryParse(values[columnIndices["right_pos_x"]], out x);
                float.TryParse(values[columnIndices["right_pos_y"]], out y);
                float.TryParse(values[columnIndices["right_pos_z"]], out z);
                frame.rightControllerPosition = new Vector3(x, y, z);
            }
            
            if (columnIndices.ContainsKey("right_rot_x") && 
                columnIndices.ContainsKey("right_rot_y") && 
                columnIndices.ContainsKey("right_rot_z") && 
                columnIndices.ContainsKey("right_rot_w"))
            {
                float x, y, z, w;
                float.TryParse(values[columnIndices["right_rot_x"]], out x);
                float.TryParse(values[columnIndices["right_rot_y"]], out y);
                float.TryParse(values[columnIndices["right_rot_z"]], out z);
                float.TryParse(values[columnIndices["right_rot_w"]], out w);
                frame.rightControllerRotation = new Quaternion(x, y, z, w);
            }
            
            // Parse controller button states
            // For trigger and grip states, we look for TRUE/FALSE values that indicate state changes
            try
            {
                // Left controller button states
                if (columnIndices.ContainsKey("left_trigger_state"))
                {
                    int index = columnIndices["left_trigger_state"];
                    if (index < values.Length && !string.IsNullOrEmpty(values[index]))
                    {
                        string stateValue = values[index].Trim().ToUpper();
                        if (stateValue == "TRUE")
                            frame.leftTriggerState = true;
                        else if (stateValue == "FALSE")
                            frame.leftTriggerState = false;
                    }
                }
                
                if (columnIndices.ContainsKey("left_grip_state"))
                {
                    int index = columnIndices["left_grip_state"];
                    if (index < values.Length && !string.IsNullOrEmpty(values[index]))
                    {
                        string stateValue = values[index].Trim().ToUpper();
                        if (stateValue == "TRUE")
                            frame.leftGripState = true;
                        else if (stateValue == "FALSE")
                            frame.leftGripState = false;
                    }
                }
                
                // Right controller button states
                if (columnIndices.ContainsKey("right_trigger_state"))
                {
                    int index = columnIndices["right_trigger_state"];
                    if (index < values.Length && !string.IsNullOrEmpty(values[index]))
                    {
                        string stateValue = values[index].Trim().ToUpper();
                        if (stateValue == "TRUE")
                            frame.rightTriggerState = true;
                        else if (stateValue == "FALSE")
                            frame.rightTriggerState = false;
                    }
                }
                
                if (columnIndices.ContainsKey("right_grip_state"))
                {
                    int index = columnIndices["right_grip_state"];
                    if (index < values.Length && !string.IsNullOrEmpty(values[index]))
                    {
                        string stateValue = values[index].Trim().ToUpper();
                        if (stateValue == "TRUE")
                            frame.rightGripState = true;
                        else if (stateValue == "FALSE")
                            frame.rightGripState = false;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Error parsing controller button states: {e.Message}");
                // Continue with the frame, just without button states
            }
            
            return frame;
        }

        /// <summary>
        /// Starts replaying the loaded pose data
        /// </summary>
        public void StartReplay()
        {
            if (poseFrames.Count == 0)
            {
                Debug.LogWarning("No pose data loaded. Cannot start replay.");
                return;
            }
            // Check if OpenVR device controller is provided and connected
            if (openVRDeviceController != null && !openVRDeviceController.IsConnectedToDriver())
            {
                Debug.LogWarning("OpenVR device controller is not connected to the driver. Start replay without OpenVR device controller.");
            }
            // Create visualizers if needed
            CreateVisualizersIfNeeded();
            
            // Initialize replay state
            currentFrameIndex = 0;
            replayStartTime = Time.time;
            currentReplayTime = 0f;
            isReplaying = true;
            
            // Disable automatic updates in OpenVRDeviceController when replaying
            if (openVRDeviceController != null)
            {
                openVRDeviceController.enableAutomaticUpdates = false;
                Debug.Log("Disabled automatic updates in OpenVRDeviceController for replay");
            }
            
            // Reset button states
            ResetButtonStates();
            
            Debug.Log("Starting pose replay");
        }

        /// <summary>
        /// Stops the current replay
        /// </summary>
        public void StopReplay()
        {
            if (!isReplaying)
                return;
            
            isReplaying = false;
    
            // Re-enable automatic updates in OpenVRDeviceController when replay stops
            if (openVRDeviceController != null)
            {
                openVRDeviceController.enableAutomaticUpdates = true;
                Debug.Log("Re-enabled automatic updates in OpenVRDeviceController after replay");
            }
            
            // Reset button states
            ResetButtonStates();
            
            Debug.Log("Stopped pose replay");
        }

        /// <summary>
        /// Pauses or resumes the current replay
        /// </summary>
        public void TogglePauseReplay()
        {
            openVRDeviceController.enableAutomaticUpdates = !openVRDeviceController.enableAutomaticUpdates;
            isReplaying = !isReplaying;
            Debug.Log(isReplaying ? "Resumed pose replay" : "Paused pose replay");
        }

        /// <summary>
        /// Sets the replay speed multiplier
        /// </summary>
        public void SetReplaySpeed(float speed)
        {
            replaySpeed = Mathf.Max(0.1f, speed);
            Debug.Log($"Replay speed set to {replaySpeed}x");
        }

        /// <summary>
        /// Sets whether the replay should loop
        /// </summary>
        public void SetLoopReplay(bool loop)
        {
            loopReplay = loop;
            Debug.Log(loopReplay ? "Replay will loop" : "Replay will play once");
        }

        /// <summary>
        /// Creates a GameObject to visualize a replay device
        /// </summary>
        public GameObject CreateReplayVisualizer(string name, Color color)
        {
            GameObject visualizer = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visualizer.name = name;
            visualizer.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
            
            Renderer renderer = visualizer.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material.color = color;
            }
            
            return visualizer;
        }

        // Store the last replay time to detect changes from Inspector
        private float lastReplayTime = 0f;
        
        /// <summary>
        /// Update is called once per frame
        /// </summary>
        private void Update()
        {
            if (poseFrames.Count > 0)
            {
                // Check if currentReplayTime was manually adjusted in the Inspector
                if (!Mathf.Approximately(lastReplayTime, currentReplayTime) && 
                    !Mathf.Approximately(currentReplayTime, lastReplayTime + Time.deltaTime * replaySpeed))
                {
                    // User has manually adjusted the time, update the frame index
                    UpdateFrameIndexFromTime();
                    Debug.Log($"Replay time manually adjusted to {currentReplayTime:F2} seconds");
                }
                
                if (isReplaying)
                {
                    // Update current replay time
                    currentReplayTime += Time.deltaTime * replaySpeed;
                    
                    // Find the frame to display based on timestamp
                    while (currentFrameIndex < poseFrames.Count - 1 && 
                           poseFrames[currentFrameIndex + 1].timeStamp <= currentReplayTime)
                    {
                        currentFrameIndex++;
                    }
                    
                    // Check if replay is complete
                    if (currentFrameIndex >= poseFrames.Count - 1)
                    {
                        if (loopReplay)
                        {
                            // Loop back to the beginning
                            currentFrameIndex = 0;
                            replayStartTime = Time.time;
                            currentReplayTime = 0f;
                        }
                        else
                        {
                            // End replay
                            isReplaying = false;
                            OnReplayComplete?.Invoke();
                            Debug.Log("Replay complete");
                        }
                    }
                    else
                    {
                        // Apply the current frame's pose data
                        ApplyPoseFrame(poseFrames[currentFrameIndex]);
                    }
                }
                
                // Store current replay time for comparison in next frame
                lastReplayTime = currentReplayTime;
            }
        }

        /// <summary>
        /// Applies a pose frame to the tracked objects
        /// </summary>
        private void ApplyPoseFrame(PoseReplayFrame frame)
        {
            // Apply HMD pose
            if (hmdObject != null)
            {
                hmdObject.transform.position = frame.hmdPosition;
                hmdObject.transform.rotation = frame.hmdRotation;
            }
            
            // Apply left controller pose
            if (leftControllerObject != null)
            {
                leftControllerObject.transform.position = frame.leftControllerPosition;
                leftControllerObject.transform.rotation = frame.leftControllerRotation;
            }
            
            // Apply right controller pose
            if (rightControllerObject != null)
            {
                rightControllerObject.transform.position = frame.rightControllerPosition;
                rightControllerObject.transform.rotation = frame.rightControllerRotation;
            }
            
            // Apply controller button states and trigger events if they've changed
            // Left controller buttons
            if (currentLeftTriggerState != frame.leftTriggerState)
            {
                currentLeftTriggerState = frame.leftTriggerState;
                OnLeftTriggerStateChanged?.Invoke(currentLeftTriggerState);
                Debug.Log($"Left Trigger State Changed: {currentLeftTriggerState}");
            }
            
            if (currentLeftGripState != frame.leftGripState)
            {
                currentLeftGripState = frame.leftGripState;
                OnLeftGripStateChanged?.Invoke(currentLeftGripState);
                Debug.Log($"Left Grip State Changed: {currentLeftGripState}");
            }
            
            // Right controller buttons
            if (currentRightTriggerState != frame.rightTriggerState)
            {
                currentRightTriggerState = frame.rightTriggerState;
                OnRightTriggerStateChanged?.Invoke(currentRightTriggerState);
                Debug.Log($"Right Trigger State Changed: {currentRightTriggerState}");
            }
            
            if (currentRightGripState != frame.rightGripState)
            {
                currentRightGripState = frame.rightGripState;
                OnRightGripStateChanged?.Invoke(currentRightGripState);
                Debug.Log($"Right Grip State Changed: {currentRightGripState}");
            }
            
            // Send pose data to virtual device manager for OpenVR-InputEmulator
            if (openVRDeviceController != null && openVRDeviceController.IsConnectedToDriver())
            {
                openVRDeviceController.ApplyPoseToOpenVR(frame);
            }
            
            // Notify listeners that a pose frame was applied
            OnPoseFrameApplied?.Invoke(frame);
            
            // Display corresponding picture frame if enabled
            if (pictureFrameDisplay != null && !string.IsNullOrEmpty(pictureFrameDirectory))
            {
                DisplayPictureFrame(frame.timeStamp);
            }
        }

        /// <summary>
        /// Creates replay visualizers if they don't exist
        /// </summary>
        public void CreateVisualizersIfNeeded()
        {
            if (hmdObject == null)
            {
                hmdObject = CreateReplayVisualizer("HMD_Replay", Color.blue);
            }
            
            if (leftControllerObject == null)
            {
                leftControllerObject = CreateReplayVisualizer("LeftController_Replay", Color.green);
            }
            
            if (rightControllerObject == null)
            {
                rightControllerObject = CreateReplayVisualizer("RightController_Replay", Color.red);
            }
        }
        
        /// <summary>
        /// Resets all controller button states to their default values
        /// </summary>
        private void ResetButtonStates()
        {
            // Reset current states
            currentLeftTriggerState = false;
            currentLeftGripState = false;
            currentRightTriggerState = false;
            currentRightGripState = false;
            
            // Trigger events to notify listeners of reset
            OnLeftTriggerStateChanged?.Invoke(false);
            OnLeftGripStateChanged?.Invoke(false);
            OnRightTriggerStateChanged?.Invoke(false);
            OnRightGripStateChanged?.Invoke(false);
            
            Debug.Log("Reset all controller button states");
        }
        
        /// <summary>
        /// Updates the current frame index based on the manually adjusted replay time
        /// </summary>
        private void UpdateFrameIndexFromTime()
        {
            if (poseFrames.Count == 0)
                return;
                
            // Clamp the replay time to valid range
            float maxTime = poseFrames[poseFrames.Count - 1].timeStamp;
            currentReplayTime = Mathf.Clamp(currentReplayTime, 0f, maxTime);
            
            // Find the appropriate frame for the current time
            for (int i = 0; i < poseFrames.Count; i++)
            {
                if (i == poseFrames.Count - 1 || poseFrames[i].timeStamp <= currentReplayTime && poseFrames[i + 1].timeStamp > currentReplayTime)
                {
                    currentFrameIndex = i;
                    Debug.Log($"Seeking to frame {currentFrameIndex} at time {currentReplayTime:F2}s");
                    
                    // Update picture frame if enabled
                    if (pictureFrameDisplay != null && !string.IsNullOrEmpty(pictureFrameDirectory))
                    {
                        DisplayPictureFrame(poseFrames[currentFrameIndex].timeStamp);
                    }
                    
                    return;
                }
            }
        }
        
        /// <summary>
        /// Displays the picture frame corresponding to the given timestamp
        /// </summary>
        /// <param name="timestamp">Timestamp in seconds</param>
        public void DisplayPictureFrame(float timestamp)
        {
            if (pictureFrameDisplay == null || string.IsNullOrEmpty(pictureFrameDirectory))
                return;
                
            // Convert timestamp to DateTime format
            string pictureTimestamp = TimestampToDateTimeString(timestamp);
            
            // If we're already displaying this picture, don't reload it
            if (pictureTimestamp == currentPictureTimestamp)
                return;
                
            currentPictureTimestamp = pictureTimestamp;
            
            // Try to find the picture file
            string picturePath = FindPictureFile(pictureTimestamp);
            if (string.IsNullOrEmpty(picturePath))
            {
                Debug.LogWarning($"No picture found for timestamp: {pictureTimestamp}");
                pictureFrameDisplay.texture = null;
                return;
            }
            
            // Load and display the picture
            LoadAndDisplayPicture(picturePath);
        }
        
        /// <summary>
        /// Calculates the offset between normalized pose timestamps and picture timestamps
        /// </summary>
        private void CalculatePictureTimestampOffset()
        {
            if (poseFrames.Count == 0 || string.IsNullOrEmpty(pictureFrameDirectory) || !Directory.Exists(pictureFrameDirectory))
                return;
                
            // Get all image files in the directory
            string[] imageFiles = Directory.GetFiles(pictureFrameDirectory, "*.jpg");
            if (imageFiles.Length == 0)
            {
                imageFiles = Directory.GetFiles(pictureFrameDirectory, "*.png");
            }
            
            if (imageFiles.Length == 0)
            {
                Debug.LogWarning("No image files found in picture directory");
                return;
            }
            
            // Sort the files by name to get the earliest one
            Array.Sort(imageFiles);
            string firstImageFile = Path.GetFileNameWithoutExtension(imageFiles[0]);
            
            // Try to parse the timestamp from the filename
            string[] parts = firstImageFile.Split('-');
            if (parts.Length >= 7)
            {
                try
                {
                    int year = int.Parse(parts[0]);
                    int month = int.Parse(parts[1]);
                    int day = int.Parse(parts[2]);
                    int hour = int.Parse(parts[3]);
                    int minute = int.Parse(parts[4]);
                    int second = int.Parse(parts[5]);
                    int millisecond = int.Parse(parts[6]);
                    
                    // Set the picture base date
                    pictureBaseDate = new DateTime(year, month, day, hour, minute, second, millisecond);
                    
                    // Since pose timestamps start from 0, we don't need an offset
                    // The offset is implicitly handled by using the picture base date
                    
                    Debug.Log($"Picture base date initialized to {pictureBaseDate} from first picture");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing picture timestamp: {ex.Message}");
                }
            }
        }
        
        /// <summary>
        /// Converts a timestamp in seconds to a formatted DateTime string
        /// </summary>
        /// <param name="timestamp">Timestamp in seconds</param>
        /// <returns>Formatted DateTime string (YYYY-MM-DD-HH-MM-SS-mmm)</returns>
        private string TimestampToDateTimeString(float timestamp)
        {
            // Since pose timestamps are normalized to start from 0,
            // we add the timestamp to the picture base date
            
            // Calculate the time components (hours, minutes, seconds from the normalized timestamp)
            TimeSpan timeOffset = TimeSpan.FromSeconds(timestamp);
            
            // Add the time offset to the picture base date
            DateTime targetTime = pictureBaseDate.Add(timeOffset);
            
            // Format the timestamp string
            return $"{targetTime.Year:D4}-{targetTime.Month:D2}-{targetTime.Day:D2}-{targetTime.Hour:D2}-{targetTime.Minute:D2}-{targetTime.Second:D2}-{targetTime.Millisecond:D3}";
        }
        
        /// <summary>
        /// Finds the picture file that most closely matches the given timestamp
        /// </summary>
        /// <param name="timestamp">Timestamp string in format YYYY-MM-DD-HH-MM-SS-mmm</param>
        /// <returns>Path to the picture file, or empty string if not found</returns>
        private string FindPictureFile(string timestamp)
        {
            if (!Directory.Exists(pictureFrameDirectory))
            {
                Debug.LogError($"Picture directory does not exist: {pictureFrameDirectory}");
                return string.Empty;
            }
            
            // Try to find an exact match first
            string[] imageFiles = Directory.GetFiles(pictureFrameDirectory, $"{timestamp}.*");
            if (imageFiles.Length > 0)
            {
                return imageFiles[0];
            }
            
            // If no exact match, find the closest timestamp
            imageFiles = Directory.GetFiles(pictureFrameDirectory, "*.jpg");
            if (imageFiles.Length == 0)
            {
                imageFiles = Directory.GetFiles(pictureFrameDirectory, "*.png");
            }
            
            if (imageFiles.Length == 0)
            {
                Debug.LogWarning($"No image files found in directory: {pictureFrameDirectory}");
                return string.Empty;
            }
            
            // Parse the timestamp from the filename
            DateTime targetTime;
            if (!TryParseTimestamp(timestamp, out targetTime))
            {
                Debug.LogError($"Failed to parse timestamp: {timestamp}");
                return string.Empty;
            }
            
            // Find the closest match
            string closestFile = string.Empty;
            TimeSpan closestDiff = TimeSpan.MaxValue;
            
            foreach (string file in imageFiles)
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                DateTime fileTime;
                
                if (TryParseTimestamp(fileName, out fileTime))
                {
                    TimeSpan diff = targetTime - fileTime;
                    if (diff.Duration() < closestDiff.Duration())
                    {
                        closestDiff = diff;
                        closestFile = file;
                    }
                }
            }
            
            return closestFile;
        }
        
        /// <summary>
        /// Tries to parse a timestamp string into a DateTime
        /// </summary>
        /// <param name="timestamp">Timestamp string in format YYYY-MM-DD-HH-MM-SS-mmm</param>
        /// <param name="result">Resulting DateTime if successful</param>
        /// <returns>True if parsing was successful</returns>
        private bool TryParseTimestamp(string timestamp, out DateTime result)
        {
            result = DateTime.MinValue;
            
            string[] parts = timestamp.Split('-');
            if (parts.Length != 7)
                return false;
                
            try
            {
                int year = int.Parse(parts[0]);
                int month = int.Parse(parts[1]);
                int day = int.Parse(parts[2]);
                int hour = int.Parse(parts[3]);
                int minute = int.Parse(parts[4]);
                int second = int.Parse(parts[5]);
                int millisecond = int.Parse(parts[6]);
                
                result = new DateTime(year, month, day, hour, minute, second, millisecond);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error parsing timestamp {timestamp}: {ex.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Loads and displays a picture from the given file path
        /// </summary>
        /// <param name="filePath">Path to the picture file</param>
        private void LoadAndDisplayPicture(string filePath)
        {
            try
            {
                // Clean up previous texture to avoid memory leaks
                if (currentTexture != null)
                {
                    Destroy(currentTexture);
                    currentTexture = null;
                }
                
                // Load the image data directly from file
                byte[] fileData = File.ReadAllBytes(filePath);
                
                // Create and load the texture
                Texture2D texture = new Texture2D(2, 2);
                if (texture.LoadImage(fileData))
                {
                    // Flip the texture vertically
                    if (flipForThreeDView)
                    {
                        FlipTextureVertically(texture);
                    }
                    // Store reference and display the texture
                    currentTexture = texture;
                    pictureFrameDisplay.texture = texture;
                }
                else
                {
                    Debug.LogError($"Failed to load image data: {filePath}");
                    pictureFrameDisplay.texture = null;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error loading texture: {ex.Message}");
                pictureFrameDisplay.texture = null;
            }
        }

        private void FlipTextureVertically(Texture2D texture)
        {
            Color32[] pixels = texture.GetPixels32();
            int width = texture.width;
            int height = texture.height;
            int halfHeight = height / 2;
            
            // Only iterate through half the height, swapping top and bottom pixels in-place
            for (int y = 0; y < halfHeight; y++)
            {
                int topRowStart = y * width;
                int bottomRowStart = (height - y - 1) * width;
                
                for (int x = 0; x < width; x++)
                {
                    Color32 temp = pixels[topRowStart + x];
                    pixels[topRowStart + x] = pixels[bottomRowStart + x];
                    pixels[bottomRowStart + x] = temp;
                }
            }
            
            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        /// <summary>
        /// Called when the object is destroyed
        /// </summary>
        private void OnDestroy()
        {
            // Clean up current texture if any
            if (currentTexture != null)
            {
                Destroy(currentTexture);
                currentTexture = null;
            }
        }
    }

    /// <summary>
    /// Represents a single frame of pose data for replay
    /// </summary>
    [System.Serializable]
    public class PoseReplayFrame
    {
        public int frameNumber;
        public float timeStamp;
        
        // HMD data
        public Vector3 hmdPosition;
        public Quaternion hmdRotation;
        
        // Left controller data
        public Vector3 leftControllerPosition;
        public Quaternion leftControllerRotation;
        public bool leftTriggerState = false;
        public bool leftGripState = false;
        public float leftTriggerValue = 0.0f;
        public float leftGripValue = 0.0f;
        
        // Right controller data
        public Vector3 rightControllerPosition;
        public Quaternion rightControllerRotation;
        public bool rightTriggerState = false;
        public bool rightGripState = false;
        public float rightTriggerValue = 0.0f;
        public float rightGripValue = 0.0f;

        // Generic trackers
        public Vector3 genericTracker1Position;
        public Quaternion genericTracker1Rotation;
        public Vector3 genericTracker2Position;
        public Quaternion genericTracker2Rotation;
        public Vector3 genericTracker3Position;
        public Quaternion genericTracker3Rotation;
    }
}
