using UnityEngine;
using CLOVR.IPCClient;
using System.Collections;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Keyboard controller for InferencePoseClient.
    /// Provides keyboard shortcuts to start/stop connections and toggle OpenVRDeviceController settings.
    /// </summary>
    public class InferenceClientKeyboardController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Reference to the InferencePoseClient component")]
        [SerializeField] private InferencePoseClient inferenceClient;
        
        [Tooltip("Reference to the OpenVRDeviceController component")]
        [SerializeField] private OpenVRDeviceController deviceController;

        [Header("Keyboard Controls")]
        [Tooltip("Key to start the connection to the inference server")]
        [SerializeField] private KeyCode startConnectionKey = KeyCode.F1;
        
        [Tooltip("Key to stop the connection to the inference server")]
        [SerializeField] private KeyCode stopConnectionKey = KeyCode.F2;
        
        [Tooltip("Key to toggle automatic pose updates in OpenVRDeviceController")]
        [SerializeField] private KeyCode toggleAutomaticUpdatesKey = KeyCode.F3;
        
        [Tooltip("Key to reset transforms to preset positions and rotations")]
        [SerializeField] private KeyCode resetTransformsKey = KeyCode.F4;

        [Tooltip("Key to resume training: holds A button for 0.1s then resumes inference connection")]
        [SerializeField] private KeyCode resumeTrainingKey = KeyCode.F5;

        [Tooltip("If true, use LEFT controller for the A button press; otherwise use RIGHT controller")]
        [SerializeField] private bool resumeOnLeftController = false;

        [Header("Status")]
        [SerializeField] private bool showDebugLogs = true;

        private void Start()
        {
            // Validate references
            if (inferenceClient == null)
            {
                Debug.LogError("[InferenceClientKeyboardController] InferencePoseClient reference is missing!");
                enabled = false;
                return;
            }

            if (deviceController == null)
            {
                Debug.LogError("[InferenceClientKeyboardController] OpenVRDeviceController reference is missing!");
                enabled = false;
                return;
            }

            LogDebug("InferenceClientKeyboardController initialized.");
            LogDebug($"Press {startConnectionKey} to start connection");
            LogDebug($"Press {stopConnectionKey} to stop connection");
            LogDebug($"Press {toggleAutomaticUpdatesKey} to toggle automatic updates");
            LogDebug($"Press {resetTransformsKey} to reset transforms to preset positions");
            LogDebug($"Press {resumeTrainingKey} to resume training (A button hold 0.1s on {(resumeOnLeftController ? "LEFT" : "RIGHT")} controller)");
        }

        private void Update()
        {
            // Check for start connection key
            if (Input.GetKeyDown(startConnectionKey))
            {
                StartConnection();
            }

            // Check for stop connection key
            if (Input.GetKeyDown(stopConnectionKey))
            {
                StopConnection();
            }

            // Check for toggle automatic updates key
            if (Input.GetKeyDown(toggleAutomaticUpdatesKey))
            {
                ToggleAutomaticUpdates();
            }
            
            // Check for reset transforms key
            if (Input.GetKeyDown(resetTransformsKey))
            {
                ResetTransforms();
            }

            // Check for resume training key
            if (Input.GetKeyDown(resumeTrainingKey))
            {
                ResumeTraining();
            }
        }

        /// <summary>
        /// Start the connection to the inference server
        /// </summary>
        public void StartConnection()
        {
            // First ensure automatic updates are disabled in OpenVRDeviceController
            if (deviceController.enableAutomaticUpdates)
            {
                deviceController.enableAutomaticUpdates = false;
                LogDebug("Disabled automatic updates in OpenVRDeviceController");
            }

            // Then start the connection
            inferenceClient.StartConnection();
            LogDebug("Started connection to inference server");
        }

        /// <summary>
        /// Stop the connection to the inference server
        /// </summary>
        public void StopConnection()
        {
            inferenceClient.StopConnection();
            LogDebug("Stopped connection to inference server");
            // Enable automatic updates in OpenVRDeviceController
            deviceController.enableAutomaticUpdates = true;
            LogDebug("Enabled automatic updates in OpenVRDeviceController");
        }

        /// <summary>
        /// Resume training: hold A button for 0.1s, then set inference connection as active
        /// </summary>
        public void ResumeTraining()
        {
            StartCoroutine(HoldAButtonThenResume());
        }

        private IEnumerator HoldAButtonThenResume()
        {
            // Press and hold A button
            deviceController.SetAButtonClick(resumeOnLeftController, true);
            yield return new WaitForSeconds(0.1f);
            // Release A button
            deviceController.SetAButtonClick(resumeOnLeftController, false);

            // Mark inference client as connected
            inferenceClient.IsConnected = true;
            LogDebug("Resume training triggered: A button held for 0.1s and inference marked connected");
        }

        /// <summary>
        /// Toggle automatic pose updates in OpenVRDeviceController
        /// </summary>
        public void ToggleAutomaticUpdates()
        {
            deviceController.enableAutomaticUpdates = !deviceController.enableAutomaticUpdates;
            LogDebug($"Toggled automatic updates: {(deviceController.enableAutomaticUpdates ? "Enabled" : "Disabled")}");
        }

        /// <summary>
        /// Reset HMD and controller transforms to their preset positions and rotations
        /// </summary>
        public void ResetTransforms()
        {
            deviceController.ResetTransformsToPreset();
            LogDebug("Reset all transforms to preset positions and rotations");
        }

        /// <summary>
        /// Log debug message if debug logging is enabled
        /// </summary>
        private void LogDebug(string message)
        {
            if (showDebugLogs)
            {
                Debug.Log($"[InferenceClientKeyboardController] {message}");
            }
        }
    }
}
