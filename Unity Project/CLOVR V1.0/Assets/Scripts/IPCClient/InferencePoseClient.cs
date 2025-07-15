using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using System.IO;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Client for communicating with a Python inference server.
    /// Sends real-time poses and left eye images to the server and applies received pose actions to virtual OpenVR devices.
    /// </summary>
    public class InferencePoseClient : MonoBehaviour
    {
        [Header("Network Settings")]
        [SerializeField] private string serverIP = "127.0.0.1";
        [SerializeField] private int serverPort = 5556;
        [SerializeField] private float connectionRetryInterval = 5.0f;

        [Header("Camera Settings")]
        [SerializeField] private Camera leftEyeCamera;
        [Tooltip("Desired frame width in pixels.")]
        [SerializeField] private int imageWidth = 224;
        [Tooltip("Desired frame height in pixels.")]
        [SerializeField] private int imageHeight = 224;
        [Tooltip("Enable texture compression to reduce network traffic")]
        [SerializeField] private bool enableTextureCompression = true;

        [Header("Update Frequency Settings")]
        [SerializeField] [Range(1, 120)] private int targetFrameRate = 30;
        [SerializeField] [Tooltip("How frequently to send state and apply actions (in seconds)")]
        private float updateInterval = 0.033f; // Default for ~30Hz
        private float updateTimer = 0f;
        private int updatesSinceLastAction = 0; // Counter for updates without action
        [SerializeField] [Tooltip("Number of updates to wait before retrying state send")]
        private int maxUpdatesBetweenSends = 3; // Retry sending state after this many updates

        [Header("OpenVR Device Controller")]
        [SerializeField] private OpenVRDeviceController deviceController;

        [Header("VR Components")]
        [SerializeField] private Transform headTransform;
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;

        // Socket and connection variables
        private TcpClient client;
        private NetworkStream stream;
        private bool isConnected = false;
        private Thread receiveThread;
        private readonly object lockObject = new object();
        private bool shouldReconnect = true;

        // Action data received from Python
        private float[] latestAction;

        // Timestep synchronization
        private int clientTimestep = 0;
        private Dictionary<int, float[]> actionQueue = new Dictionary<int, float[]>();
        private int maxQueueSize = 10; // Limit queue size to prevent memory issues

        // Status properties
        public bool IsConnected => isConnected;
        public int CurrentTimestep => clientTimestep;
        public int QueuedActions => actionQueue.Count;

        private void Start()
        {
            // Validate required components
            if (leftEyeCamera == null)
            {
                Debug.LogError("[InferencePoseClient] Left eye camera not assigned!");
            }

            if (deviceController == null)
            {
                Debug.LogError("[InferencePoseClient] OpenVRDeviceController not assigned!");
            }

            if (headTransform == null || leftControllerTransform == null || rightControllerTransform == null)
            {
                Debug.LogError("[InferencePoseClient] One or more required transforms not assigned!");
            }

            // Start connection in a separate thread
            Task.Run(() => ConnectToServer());
        }

        private void OnDestroy()
        {
            // Clean up resources
            shouldReconnect = false;
            DisconnectFromServer();
        }

        private void Update()
        {
            // Update timer
            updateTimer += Time.deltaTime;
            
            // Check if it's time to update based on the target frame rate
            if (updateTimer >= updateInterval)
            {
                // Reset timer
                updateTimer = 0f;
                
                bool actionApplied = false;
                lock (lockObject)
                {
                    // Check if we have an action for the current timestep in the queue
                    if (actionQueue.ContainsKey(clientTimestep))
                    {
                        ApplyAction(actionQueue[clientTimestep]);
                        Debug.Log($"Applied action for timestep {clientTimestep}");
                        
                        actionQueue.Remove(clientTimestep); // Remove used action
                        // Increment client timestep
                        clientTimestep++;
                        // Flag that we applied an action this update
                        actionApplied = true;
                    }
                }

                if (isConnected)
                {
                    // Send state to server when:
                    // 1. An action was just applied, OR
                    // 2. We've gone maxUpdatesBetweenSends updates without applying an action
                    if (actionApplied)
                    {
                        // Reset counter when action is applied
                        updatesSinceLastAction = 0;
                        SendStateToServer();
                    }
                    else
                    {
                        // Increment counter when no action is applied
                        updatesSinceLastAction++;
                        
                        // After maxUpdatesBetweenSends updates without an action, retry sending state
                        if (updatesSinceLastAction >= maxUpdatesBetweenSends)
                        {
                            SendStateToServer();
                            Debug.Log($"Retry sending state after {maxUpdatesBetweenSends} updates without action");
                            updatesSinceLastAction = 0; // Reset counter after retry
                        }
                    }
                }
            }
        }

        private void ConnectToServer()
        {
            while (shouldReconnect)
            {
                try
                {
                    DisconnectFromServer(); // Ensure we're disconnected first

                    Debug.Log($"Connecting to inference server at {serverIP}:{serverPort}...");
                    client = new TcpClient();
                    client.Connect(serverIP, serverPort);
                    
                    lock (lockObject)
                    {
                        stream = client.GetStream();
                        isConnected = true;
                    }
                    
                    Debug.Log("Connected to inference server!");

                    // Start receiving data
                    receiveThread = new Thread(ReceiveData);
                    receiveThread.IsBackground = true;
                    receiveThread.Start();

                    // Exit the reconnection loop
                    break;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Failed to connect to server: {e.Message}");
                    Debug.Log($"Retrying in {connectionRetryInterval} seconds...");
                    Thread.Sleep((int)(connectionRetryInterval * 1000));
                }
            }
        }

        private void DisconnectFromServer()
        {
            lock (lockObject)
            {
                isConnected = false;
            }
            
            // Stop and clean up receive thread
            if (receiveThread != null && receiveThread.IsAlive)
            {
                try
                {
                    receiveThread.Join(1000); // Wait up to 1 second for thread to finish
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Error stopping receive thread: {e.Message}");
                }
                receiveThread = null;
            }
            
            // Close network stream
            if (stream != null)
            {
                try
                {
                    stream.Close();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Error closing network stream: {e.Message}");
                }
                stream = null;
            }
            
            // Close client
            if (client != null)
            {
                try
                {
                    client.Close();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Error closing client: {e.Message}");
                }
                client = null;
            }
            
            Debug.Log("Disconnected from server");
        }

        private void ReceiveData()
        {
            byte[] buffer = new byte[4096];
            StringBuilder messageBuilder = new StringBuilder();
            
            while (isConnected)
            {
                try
                {
                    lock (lockObject)
                    {
                        if (!isConnected || stream == null)
                        {
                            break;
                        }
                    }
                    
                    int bytesRead = stream.Read(buffer, 0, buffer.Length);
                    if (bytesRead == 0)
                    {
                        // Connection closed
                        Debug.Log("Server closed connection");
                        break;
                    }
                    
                    // Convert bytes to string
                    string data = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    messageBuilder.Append(data);
                    
                    // Process complete messages
                    ProcessBuffer(messageBuilder);
                }
                catch (Exception e)
                {
                    Debug.LogError($"Error receiving data: {e.Message}");
                    break;
                }
            }
            
            // Connection lost, attempt to reconnect
            lock (lockObject)
            {
                isConnected = false;
            }
            
            if (shouldReconnect)
            {
                Debug.Log("Connection lost. Attempting to reconnect...");
                Task.Run(() => ConnectToServer());
            }
        }

        private void ProcessBuffer(StringBuilder buffer)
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
                ProcessMessage(message);
            }
        }

        private void ProcessMessage(string message)
        {
            try
            {
                // Parse the JSON message
                ActionData actionData = JsonUtility.FromJson<ActionData>(message);
                
                if (actionData != null && actionData.action != null)
                {
                    lock (lockObject)
                    {
                        // Add the action to the queue with its timestep
                        actionQueue[actionData.timestep] = actionData.action;
                        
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
                            actionQueue.Remove(oldestTimestep);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Error processing message: {e.Message}");
            }
        }

        private void SendStateToServer()
        {
            try
            {   
                // Create state data
                var stateData = new StateData
                {
                    qpos = GetCurrentQPos(),
                    image = CaptureAndEncodeImage(),
                    timestep = clientTimestep
                };

                // Convert to JSON
                string jsonData = JsonUtility.ToJson(stateData);
                
                // Send data to server
                byte[] data = Encoding.UTF8.GetBytes(jsonData + "END_OF_MESSAGE");
                
                lock (lockObject)
                {
                    if (isConnected && stream != null)
                    {
                        stream.Write(data, 0, data.Length);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Error sending state data: {e.Message}");
                lock (lockObject)
                {
                    isConnected = false;
                }
                
                // Attempt to reconnect
                if (shouldReconnect)
                {
                    Task.Run(() => ConnectToServer());
                }
            }
        }

        private float[] GetCurrentQPos()
        {
            // Create array to hold all state variables
            List<float> qpos = new List<float>();
            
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
            
            return qpos.ToArray();
        }

        private string CaptureAndEncodeImage()
        {
            if (leftEyeCamera == null)
            {
                Debug.LogError("Left eye camera not assigned!");
                return "";
            }

            // Create a render texture with the desired dimensions
            RenderTexture renderTexture = new RenderTexture(imageWidth, imageHeight, 24);
            
            // Store the camera's current target texture
            RenderTexture currentRT = leftEyeCamera.targetTexture;
            
            // Set the camera to render to our texture
            leftEyeCamera.targetTexture = renderTexture;
            
            // Render the camera view to the render texture
            leftEyeCamera.Render();
            
            // Create a new texture to read the pixels into
            Texture2D texture = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            
            // Store the active render texture
            RenderTexture prevRT = RenderTexture.active;
            
            // Set the render texture as active
            RenderTexture.active = renderTexture;
            
            // Read the pixels from the render texture to the texture
            texture.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0);
            texture.Apply();
            
            // Apply compression if enabled
            if (enableTextureCompression)
            {
                // Create a temporary RenderTexture for resizing
                RenderTexture rt = RenderTexture.GetTemporary(imageWidth, imageHeight);
                RenderTexture.active = rt;
                
                // Copy and resize the original texture to the RenderTexture
                Graphics.Blit(texture, rt);
                
                // Read the resized texture back
                Texture2D compressedTexture = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
                compressedTexture.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0);
                compressedTexture.Apply();
                
                // Clean up
                RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
                Destroy(texture);
                
                texture = compressedTexture;
            }
            
            // Encode the texture to a PNG or JPG
            byte[] bytes = texture.EncodeToPNG();
            
            // Restore the camera's target texture
            leftEyeCamera.targetTexture = currentRT;
            
            // Restore the active render texture
            RenderTexture.active = prevRT;
            
            // Clean up
            Destroy(texture);
            Destroy(renderTexture);
            
            // Convert to base64 for JSON transmission
            return Convert.ToBase64String(bytes);
        }

        private void ApplyAction(float[] action)
        {
            if (action == null || action.Length == 0 || deviceController == null)
            {
                Debug.LogWarning("Cannot apply action: Invalid action data or missing device controller");
                return;
            }

            try
            {
                // Create a PoseReplayFrame from the action data
                var frame = new XRT_OVR_Grabber.PoseReplayFrame();
                
                int index = 0;
                
                // Parse HMD position and rotation
                frame.hmdPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.hmdRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);
                
                // Parse left controller position and rotation
                frame.leftControllerPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.leftControllerRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);
                
                // Parse right controller position and rotation
                frame.rightControllerPosition = new Vector3(action[index++], action[index++], action[index++]);
                frame.rightControllerRotation = new Quaternion(action[index++], action[index++], action[index++], action[index++]);
                
                // Parse button states if available
                if (index + 3 < action.Length)
                {
                    // Left controller buttons
                    float leftTrigger = action[index++];
                    float leftGrip = action[index++];
                    
                    // Right controller buttons
                    float rightTrigger = action[index++];
                    float rightGrip = action[index++];
                    
                    // Set button states (true if value > 0.5)
                    frame.leftTriggerState = leftTrigger > 0.5f;
                    frame.leftGripState = leftGrip > 0.5f;
                    frame.rightTriggerState = rightTrigger > 0.5f;
                    frame.rightGripState = rightGrip > 0.5f;
                }
                
                // Apply the pose to OpenVR devices
                deviceController.ApplyPoseToOpenVR(frame);
            }
            catch (Exception e)
            {
                Debug.LogError($"Error applying action: {e.Message}");
            }
        }

        #region Public Control Methods

        /// <summary>
        /// Start the connection to the inference server
        /// </summary>
        public void StartConnection()
        {
            shouldReconnect = true;
            if (!isConnected)
            {
                Task.Run(() => ConnectToServer());
            }
        }

        /// <summary>
        /// Stop the connection to the inference server
        /// </summary>
        public void StopConnection()
        {
            shouldReconnect = false;
            DisconnectFromServer();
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
            public string image;
            public int timestep;
        }

        [Serializable]
        private class ActionData
        {
            public float[] action;
            public int timestep;
        }
    }
}
