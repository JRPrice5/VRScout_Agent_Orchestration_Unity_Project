using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using System.IO;
using System.IO.Pipes;
using Valve.VR;
using UnityEngine.Rendering;
using System.Diagnostics; // For Stopwatch
using Unity.Collections;
using MathNet.Numerics.Statistics;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Client for communicating with a Python inference server.
    /// Sends real-time poses to the server and applies received pose actions to virtual OpenVR devices.
    /// </summary>
    public class InferencePoseClient : MonoBehaviour
    {
        private bool paused = false;
        private double songStart = -1;
        private double lastDuration = 0.033;
        private double inferenceDuration;
        private long inferenceCount;
        private long savedInferenceCount;

        // Dynamic window tracking
        private int currentWindowSize = 0;
        private string currentDecayFactor = "0.0000";
        private float currentInferenceUpdateRate = 0.0166f;

        // Dynamic window component toggle states
        private bool enableDynamicWindowSize = true;
        private bool enableDynamicDecayFactor = true;
        private bool enableDynamicUpdateRate = true;

        // GUI toggle states (for immediate feedback)
        private bool guiWindowSizeToggle = true;
        private bool guiDecayFactorToggle = true;
        private bool guiUpdateRateToggle = true;

        // Performance tracking
        private Dictionary<string, float> timingStats = new Dictionary<string, float>();
        private Dictionary<string, int> timingCounts = new Dictionary<string, int>();
        // Dictionary to track active timing operations
        private Dictionary<string, Stopwatch> activeTimers = new Dictionary<string, Stopwatch>();
        [Header("Performance Tracking")]
        [SerializeField] private bool enablePerformanceLogging = true;
        [SerializeField] private float performanceLogInterval = 5.0f;
        private float performanceLogTimer = 0f;

        /// <summary>
        /// Start timing a specific operation
        /// </summary>
        private void StartTiming(string operation)
        {
            if (!enablePerformanceLogging) return;

            // Create a new stopwatch for this specific operation
            Stopwatch operationStopwatch = new Stopwatch();
            operationStopwatch.Start();

            // Use thread-safe dictionary access
            lock (activeTimers)
            {
                // If there's already a timer for this operation (nested calls with same name),
                // we'll replace it, effectively measuring only the outermost call
                activeTimers[operation] = operationStopwatch;
            }
        }

        /// <summary>
        /// End timing for an operation and record the result
        /// </summary>
        private void EndTiming(string operation)
        {
            if (!enablePerformanceLogging) return;

            Stopwatch operationStopwatch = null;

            // Use thread-safe dictionary access
            lock (activeTimers)
            {
                // Check if we have a stopwatch for this operation
                if (activeTimers.TryGetValue(operation, out operationStopwatch))
                {
                    activeTimers.Remove(operation);
                }
                else
                {
                    // No stopwatch found for this operation
                    UnityEngine.Debug.LogWarning($"[PERF] EndTiming called for '{operation}' without matching StartTiming");
                    return;
                }
            }

            // Stop the stopwatch and record the time
            operationStopwatch.Stop();
            float elapsedMs = operationStopwatch.ElapsedMilliseconds;

            lock (timingStats)
            {
                if (!timingStats.ContainsKey(operation))
                {
                    timingStats[operation] = elapsedMs;
                    timingCounts[operation] = 1;
                }
                else
                {
                    // Running average
                    timingStats[operation] = (timingStats[operation] * timingCounts[operation] + elapsedMs) / (timingCounts[operation] + 1);
                    timingCounts[operation]++;
                }
            }

            // Log individual timing for immediate feedback
            UnityEngine.Debug.Log($"[PERF] {operation}: {elapsedMs:F2}ms");
        }

        /// <summary>
        /// Log all performance statistics
        /// </summary>
        private void LogPerformanceStats()
        {
            if (!enablePerformanceLogging || timingStats.Count == 0) return;

            StringBuilder sb = new StringBuilder("\n===== PERFORMANCE STATISTICS =====\n");
            foreach (var kvp in timingStats)
            {
                sb.AppendLine($"{kvp.Key}: {kvp.Value:F2}ms (avg of {timingCounts[kvp.Key]} samples)");
            }
            sb.AppendLine("================================");

            UnityEngine.Debug.Log(sb.ToString());
        }

        [Header("Network Settings")]
        [SerializeField] private string serverIP = "127.0.0.1";
        [SerializeField] private int serverPort = 5556;
        [SerializeField] private string siraIP = "127.0.0.1";
        [SerializeField] private int siraPort = 6557;
        [SerializeField] private float connectionRetryInterval = 5.0f;

        // OpenVR system reference
        private CVRSystem _vrSystem;

        [Header("Update Frequency Settings")]
        // Auto update rate control
        [SerializeField] private bool useAutoUpdateRate = false;
        [SerializeField]
        [Tooltip("How frequently to send state and apply actions (in seconds)")]
        private float updateInterval = 0.0333f; // Default for ~30Hz
        private float updateTimer = 0f;
        private int updatesSinceLastAction = 0; // Counter for updates without action

        [SerializeField]
        [Tooltip("Number of updates to wait before retrying state send")]
        private int maxUpdatesBetweenSends = 3; // Retry sending state after this many updates

        [Header("OpenVR Device Controller")]
        [SerializeField] private OpenVRDeviceController deviceController;

        [Header("VR Components")]
        [SerializeField] private Transform headTransform;
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;

        [Header("Communication Timeout Auto-Stop switch")]
        [SerializeField] private bool autoStop = true;

        // Socket and connection variables
        private TcpClient inferenceClient;
        private NetworkStream inferenceStream;
        private TcpClient siraClient;
        private NetworkStream eventStream;
        private bool isInferenceConnected = false;
        private bool isEventsConnected = false;
        private Thread receiveInferenceThread;
        private Thread receiveSiraThread;
        private readonly object lockObject = new object();
        private bool shouldReconnect = true;

        // Public properties to expose connection objects
        public NetworkStream NetworkStream => inferenceStream;
        public TcpClient TcpClient => inferenceClient;
        public string ServerIP => serverIP;
        public int ServerPort => serverPort;

        // Flag if any Action data received from Python
        private bool actionReceived = false;

        // Timestep synchronization
        private int clientTimestep = 0;
        private Dictionary<int, (float[], double)> actionQueue = new Dictionary<int, (float[], double)>();
        private int maxQueueSize = 10; // Limit queue size to prevent memory issues
        // Track the latest timestep present in the action queue for O(1) retrieval
        private int latestTimestepInQueue = int.MinValue;

        // Status properties
        public bool IsConnected
        {
            get { return isInferenceConnected; }
            set
            {
                shouldReconnect = value;
                isInferenceConnected = value;
                actionReceived = false;
            }
        }
        public int CurrentTimestep => clientTimestep;
        public int QueuedActions => actionQueue.Count;

        // Additional properties for GameEventManager monitoring
        public int CurrentWindowSize => currentWindowSize;
        public string CurrentDecayFactor => currentDecayFactor;
        public float CurrentInferenceUpdateRate => currentInferenceUpdateRate;

        // Latest HMD and controller positions and rotations (stored from received actions)
        private Vector3 latestHmdPosition = Vector3.zero;
        private Quaternion latestHmdRotation = Quaternion.identity;
        private Vector3 latestLeftControllerPosition = Vector3.zero;
        private Quaternion latestLeftControllerRotation = Quaternion.identity;
        private Vector3 latestRightControllerPosition = Vector3.zero;
        private Quaternion latestRightControllerRotation = Quaternion.identity;
        private bool useLatestPoseValues = false;

        // Cached VR dimensions to avoid repeated OpenVR calls
        private uint cachedVRWidth = 0;
        private uint cachedVRHeight = 0;
        private bool vrDimensionsCached = false;


        private void Start()
        {
            // Initialize OpenVR
            if (!OpenVR.IsRuntimeInstalled())
            {
                UnityEngine.Debug.LogError("[InferencePoseClient] SteamVR runtime not installed!");
                return;
            }

            // Initialize OpenVR with appropriate application type
            EVRInitError initError = EVRInitError.None;
            _vrSystem = OpenVR.Init(ref initError, EVRApplicationType.VRApplication_Other);

            if (initError != EVRInitError.None)
            {
                string errorMsg = OpenVR.GetStringForHmdError(initError);
                UnityEngine.Debug.LogError($"[InferencePoseClient] Failed to initialize OpenVR: {errorMsg} ({initError})");
                _vrSystem = null;
                return;
            }
            else if (_vrSystem == null)
            {
                UnityEngine.Debug.LogError("[InferencePoseClient] OpenVR system not available after initialization!");
                return;
            }
            else
            {
                UnityEngine.Debug.Log("[InferencePoseClient] OpenVR initialized successfully");
            }

            if (deviceController == null || deviceController.IsConnectedToDriver() == false)
            {
                UnityEngine.Debug.LogError("[InferencePoseClient] OpenVRDeviceController not assigned or not connected to driver!");
            }

            if (headTransform == null || leftControllerTransform == null || rightControllerTransform == null)
            {
                UnityEngine.Debug.LogError("[InferencePoseClient] One or more required transforms not assigned!");
            }

            // Start connection in a separate thread
            Task.Run(() => ConnectToServer());
        }

        private void OnDestroy()
        {
            WriteInferenceStats();

            // Clean up resources
            shouldReconnect = false;
            DisconnectFromServer();

            // Shutdown OpenVR if we initialized it
            if (_vrSystem != null)
            {
                UnityEngine.Debug.Log("[InferencePoseClient] Shutting down OpenVR");
                OpenVR.Shutdown();
                _vrSystem = null;
            }

        }

        private void Update()
        {
            StartTiming("Update_Total");
            if (songStart != -1 && !paused)
            {
                bool actionApplied = false;
                lock (lockObject)
                {
                    // Apply the latest available action (highest timestep) using tracked max
                    if (actionQueue.Count > 0 && latestTimestepInQueue != int.MinValue)
                    {
                        int latestTimestep = latestTimestepInQueue;

                        ApplyAction(actionQueue[latestTimestep].Item1);

                        // Only the compact pose format can carry a trailing inference time.
                        // In the full format, action[21] is the XR origin's X coordinate.
                        double obstacleTime = actionQueue[latestTimestep].Item2;
                        if (obstacleTime != -1)
                        {
                            DateTimeOffset py = DateTimeOffset.FromUnixTimeMilliseconds((long)(obstacleTime * 1000));
                            TimeSpan diff = DateTimeOffset.UtcNow - py;
                            double duration = diff.TotalSeconds;
                            if (duration >= 0 && !double.IsInfinity(duration))
                            {
                                lastDuration = duration;
                                inferenceDuration += duration;
                                inferenceCount += 1;
                            }
                        }

                        UnityEngine.Debug.Log($"Applied latest action for timestep {latestTimestep}");

                        // Drop all queued (older) actions as they are now stale
                        actionQueue.Clear();
                        latestTimestepInQueue = int.MinValue;

                        // Advance client timestep to one past the applied action
                        clientTimestep = latestTimestep + 1;
                        // Flag that we applied an action this update
                        actionApplied = true;
                        actionReceived = true;
                    }
                }

                if (isInferenceConnected)
                {
                    // If autoStop is enabled, set isConnected to false to stop sending state
                    if (autoStop && actionReceived)
                    {
                        shouldReconnect = false;
                        isInferenceConnected = false;
                        actionReceived = false;
                        WriteInferenceStats();
                    }
                    // Use either synchronous or asynchronous processing based on settings
                    if (useAsyncProcessing)
                    {
                        StartCoroutine(SendStateToServerAsync());
                    }
                    else
                    {
                        SendStateToServer();
                    }
                }
            }
            EndTiming("Update_Total");
        }

        // 1 while a ConnectToServer loop is running; several error paths start one,
        // and parallel loops used to disconnect each other's fresh connections.
        private int connectLoopActive = 0;

        private void ConnectToServer()
        {
            if (Interlocked.Exchange(ref connectLoopActive, 1) == 1) return;
            try { ConnectLoop(); }
            finally { Interlocked.Exchange(ref connectLoopActive, 0); }
        }

        private void ConnectLoop()
        {
            StartTiming("ConnectToServer_Total");
            while (shouldReconnect)
            {
                try
                {
                    DisconnectFromServer(); // Ensure we're disconnected first

                    UnityEngine.Debug.Log($"Connecting to inference server at {serverIP}:{serverPort}...");
                    inferenceClient = new TcpClient();
                    inferenceClient.Connect(serverIP, serverPort);
                    // A hung agent stops reading; without this, the next state
                    // send blocks Unity's main thread forever (editor freezes).
                    inferenceClient.SendTimeout = 2000;
                    siraClient = new TcpClient();
                    siraClient.Connect(siraIP, siraPort);
                    siraClient.SendTimeout = 2000;

                    lock (lockObject)
                    {
                        inferenceStream = inferenceClient.GetStream();
                        isInferenceConnected = true;
                        eventStream = siraClient.GetStream();
                        isEventsConnected = true;
                        actionReceived = false;
                    }

                    UnityEngine.Debug.Log("Connected to inference server!");

                    // Start receiving data
                    receiveInferenceThread = new Thread(ReceiveInferenceData);
                    receiveInferenceThread.IsBackground = true;
                    receiveInferenceThread.Start();

                    receiveSiraThread = new Thread(ReceiveEventData);
                    receiveSiraThread.IsBackground = true;
                    receiveSiraThread.Start();

                    // Exit the reconnection loop
                    break;
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning($"Failed to connect to server: {e.Message}");
                    UnityEngine.Debug.Log($"Retrying in {connectionRetryInterval} seconds...");
                    Thread.Sleep((int)(connectionRetryInterval * 1000));
                }
            }
            EndTiming("ConnectToServer_Total");
        }

        private void DisconnectFromServer()
        {
            StartTiming("DisconnectFromServer_Total");
            lock (lockObject)
            {
                isInferenceConnected = false;
            }

            // Stop and clean up receive thread
            if (receiveInferenceThread != null && receiveInferenceThread.IsAlive)
            {
                try
                {
                    receiveInferenceThread.Join(1000); // Wait up to 1 second for thread to finish
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning($"Error stopping receive thread: {e.Message}");
                }
                receiveInferenceThread = null;
            }

            // Close network stream
            if (inferenceStream != null)
            {
                try
                {
                    inferenceStream.Close();
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning($"Error closing network stream: {e.Message}");
                }
                inferenceStream = null;
            }

            // Close client
            if (inferenceClient != null)
            {
                try
                {
                    inferenceClient.Close();
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning($"Error closing client: {e.Message}");
                }
                inferenceClient = null;
            }

            UnityEngine.Debug.Log("Disconnected from server");
            EndTiming("DisconnectFromServer_Total");
        }

        private void ReceiveEventData()
        {
            StartTiming("ReceiveData_Total");
            byte[] buffer = new byte[4096];
            StringBuilder messageBuilder = new StringBuilder();

            while (isEventsConnected)
            {
                try
                {
                    lock (lockObject)
                    {
                        if (!isEventsConnected || eventStream == null)
                        {
                            break;
                        }
                    }

                    int bytesRead = eventStream.Read(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                    {
                        // Connection closed
                        UnityEngine.Debug.Log("Server closed connection");
                        break;
                    }

                    // Convert bytes to string
                    string data = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    messageBuilder.Append(data);

                    // Process complete messages
                    ProcessBuffer(messageBuilder, messageType = "event");
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError($"Error receiving data: {e.Message}");
                    break;
                }
            }

            // Connection lost, attempt to reconnect
            lock (lockObject)
            {
                isEventsConnected = false;
            }

            if (shouldReconnect)
            {
                UnityEngine.Debug.Log("Connection lost. Attempting to reconnect...");
                Task.Run(() => ConnectToServer());
            }
            EndTiming("ReceiveData_Total");
        }

        private void ReceiveInferenceData()
        {
            StartTiming("ReceiveData_Total");
            byte[] buffer = new byte[4096];
            StringBuilder messageBuilder = new StringBuilder();

            while (isInferenceConnected)
            {
                try
                {
                    lock (lockObject)
                    {
                        if (!isInferenceConnected || inferenceStream == null)
                        {
                            break;
                        }
                    }

                    int bytesRead = inferenceStream.Read(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                    {
                        // Connection closed
                        UnityEngine.Debug.Log("Server closed connection");
                        break;
                    }

                    // Convert bytes to string
                    string data = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    messageBuilder.Append(data);

                    // Process complete messages
                    ProcessBuffer(messageBuilder, messageType = "inference");
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError($"Error receiving data: {e.Message}");
                    break;
                }
            }

            // Connection lost, attempt to reconnect
            lock (lockObject)
            {
                isInferenceConnected = false;
            }

            if (shouldReconnect)
            {
                UnityEngine.Debug.Log("Connection lost. Attempting to reconnect...");
                Task.Run(() => ConnectToServer());
            }
            EndTiming("ReceiveData_Total");
        }

        private void ProcessBuffer(StringBuilder buffer, String messageType)
        {
            string bufferStr = buffer.ToString();
            int endIndex;

            // Process all complete messages in the buffer
            while ((endIndex = bufferStr.IndexOf("END_OF_MESSAGE")) != -1)
            {
                // Extract the complete message
                string message = bufferStr.Substring(0, endIndex);

                // Remove the processed message from the buffer
                buffer.Remove(0, endIndex + "END_OF_MESSAGE".Length);
                bufferStr = buffer.ToString();

                // Process the message
                ProcessMessage(message, messageType);
            }
        }

        private void ProcessMessage(string message, string messageType)
        {
            StartTiming("ProcessMessage");
            try
            {
                if (messageType == "action")
                {
                    // Parse the JSON message
                    ActionData actionData = JsonUtility.FromJson<ActionData>(message);

                    if (actionData != null && actionData.action != null)
                    {
                        // Update window size and decay factor tracking
                        currentWindowSize = actionData.window_size;
                        currentDecayFactor = actionData.decay_factor ?? "0.0000";

                        // Update toggle states from server
                        enableDynamicWindowSize = actionData.enable_dynamic_window_size;
                        enableDynamicDecayFactor = actionData.enable_dynamic_decay_factor;
                        enableDynamicUpdateRate = actionData.enable_dynamic_update_rate;

                        // Sync GUI toggles with server state
                        guiWindowSizeToggle = enableDynamicWindowSize;
                        guiDecayFactorToggle = enableDynamicDecayFactor;
                        guiUpdateRateToggle = enableDynamicUpdateRate;

                        // Update inference update rate and apply if auto-adjustment is enabled
                        if (float.TryParse(actionData.stepped_inference_update_rate ?? "0.02", out float newUpdateRate))
                        {
                            currentInferenceUpdateRate = newUpdateRate;
                            if (useAutoUpdateRate)
                            {
                                updateInterval = currentInferenceUpdateRate;
                            }
                        }

                        lock (lockObject)
                        {
                            // Add the action to the queue with its timestep
                            actionQueue[actionData.timestep] = (actionData.action, actionData.obstacle_time);
                            UnityEngine.Debug.Log($"Added action for timestep {actionData.timestep}");
                            // Update tracked latest timestep
                            if (actionData.timestep > latestTimestepInQueue)
                            {
                                latestTimestepInQueue = actionData.timestep;
                            }

                            // Limit queue size by removing oldest entries if needed
                            if (actionQueue.Count > maxQueueSize)
                            {
                                int oldestTimestep = int.MaxValue;
                                foreach (int timestep in actionQueue.Keys)
                                {
                                    if (timestep < oldestTimestep)
                                    {
                                        oldestTimestep = timestep;
                                    }
                                }
                                actionQueue.Remove(oldestTimestep); // TODO: see if we can use more efficient removal
                            }
                        }
                    }
                }
                else if (messageType == "event")
                {
                    SiraData siraData = JsonUtility.FromJson<SiraData>(message);
                    if (siraData != null)
                    {
                        HandleSiraEvent(siraData.@event);
                    }
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error processing message: {e.Message}");
            }
            EndTiming("ProcessMessage");
        }

        private void HandleSiraEvent(SiraData siraData)
        {
            if (siraData == null || siraData.@event == null) { return; }

            switch (siraData.@event)
            {
                case "songStart":
                    songStart = siraData.time;
                    ResetState();
                    break;
                case "pause":
                    paused = true;
                    break;
                case "resume":
                    paused = false;
                    break;
                case "menu":
                    ResetState();
                    break;
                default:
            }


        }

        private void ResetState()
        {
            clientTimestep = 0;

            // Clear stored pose values
            latestHmdPosition = Vector3.zero;
            latestHmdRotation = Quaternion.identity;
            latestLeftControllerPosition = Vector3.zero;
            latestLeftControllerRotation = Quaternion.identity;
            latestRightControllerPosition = Vector3.zero;
            latestRightControllerRotation = Quaternion.identity;
            useLatestPoseValues = false;

            // Clear action queue
            lock (lockObject)
            {
                actionQueue.Clear();
                latestTimestepInQueue = int.MinValue;
            }
        }

        private void SendStateToServer()
        {
            StartTiming("SendStateToServer_Total");
            try
            {
                // Create state data
                var stateData = new StateData
                {
                    qpos = GetCurrentQPos(),
                    timestep = clientTimestep,
                    time = lastDuration,
                };

                // Convert to JSON
                string jsonData = JsonUtility.ToJson(stateData);

                // Send data to server
                byte[] data = Encoding.UTF8.GetBytes(jsonData + "END_OF_MESSAGE");

                lock (lockObject)
                {
                    if (isInferenceConnected && inferenceStream != null)
                    {
                        inferenceStream.Write(data, 0, data.Length);
                    }
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error sending state data: {e.Message}");
                lock (lockObject)
                {
                    isInferenceConnected = false;
                }

                // Attempt to reconnect
                if (shouldReconnect)
                {
                    Task.Run(() => ConnectToServer());
                }
            }
            EndTiming("SendStateToServer_Total");
        }

        private IEnumerator SendStateToServerAsync()
        {
            StartTiming("SendStateToServerAsync_Total");
            // Get the current qpos and timestep
            float[] qpos = null;
            int currentTimestep = 0;

            try
            {
                StartTiming("GetCurrentQPos");
                qpos = GetCurrentQPos();
                EndTiming("GetCurrentQPos");

                lock (lockObject)
                {
                    currentTimestep = clientTimestep;
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error getting current state: {e.Message}");
                HandleConnectionError();
                yield break;
            }

            try
            {
                StartTiming("CreateStateData_and_JSON");
                var stateData = new StateData
                {
                    qpos = qpos,
                    timestep = currentTimestep,
                    time = lastDuration,
                };

                // Convert to JSON
                string jsonData = JsonUtility.ToJson(stateData);

                // Send data to server
                byte[] data = Encoding.UTF8.GetBytes(jsonData + "END_OF_MESSAGE");

                lock (lockObject)
                {
                    if (isInferenceConnected && inferenceStream != null)
                    {
                        inferenceStream.Write(data, 0, data.Length);
                    }
                }
                EndTiming("CreateStateData_and_JSON");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error sending state data asynchronously: {e.Message}");
                HandleConnectionError();
            }
            EndTiming("SendStateToServerAsync_Total");
        }

        /// <summary>
        /// Helper method to handle connection errors
        /// </summary>
        private void HandleConnectionError()
        {
            lock (lockObject)
            {
                isInferenceConnected = false;
            }

            // Attempt to reconnect
            if (shouldReconnect)
            {
                Task.Run(() => ConnectToServer());
            }
        }

        private float[] GetCurrentQPos()
        {
            StartTiming("GetCurrentQPos");
            // Create array to hold all state variables
            // This should match the format used during training
            List<float> qpos = new List<float>();

            if (useLatestPoseValues)
            {
                // Use the latest action values directly instead of getting from transform objects

                // Add head position
                qpos.Add(latestHmdPosition.x);
                qpos.Add(latestHmdPosition.y);
                qpos.Add(latestHmdPosition.z);

                // Add head rotation (quaternion)
                qpos.Add(latestHmdRotation.x);
                qpos.Add(latestHmdRotation.y);
                qpos.Add(latestHmdRotation.z);
                qpos.Add(latestHmdRotation.w);

                // Add left controller position
                qpos.Add(latestLeftControllerPosition.x);
                qpos.Add(latestLeftControllerPosition.y);
                qpos.Add(latestLeftControllerPosition.z);

                // Add left controller rotation (quaternion)
                qpos.Add(latestLeftControllerRotation.x);
                qpos.Add(latestLeftControllerRotation.y);
                qpos.Add(latestLeftControllerRotation.z);
                qpos.Add(latestLeftControllerRotation.w);

                // Add right controller position
                qpos.Add(latestRightControllerPosition.x);
                qpos.Add(latestRightControllerPosition.y);
                qpos.Add(latestRightControllerPosition.z);

                // Add right controller rotation (quaternion)
                qpos.Add(latestRightControllerRotation.x);
                qpos.Add(latestRightControllerRotation.y);
                qpos.Add(latestRightControllerRotation.z);
                qpos.Add(latestRightControllerRotation.w);
            }
            else
            {
                // Fall back to transform objects if no action has been received yet

                // Add head position
                qpos.Add(headTransform.position.x);
                qpos.Add(headTransform.position.y);
                qpos.Add(headTransform.position.z);

                // Add head rotation (quaternion)
                qpos.Add(headTransform.rotation.x);
                qpos.Add(headTransform.rotation.y);
                qpos.Add(headTransform.rotation.z);
                qpos.Add(headTransform.rotation.w);

                // Add left controller position
                qpos.Add(leftControllerTransform.position.x);
                qpos.Add(leftControllerTransform.position.y);
                qpos.Add(leftControllerTransform.position.z);

                // Add left controller rotation (quaternion)
                qpos.Add(leftControllerTransform.rotation.x);
                qpos.Add(leftControllerTransform.rotation.y);
                qpos.Add(leftControllerTransform.rotation.z);
                qpos.Add(leftControllerTransform.rotation.w);

                // Add right controller position
                qpos.Add(rightControllerTransform.position.x);
                qpos.Add(rightControllerTransform.position.y);
                qpos.Add(rightControllerTransform.position.z);

                // Add right controller rotation (quaternion)
                qpos.Add(rightControllerTransform.rotation.x);
                qpos.Add(rightControllerTransform.rotation.y);
                qpos.Add(rightControllerTransform.rotation.z);
                qpos.Add(rightControllerTransform.rotation.w);
            }
            EndTiming("GetCurrentQPos");
            return qpos.ToArray();
        }

        /// <summary>
        /// Gets or creates a ComputeBuffer from the pool with the specified size
        /// </summary>
        private ComputeBuffer GetComputeBufferFromPool(int size, int stride)
        {
            StartTiming("GetComputeBufferFromPool");

            // Create a unique key for this buffer configuration
            string key = $"buffer_{size}_{stride}";

            // Check if we have this buffer in the pool
            if (computeBufferPool.TryGetValue(key, out ComputeBuffer buffer) && buffer != null)
            {
                // Found a pooled buffer, return it
                EndTiming("GetComputeBufferFromPool");
                return buffer;
            }

            // No suitable buffer in pool, create a new one
            buffer = new ComputeBuffer(size, stride);

            // Add to pool
            computeBufferPool[key] = buffer;

            EndTiming("GetComputeBufferFromPool");
            return buffer;
        }


        private void ApplyAction(float[] action)
        {
            StartTiming("ApplyAction");
            if (action == null || deviceController == null || deviceController.IsConnectedToDriver() == false)
            {
                UnityEngine.Debug.LogWarning("Cannot apply action: Invalid action data or missing device controller or not connected to driver");
                EndTiming("ApplyAction");
                return;
            }

            try
            {
                // Create a PoseReplayFrame from the action data
                var frame = new XRT_OVR_Grabber.PoseReplayFrame();

                int index = 0;

                // Action format from Python:
                // [0-2]: Head position delta, [3-6]: Head rotation delta (quaternion),
                // [7-9]: Left controller position delta, [10-13]: Left controller rotation delta,
                // [14-16]: Right controller position delta, [17-20]: Right controller rotation delta,
                // [21-23]: XR Origin position delta,
                // [24]: Left index trigger, [25]: Right index trigger, [26]: Left hand trigger, [27]: Right hand trigger,
                // [28-29]: Left thumbstick XY, [30-31]: Right thumbstick XY

                // Parse HMD position and rotation
                frame.hmdPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.hmdRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);

                // Parse left controller position and rotation
                frame.leftControllerPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.leftControllerRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);

                // Parse right controller position and rotation
                frame.rightControllerPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.rightControllerRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);


                // Store the latest pose values for use in GetCurrentQPos
                latestHmdPosition = frame.hmdPosition;
                latestHmdRotation = frame.hmdRotation;
                latestLeftControllerPosition = frame.leftControllerPosition;
                latestLeftControllerRotation = frame.leftControllerRotation;
                latestRightControllerPosition = frame.rightControllerPosition;
                latestRightControllerRotation = frame.rightControllerRotation;
                useLatestPoseValues = true;
                // Apply the pose to OpenVR devices
                deviceController.ApplyPoseToOpenVR(frame);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error applying action: {e.Message}");
                UnityEngine.Debug.LogError($"Action length: {action.Length}");
            }

            EndTiming("ApplyAction");
        }

        #region Public Control Methods

        /// <summary>
        /// Start the connection to the inference server
        /// </summary>
        public void StartConnection()
        {
            shouldReconnect = true;
            if (!isInferenceConnected)
            {
                Task.Run(() => ConnectToServer());
            }
        }

        public void WriteInferenceStats()
        {
            // StopConnection and OnDestroy can both run for the same session.
            if (inferenceCount == savedInferenceCount)
                return;

            try
            {
                string path = Path.GetFullPath("inference_stats.txt");
                if (!File.Exists(path))
                {
                    File.Create(path);
                }
                string[] lines = File.ReadAllLines(path);
                double.TryParse(lines[0], out double cumulativeDuration);
                long.TryParse(lines[1], out long cumulativeCount);

                double runningDuration = cumulativeDuration + inferenceDuration;
                long runningCount = cumulativeCount + inferenceCount;

                File.WriteAllLines(path, new[]
                {
                    runningDuration.ToString(),
                    runningCount.ToString(),
                });
                savedInferenceCount = runningCount;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogError($"Could not save inference_stats.txt: {e.Message}");
            }
        }

        /// <summary>
        /// Stop the connection to the inference server
        /// </summary>
        public void StopConnection()
        {
            shouldReconnect = false;
            DisconnectFromServer();
            WriteInferenceStats();

            // Clear stored controller input values
            leftIndexTrigger = 0f;
            rightIndexTrigger = 0f;
            leftHandTrigger = 0f;
            rightHandTrigger = 0f;
            leftThumbstickX = 0f;
            leftThumbstickY = 0f;
            rightThumbstickX = 0f;
            rightThumbstickY = 0f;

            // Clear stored pose values
            latestHmdPosition = Vector3.zero;
            latestHmdRotation = Quaternion.identity;
            latestLeftControllerPosition = Vector3.zero;
            latestLeftControllerRotation = Quaternion.identity;
            latestRightControllerPosition = Vector3.zero;
            latestRightControllerRotation = Quaternion.identity;
            for (int i = 0; i < 3; i++)
            {
                latestTrackerPositions[i] = Vector3.zero;
                latestTrackerRotations[i] = Quaternion.identity;
                latestTrackerPoseValid[i] = false;
            }
            useLatestPoseValues = false;

            // Clear action queue
            lock (lockObject)
            {
                actionQueue.Clear();
                latestTimestepInQueue = int.MinValue;
            }
        }

        /// <summary>
        /// Reset the client timestep counter
        /// </summary>
        public void ResetTimestep()
        {
            lock (lockObject)
            {
                clientTimestep = 0;
                actionQueue.Clear();
                latestTimestepInQueue = int.MinValue;
            }
        }

        /// <summary>
        /// Set the update interval (frequency)
        /// </summary>
        /// <param name="interval">Interval in seconds</param>
        public void SetUpdateInterval(float interval)
        {
            if (interval > 0)
            {
                updateInterval = interval;
            }
        }

        #endregion

        // Helper classes for JSON serialization
        [Serializable]
        private class StateData
        {
            public float[] qpos;
            public int timestep;
            public double time;

            // Toggle commands to send to Python server (using int for JsonUtility compatibility)
            public int toggle_window_size = -1;  // -1 = not set, 0 = false, 1 = true
            public int toggle_decay_factor = -1;
            public int toggle_update_rate = -1;

        }

        [Serializable]
        private class SiraData
        {
            public string @event;
            public long time;
            public string status;
        }

        [Serializable]
        private class ActionData
        {
            public float songStart;
            public float[] action;
            public double obstacle_time;
            public int timestep;
            public float time;
            public int window_size;
            public string decay_factor;
            public string stepped_inference_update_rate;
            public bool enable_dynamic_window_size;
            public bool enable_dynamic_decay_factor;
            public bool enable_dynamic_update_rate;
        }

        /// <summary>
        /// Display dynamic window information and toggle controls on screen
        /// </summary>
        private void OnGUI()
        {
            // Create a GUI style for the text
            GUIStyle style = new GUIStyle();
            style.fontSize = 16;
            style.normal.textColor = Color.white;
            style.fontStyle = FontStyle.Bold;

            // Create a GUI style for buttons
            GUIStyle buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.fontSize = 14;
            buttonStyle.fontStyle = FontStyle.Bold;

            // Display current values in top-left corner
            GUI.Label(new Rect(10, 10, 300, 25), $"Window Size: {currentWindowSize}", style);
            GUI.Label(new Rect(10, 35, 300, 25), $"Decay Factor: {currentDecayFactor}", style);
            GUI.Label(new Rect(10, 60, 300, 25), $"Update Rate: {currentInferenceUpdateRate:F4}s", style);
            GUI.Label(new Rect(10, 85, 300, 25), $"Auto Rate: {(useAutoUpdateRate ? "ON" : "OFF")}", style);

            // Dynamic Window Component Toggles
            GUI.Label(new Rect(10, 120, 300, 25), "Dynamic Window Controls:", style);

            // Window Size Toggle
            bool newWindowSizeToggle = GUI.Toggle(new Rect(10, 150, 200, 25), guiWindowSizeToggle, "Dynamic Window Size");
            if (newWindowSizeToggle != guiWindowSizeToggle)
            {
                guiWindowSizeToggle = newWindowSizeToggle;
                SendToggleCommand("window_size", guiWindowSizeToggle);
            }

            // Decay Factor Toggle
            bool newDecayFactorToggle = GUI.Toggle(new Rect(10, 175, 200, 25), guiDecayFactorToggle, "Dynamic Decay Factor");
            if (newDecayFactorToggle != guiDecayFactorToggle)
            {
                guiDecayFactorToggle = newDecayFactorToggle;
                SendToggleCommand("decay_factor", guiDecayFactorToggle);
            }

            // Update Rate Toggle
            bool newUpdateRateToggle = GUI.Toggle(new Rect(10, 200, 200, 25), guiUpdateRateToggle, "Dynamic Update Rate");
            if (newUpdateRateToggle != guiUpdateRateToggle)
            {
                guiUpdateRateToggle = newUpdateRateToggle;
                SendToggleCommand("update_rate", guiUpdateRateToggle);
            }

            // Status indicators
            GUI.Label(new Rect(220, 150, 100, 25), enableDynamicWindowSize ? "[ON]" : "[OFF]",
                     enableDynamicWindowSize ? style : new GUIStyle(style) { normal = { textColor = Color.red } });
            GUI.Label(new Rect(220, 175, 100, 25), enableDynamicDecayFactor ? "[ON]" : "[OFF]",
                     enableDynamicDecayFactor ? style : new GUIStyle(style) { normal = { textColor = Color.red } });
            GUI.Label(new Rect(220, 200, 100, 25), enableDynamicUpdateRate ? "[ON]" : "[OFF]",
                     enableDynamicUpdateRate ? style : new GUIStyle(style) { normal = { textColor = Color.red } });
        }

        /// <summary>
        /// Send toggle command to Python server
        /// </summary>
        /// <param name="componentType">Type of component to toggle (window_size, decay_factor, update_rate)</param>
        /// <param name="enabled">Whether to enable or disable the component</param>
        private void SendToggleCommand(string componentType, bool enabled)
        {
            if (!isInferenceConnected)
            {
                UnityEngine.Debug.LogWarning($"Cannot send toggle command - not connected to server");
                return;
            }

            try
            {
                // Create state data with toggle command
                var stateData = new StateData
                {
                    qpos = GetCurrentQPos(),
                    timestep = clientTimestep,
                    time = lastDuration,
                };

                // Set the appropriate toggle field (using int values for JsonUtility compatibility)
                switch (componentType)
                {
                    case "window_size":
                        stateData.toggle_window_size = enabled ? 1 : 0;
                        break;
                    case "decay_factor":
                        stateData.toggle_decay_factor = enabled ? 1 : 0;
                        break;
                    case "update_rate":
                        stateData.toggle_update_rate = enabled ? 1 : 0;
                        break;
                }

                // Convert to JSON and send
                string jsonData = JsonUtility.ToJson(stateData);
                byte[] data = Encoding.UTF8.GetBytes(jsonData + "END_OF_MESSAGE");

                lock (lockObject)
                {
                    if (isInferenceConnected && inferenceStream != null)
                    {
                        inferenceStream.Write(data, 0, data.Length);
                        UnityEngine.Debug.Log($"Sent toggle command: {componentType} = {enabled}");
                    }
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"Error sending toggle command: {e.Message}");
                HandleConnectionError();
            }
        }
    }
}
