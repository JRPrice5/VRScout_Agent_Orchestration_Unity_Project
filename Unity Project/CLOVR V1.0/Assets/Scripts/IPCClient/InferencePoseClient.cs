using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using System.IO;
using Valve.VR;
using UnityEngine.Rendering;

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

        [Header("Eye Texture Settings")]
        [Tooltip("Desired frame width in pixels.")]
        [SerializeField] private int imageWidth = 224;
        [Tooltip("Desired frame height in pixels.")]
        [SerializeField] private int imageHeight = 224;
        [Tooltip("Enable texture compression to reduce network traffic")]
        [SerializeField] private bool enableTextureCompression = true;
        [Tooltip("Use AsyncGPUReadback for more efficient texture capture")]
        [SerializeField] private bool useAsyncGPUReadback = true;
        [Tooltip("Use asynchronous coroutines for non-blocking texture processing")]
        [SerializeField] private bool useAsyncProcessing = true;

        // OpenVR system reference
        private CVRSystem _vrSystem;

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
        
        // Controller input values (stored from received actions)
        private float leftIndexTrigger = 0f;
        private float rightIndexTrigger = 0f;
        private float leftHandTrigger = 0f;
        private float rightHandTrigger = 0f;
        private float leftThumbstickX = 0f;
        private float leftThumbstickY = 0f;
        private float rightThumbstickX = 0f;
        private float rightThumbstickY = 0f;

        private void Start()
        {
            // Initialize OpenVR
            if (!OpenVR.IsRuntimeInstalled())
            {
                Debug.LogError("[InferencePoseClient] SteamVR runtime not installed!");
                return;
            }

            // Initialize OpenVR with appropriate application type
            EVRInitError initError = EVRInitError.None;
            _vrSystem = OpenVR.Init(ref initError, EVRApplicationType.VRApplication_Other);
            
            if (initError != EVRInitError.None)
            {
                string errorMsg = OpenVR.GetStringForHmdError(initError);
                Debug.LogError($"[InferencePoseClient] Failed to initialize OpenVR: {errorMsg} ({initError})");
                _vrSystem = null;
                return;
            }
            else if (_vrSystem == null)
            {
                Debug.LogError("[InferencePoseClient] OpenVR system not available after initialization!");
                return;
            }
            else
            {
                Debug.Log("[InferencePoseClient] OpenVR initialized successfully");
            }

            if (deviceController == null || deviceController.IsConnectedToDriver() == false)
            {
                Debug.LogError("[InferencePoseClient] OpenVRDeviceController not assigned or not connected to driver!");
            }

            if (headTransform == null || leftControllerTransform == null || rightControllerTransform == null)
            {
                Debug.LogError("[InferencePoseClient] One or more required transforms not assigned!");
            }

            // Start connection in a separate thread
            // Task.Run(() => ConnectToServer());
        }

        private void OnDestroy()
        {
            // Clean up resources
            shouldReconnect = false;
            DisconnectFromServer();
            
            // Shutdown OpenVR if we initialized it
            if (_vrSystem != null)
            {
                Debug.Log("[InferencePoseClient] Shutting down OpenVR");
                OpenVR.Shutdown();
                _vrSystem = null;
            }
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
                    else
                    {
                        // Increment counter when no action is applied
                        updatesSinceLastAction++;
                        
                        // After maxUpdatesBetweenSends updates without an action, retry sending state
                        if (updatesSinceLastAction >= maxUpdatesBetweenSends)
                        {
                            // Use either synchronous or asynchronous processing based on settings
                            if (useAsyncProcessing)
                            {
                                StartCoroutine(SendStateToServerAsync());
                            }
                            else
                            {
                                SendStateToServer();
                            }
                            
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

        private IEnumerator SendStateToServerAsync()
        {
            // Get the current qpos and timestep
            float[] qpos = null;
            int currentTimestep = 0;
            
            try
            {   
                qpos = GetCurrentQPos();
                
                lock (lockObject)
                {
                    currentTimestep = clientTimestep;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Error getting current state: {e.Message}");
                HandleConnectionError();
                yield break;
            }
            
            // Capture and encode the image asynchronously
            string base64Image = "";
            bool imageProcessingComplete = false;
            int textureWidth = imageWidth > 0 ? imageWidth : 224; // Default width if not set
            int textureHeight = imageHeight > 0 ? imageHeight : 224; // Default height if not set
            
            // Start the asynchronous image capture and processing
            yield return StartCoroutine(CaptureAndEncodeImageAsync((result) => {
                base64Image = result;
                imageProcessingComplete = true;
            }));
            
            // Wait for the image processing to complete
            while (!imageProcessingComplete)
            {
                yield return null;
            }
            
            try
            {
                // Create state data with texture dimensions for raw texture format
                var stateData = new StateData
                {
                    qpos = qpos,
                    image = base64Image,
                    timestep = currentTimestep,
                    imageWidth = textureWidth,
                    imageHeight = textureHeight,
                    imageFormat = "raw" // Indicate we're using raw texture data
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
                Debug.LogError($"Error sending state data asynchronously: {e.Message}");
                HandleConnectionError();
            }
        }

        /// <summary>
        /// Helper method to handle connection errors
        /// </summary>
        private void HandleConnectionError()
        {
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

        private float[] GetCurrentQPos()
        {
            // Create array to hold all state variables
            // This should match the format used during training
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
            
            // Add XR Origin position - defaulting to 0f as we don't have Origin data
            qpos.Add(0f);
            qpos.Add(0f);
            qpos.Add(0f);
            
            // Use stored controller input values from previously received actions
            
            // Add trigger values
            qpos.Add(leftIndexTrigger);
            qpos.Add(rightIndexTrigger);
            qpos.Add(leftHandTrigger);
            qpos.Add(rightHandTrigger);
            
            // Add thumbstick values
            qpos.Add(leftThumbstickX);
            qpos.Add(leftThumbstickY);
            qpos.Add(rightThumbstickX);
            qpos.Add(rightThumbstickY);
            
            return qpos.ToArray();
        }

        /// <summary>
        /// Captures and encodes the left eye image synchronously
        /// </summary>
        private string CaptureAndEncodeImage()
        {
            if (_vrSystem == null)
            {
                Debug.LogError("[InferencePoseClient] OpenVR system not available!");
                return "";
            }

            try
            {
                // Get the left eye texture directly from OpenVR
                Texture2D eyeTexture = CollectTextureFromEye(EVREye.Eye_Left);
                
                if (eyeTexture == null)
                {
                    Debug.LogError("[InferencePoseClient] Failed to collect left eye texture!");
                    return "";
                }
                
                // Process the texture (compress if needed) and encode it
                if (useAsyncGPUReadback && SystemInfo.supportsAsyncGPUReadback)
                {
                    // Use AsyncGPUReadback for more efficient texture processing
                    // For synchronous operation in this method, we'll use a simple approach
                    // that mimics the async pattern but blocks until complete
                    byte[] encodedBytes = ProcessTextureWithGPUReadback(eyeTexture);
                    if (encodedBytes != null && encodedBytes.Length > 0)
                    {
                        Destroy(eyeTexture);
                        return Convert.ToBase64String(encodedBytes);
                    }
                }
                
                // Fallback to direct texture processing
                byte[] bytes = ProcessTextureDirectly(eyeTexture);
                Destroy(eyeTexture);
                
                if (bytes != null && bytes.Length > 0)
                {
                    return Convert.ToBase64String(bytes);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error capturing eye texture: {e.Message}");
            }
            
            return "";
        }

        /// <summary>
        /// Captures and encodes the left eye image asynchronously using coroutines
        /// </summary>
        private IEnumerator CaptureAndEncodeImageAsync(Action<string> onComplete)
        {
            if (_vrSystem == null)
            {
                Debug.LogError("[InferencePoseClient] OpenVR system not available!");
                onComplete?.Invoke("");
                yield break;
            }

            Texture2D eyeTexture = null;
            
            try
            {
                // Get the left eye texture directly from OpenVR
                eyeTexture = CollectTextureFromEye(EVREye.Eye_Left);
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error collecting eye texture: {e.Message}");
                onComplete?.Invoke("");
                yield break;
            }
            
            if (eyeTexture == null)
            {
                Debug.LogError("[InferencePoseClient] Failed to collect left eye texture!");
                onComplete?.Invoke("");
                yield break;
            }
            
            // Process the texture asynchronously if supported
            if (useAsyncGPUReadback && SystemInfo.supportsAsyncGPUReadback)
            {
                // Create a local variable to capture the eyeTexture for the closure
                Texture2D textureCopy = eyeTexture;
                
                // Start the asynchronous processing
                yield return StartCoroutine(ProcessTextureWithGPUReadbackAsync(eyeTexture, (bytes) => {
                    // This callback will be executed when the GPU readback is complete
                    if (bytes != null && bytes.Length > 0)
                    {
                        string base64 = Convert.ToBase64String(bytes);
                        onComplete?.Invoke(base64);
                    }
                    else
                    {
                        onComplete?.Invoke("");
                    }
                    
                    // Clean up the texture
                    Destroy(textureCopy);
                }));
                
                // The callback will handle the completion, so we're done here
                yield break;
            }
            
            try
            {
                // Fallback to direct texture processing
                byte[] directBytes = ProcessTextureDirectly(eyeTexture);
                Destroy(eyeTexture);
                
                if (directBytes != null && directBytes.Length > 0)
                {
                    onComplete?.Invoke(Convert.ToBase64String(directBytes));
                }
                else
                {
                    onComplete?.Invoke("");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error processing texture directly: {e.Message}");
                Destroy(eyeTexture);
                onComplete?.Invoke("");
            }
        }

        /// <summary>
        /// Collects the texture from the specified eye using OpenVR
        /// </summary>
        private Texture2D CollectTextureFromEye(EVREye eye)
        {
            var tex = new Texture2D(2, 2);
            var nativeTex = System.IntPtr.Zero;
            var status = OpenVR.Compositor.GetMirrorTextureD3D11(eye, tex.GetNativeTexturePtr(), ref nativeTex);
            
            if (status == EVRCompositorError.None)
            {
                try
                {
                    uint width = 0, height = 0;
                    OpenVR.System.GetRecommendedRenderTargetSize(ref width, ref height);
                    tex = Texture2D.CreateExternalTexture((int)width, (int)height, TextureFormat.RGBA32, true, true, nativeTex);
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[InferencePoseClient] Error creating external texture: {e.Message}");
                    return null;
                }
            }
            else
            {
                Debug.LogError($"[InferencePoseClient] Error collecting eye texture: {status}");
                return null;
            }
            
            return tex;
        }
        
        /// <summary>
        /// Process texture using AsyncGPUReadback for efficient texture processing
        /// This is an asynchronous implementation using coroutines
        /// </summary>
        private IEnumerator ProcessTextureWithGPUReadbackAsync(Texture2D texIn, Action<byte[]> onComplete)
        {
            // Create a render texture as source for the readback
            RenderTexture source = null;
            AsyncGPUReadbackRequest req = default;
            bool requestInitiated = false;
            
            try
            {
                source = RenderTexture.GetTemporary(texIn.width, texIn.height, 0, RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
                source.Create();
                Graphics.Blit(texIn, source);
                
                // Request the readback
                req = AsyncGPUReadback.Request(source, 0, 0, texIn.width, 0, texIn.height, 0, source.volumeDepth, 
                    (AsyncGPUReadbackRequest request) => OnCompleteReadback(request, texIn.width, texIn.height, onComplete));
                requestInitiated = true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error in GPU readback: {e.Message}");
                onComplete?.Invoke(null);
                
                // Early cleanup if exception occurs during setup
                if (source != null)
                {
                    source.Release();
                }
                yield break; // Exit the coroutine
            }
            
            // Wait for the request to complete without blocking the main thread
            // This is outside the try block so we can use yield
            if (requestInitiated)
            {
                while (!req.done)
                {
                    yield return new WaitForEndOfFrame();
                }
            }
            
            // Cleanup after waiting
            if (source != null)
            {
                source.Release();
            }
        }

        /// <summary>
        /// Callback for when the GPU readback is complete
        /// </summary>
        private void OnCompleteReadback(AsyncGPUReadbackRequest request, int originalWidth, int originalHeight, Action<byte[]> onComplete)
        {
            if (request.hasError)
            {
                Debug.LogError("[InferencePoseClient] GPU readback error");
                onComplete?.Invoke(null);
                return;
            }
            
            try
            {
                // Apply compression if enabled
                int finalWidth = originalWidth;
                int finalHeight = originalHeight;
                
                if (enableTextureCompression && imageWidth > 0 && imageHeight > 0)
                {
                    finalWidth = imageWidth;
                    finalHeight = imageHeight;
                    
                    // Create a temporary RenderTexture for resizing
                    RenderTexture rt = RenderTexture.GetTemporary(finalWidth, finalHeight, 0, RenderTextureFormat.ARGB32);
                    
                    // Create a temporary texture to hold the original data
                    Texture2D originalTexture = new Texture2D(request.width, request.height, TextureFormat.RGBA32, false);
                    
                    // Copy the data from request
                    for (var i = 0; i < request.layerCount; i++)
                        originalTexture.SetPixels32(request.GetData<Color32>(i).ToArray(), i);
                    
                    originalTexture.Apply();
                    
                    // Blit to resize
                    Graphics.Blit(originalTexture, rt);
                    
                    // Create the final texture at the desired size
                    Texture2D resizedTexture = new Texture2D(finalWidth, finalHeight, TextureFormat.RGB24, false);
                    RenderTexture.active = rt;
                    resizedTexture.ReadPixels(new Rect(0, 0, finalWidth, finalHeight), 0, 0);
                    resizedTexture.Apply();
                    
                    // Get raw data directly
                    byte[] rawData = resizedTexture.GetRawTextureData();
                    
                    // Clean up
                    RenderTexture.active = null;
                    RenderTexture.ReleaseTemporary(rt);
                    Destroy(originalTexture);
                    Destroy(resizedTexture);
                    
                    // Pass the raw data directly
                    onComplete?.Invoke(rawData);
                }
                else
                {
                    // No compression - get raw data directly from the request
                    // Create a texture with the right format for raw data extraction
                    Texture2D texture = new Texture2D(request.width, request.height, TextureFormat.RGB24, false);
                    
                    // Copy the data
                    for (var i = 0; i < request.layerCount; i++)
                        texture.SetPixels32(request.GetData<Color32>(i).ToArray(), i);
                    
                    texture.Apply();
                    
                    // Get raw data directly
                    byte[] rawData = texture.GetRawTextureData();
                    Destroy(texture);
                    
                    onComplete?.Invoke(rawData);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error processing texture: {e.Message}");
                onComplete?.Invoke(null);
            }
        }

        /// <summary>
        /// Legacy synchronous method for backward compatibility
        /// </summary>
        private byte[] ProcessTextureWithGPUReadback(Texture2D texIn)
        {
            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                Debug.LogWarning("[InferencePoseClient] AsyncGPUReadback not supported on this platform. Using direct processing.");
                return ProcessTextureDirectly(texIn);
            }
            
            // Create a TaskCompletionSource to wait for the async operation
            var completionSource = new TaskCompletionSource<byte[]>();
            
            // Request the readback
            AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(texIn, 0, (AsyncGPUReadbackRequest req) => {
                OnCompleteReadback(req, texIn.width, texIn.height, (bytes) => {
                    completionSource.SetResult(bytes);
                });
            });
            
            // Wait for the result with a timeout
            if (completionSource.Task.Wait(1000))
            {
                return completionSource.Task.Result;
            }
            else
            {
                Debug.LogWarning("[InferencePoseClient] GPU readback timed out or had an error");
                return null;
            }
        }
        
        /// <summary>
        /// Process texture directly without AsyncGPUReadback
        /// </summary>
        private byte[] ProcessTextureDirectly(Texture2D texIn)
        {
            try
            {
                // Create a render texture for processing
                RenderTexture renderTexture = new RenderTexture(texIn.width, texIn.height, 0, RenderTextureFormat.ARGB32);
                RenderTexture.active = renderTexture;
                Graphics.Blit(texIn, renderTexture);
                
                // Apply compression if enabled
                int finalWidth = texIn.width;
                int finalHeight = texIn.height;
                TextureFormat format = TextureFormat.RGB24; // Use RGB24 for more efficient raw data
                
                if (enableTextureCompression && imageWidth > 0 && imageHeight > 0)
                {
                    finalWidth = imageWidth;
                    finalHeight = imageHeight;
                    
                    // Create a temporary RenderTexture for resizing
                    RenderTexture rt = RenderTexture.GetTemporary(finalWidth, finalHeight, 0, RenderTextureFormat.ARGB32);
                    
                    // Copy and resize the original texture to the RenderTexture
                    Graphics.Blit(texIn, rt);
                    
                    // Clean up the first render texture
                    RenderTexture.active = rt;
                    Destroy(renderTexture);
                    renderTexture = rt;
                }
                
                // Create a texture to read into with the final dimensions
                Texture2D texture = new Texture2D(finalWidth, finalHeight, format, false);
                texture.ReadPixels(new Rect(0, 0, finalWidth, finalHeight), 0, 0);
                texture.Apply();
                
                // Get raw data directly - much faster than encoding to PNG
                byte[] rawData = texture.GetRawTextureData();
                
                // Clean up
                RenderTexture.active = null;
                if (renderTexture != null)
                {
                    RenderTexture.ReleaseTemporary(renderTexture);
                }
                Destroy(texture);
                
                return rawData;
            }
            catch (Exception e)
            {
                Debug.LogError($"[InferencePoseClient] Error in direct texture processing: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Stores controller input values received from actions for use in GetCurrentQPos
        /// </summary>
        private void StoreControllerInputValues(float leftIndex, float rightIndex, float leftHand, float rightHand, 
                                              float leftThumbX, float leftThumbY, float rightThumbX, float rightThumbY)
        {
            leftIndexTrigger = leftIndex;
            rightIndexTrigger = rightIndex;
            leftHandTrigger = leftHand;
            rightHandTrigger = rightHand;
            leftThumbstickX = leftThumbX;
            leftThumbstickY = leftThumbY;
            rightThumbstickX = rightThumbX;
            rightThumbstickY = rightThumbY;
        }
        
        private void ApplyAction(float[] action)
        {
            if (action == null || action.Length == 0 || deviceController == null || deviceController.IsConnectedToDriver() == false)
            {
                Debug.LogWarning("Cannot apply action: Invalid action data or missing device controller or not connected to driver");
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
                
                // Skip XR Origin position delta (3 values)
                index += 3;
                
                // Store controller input values for use in GetCurrentQPos
                if (index + 7 < action.Length)
                {
                    // Left and right trigger values
                    float leftIndexTrigger = action[index++];
                    float rightIndexTrigger = action[index++];
                    float leftHandTrigger = action[index++];
                    float rightHandTrigger = action[index++];
                    
                    // Thumbstick values
                    float leftThumbstickX = action[index++];
                    float leftThumbstickY = action[index++];
                    float rightThumbstickX = action[index++];
                    float rightThumbstickY = action[index++];
                    
                    // Store these values for use in GetCurrentQPos
                    StoreControllerInputValues(leftIndexTrigger, rightIndexTrigger, leftHandTrigger, rightHandTrigger,
                                              leftThumbstickX, leftThumbstickY, rightThumbstickX, rightThumbstickY);
                    
                    // Set button states (true if value > 0.5)
                    frame.leftTriggerState = leftIndexTrigger > 0.5f;
                    frame.leftGripState = leftHandTrigger > 0.5f;
                    frame.rightTriggerState = rightIndexTrigger > 0.5f;
                    frame.rightGripState = rightHandTrigger > 0.5f;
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
            public int imageWidth;
            public int imageHeight;
            public string imageFormat = "raw"; // Indicates raw texture data instead of PNG/JPG
        }

        [Serializable]
        private class ActionData
        {
            public float[] action;
            public int timestep;
        }
    }
}
