using UnityEngine;
using CLOVR.IPCClient;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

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

        [Header("Preset Actions")]
        [Tooltip("Enable preset action system")]
        [SerializeField] private bool enablePresetActions = true;
        
        [Tooltip("Key to add a new preset from current transforms and control event")]
        [SerializeField] private KeyCode addPresetKey = KeyCode.F6;
        
        [Tooltip("Key to delete the selected preset")]
        [SerializeField] private KeyCode deletePresetKey = KeyCode.F7;
        
        [Tooltip("Key to reload presets from configuration file")]
        [SerializeField] private KeyCode reloadPresetsKey = KeyCode.F8;
        
        [Header("Preset Creation Settings")]
        [Tooltip("Name for the next preset to be created")]
        [SerializeField] private string nextPresetName = "New Preset";
        
        [Tooltip("Description for the next preset to be created")]
        [SerializeField] private string nextPresetDescription = "";
        
        [Tooltip("Control event type for the next preset")]
        [SerializeField] private PresetControlEvent nextControlEventType = PresetControlEvent.AButtonClick;
        
        [Tooltip("Is left controller for the next preset control event")]
        [SerializeField] private bool nextEventIsLeftController = true;
        
        [Tooltip("Boolean value for the next preset control event (for button presses/touches)")]
        [SerializeField] private bool nextEventBoolValue = true;
        
        [Tooltip("Float value for the next preset control event (for analog values)")]
        [SerializeField] private float nextEventFloatValue = 1.0f;
        
        [Tooltip("Vector2 value for the next preset control event (for joystick position)")]
        [SerializeField] private Vector2 nextEventVector2Value = Vector2.zero;
        
        [Tooltip("Keyboard binding for the next preset")]
        [SerializeField] private KeyCode nextPresetKeyBinding = KeyCode.None;
        
        [Header("Preset Management")]
        [Tooltip("List of available presets (read-only, managed by configuration file)")]
        [SerializeField] private List<string> availablePresets = new List<string>();
        
        [Tooltip("Index of currently selected preset for deletion")]
        [SerializeField] private int selectedPresetIndex = 0;

        [Header("Status")]
        [SerializeField] private bool showDebugLogs = true;

        // Preset system variables
        private PresetConfiguration presetConfig;
        private Dictionary<KeyCode, string> keyBindingToPreset = new Dictionary<KeyCode, string>();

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

            // Initialize preset system
            if (enablePresetActions)
            {
                InitializePresetSystem();
            }

            LogDebug("InferenceClientKeyboardController initialized.");
            LogDebug($"Press {startConnectionKey} to start connection");
            LogDebug($"Press {stopConnectionKey} to stop connection");
            LogDebug($"Press {toggleAutomaticUpdatesKey} to toggle automatic updates");
            LogDebug($"Press {resetTransformsKey} to reset transforms to preset positions");
            LogDebug($"Press {resumeTrainingKey} to resume training (A button hold 0.1s on {(resumeOnLeftController ? "LEFT" : "RIGHT")} controller)");
            
            if (enablePresetActions)
            {
                LogDebug($"Press {addPresetKey} to add new preset from current transforms");
                LogDebug($"Press {deletePresetKey} to delete selected preset");
                LogDebug($"Press {reloadPresetsKey} to reload presets from file");
                LogDebug($"Loaded {availablePresets.Count} presets with key bindings");
            }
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
            
            // Check for preset system keys
            if (enablePresetActions)
            {
                // Check for add preset key
                if (Input.GetKeyDown(addPresetKey))
                {
                    AddPresetFromCurrentState();
                }
                
                // Check for delete preset key
                if (Input.GetKeyDown(deletePresetKey))
                {
                    DeleteSelectedPreset();
                }
                
                // Check for reload presets key
                if (Input.GetKeyDown(reloadPresetsKey))
                {
                    ReloadPresets();
                }
                
                // Check for preset key bindings
                CheckPresetKeyBindings();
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
        
        #region Preset System
        
        /// <summary>
        /// Initialize the preset system by loading configuration and setting up key bindings
        /// </summary>
        private void InitializePresetSystem()
        {
            try
            {
                presetConfig = PresetConfigManager.LoadConfiguration();
                RefreshAvailablePresets();
                SetupKeyBindings();
                LogDebug($"Preset system initialized with {presetConfig.presets.Count} presets");
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Failed to initialize preset system: {e.Message}");
                enablePresetActions = false;
            }
        }
        
        /// <summary>
        /// Refresh the available presets list for the Inspector
        /// </summary>
        private void RefreshAvailablePresets()
        {
            availablePresets.Clear();
            if (presetConfig != null)
            {
                foreach (var preset in presetConfig.presets)
                {
                    availablePresets.Add($"{preset.presetName} ({preset.keyBinding})");
                }
            }
        }
        
        /// <summary>
        /// Setup key bindings dictionary for quick lookup
        /// </summary>
        private void SetupKeyBindings()
        {
            keyBindingToPreset.Clear();
            if (presetConfig != null)
            {
                foreach (var preset in presetConfig.presets)
                {
                    if (preset.keyBinding != KeyCode.None)
                    {
                        keyBindingToPreset[preset.keyBinding] = preset.presetName;
                    }
                }
            }
        }
        
        /// <summary>
        /// Check for preset key binding inputs
        /// </summary>
        private void CheckPresetKeyBindings()
        {
            foreach (var kvp in keyBindingToPreset)
            {
                if (Input.GetKeyDown(kvp.Key))
                {
                    ExecutePreset(kvp.Value);
                    break;
                }
            }
        }
        
        /// <summary>
        /// Add a new preset from the current transform states and specified control event
        /// </summary>
        public void AddPresetFromCurrentState()
        {
            try
            {
                // Validate preset name
                if (string.IsNullOrEmpty(nextPresetName.Trim()))
                {
                    LogDebug("Cannot add preset: preset name is empty");
                    return;
                }
                
                // Check if preset already exists
                if (PresetConfigManager.PresetExists(nextPresetName))
                {
                    LogDebug($"Cannot add preset: preset '{nextPresetName}' already exists");
                    return;
                }
                
                // Capture current transforms
                DevicePose hmdPose = new DevicePose();
                DevicePose leftCtrlPose = new DevicePose();
                DevicePose rightCtrlPose = new DevicePose();
                
                if (deviceController.hmdTransform != null)
                    hmdPose = new DevicePose(deviceController.hmdTransform);
                    
                if (deviceController.leftControllerTransform != null)
                    leftCtrlPose = new DevicePose(deviceController.leftControllerTransform);
                    
                if (deviceController.rightControllerTransform != null)
                    rightCtrlPose = new DevicePose(deviceController.rightControllerTransform);
                
                // Create control event data based on type
                ControlEventData controlEvent;
                switch (nextControlEventType)
                {
                    case PresetControlEvent.TriggerValue:
                    case PresetControlEvent.GripValue:
                        controlEvent = new ControlEventData(nextControlEventType, nextEventIsLeftController, nextEventFloatValue);
                        break;
                    case PresetControlEvent.JoystickPosition:
                        controlEvent = new ControlEventData(nextControlEventType, nextEventIsLeftController, nextEventVector2Value);
                        break;
                    default:
                        controlEvent = new ControlEventData(nextControlEventType, nextEventIsLeftController, nextEventBoolValue);
                        break;
                }
                
                // Create and add the preset
                ActionPreset newPreset = new ActionPreset(
                    nextPresetName,
                    hmdPose,
                    leftCtrlPose,
                    rightCtrlPose,
                    controlEvent,
                    nextPresetKeyBinding
                );
                newPreset.description = nextPresetDescription;
                
                if (PresetConfigManager.AddPreset(newPreset))
                {
                    LogDebug($"Added new preset: {nextPresetName}");
                    ReloadPresets();
                    
                    // Clear the next preset name for convenience
                    nextPresetName = "New Preset";
                    nextPresetDescription = "";
                }
                else
                {
                    LogDebug($"Failed to add preset: {nextPresetName}");
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error adding preset: {e.Message}");
            }
        }
        
        /// <summary>
        /// Delete the currently selected preset
        /// </summary>
        public void DeleteSelectedPreset()
        {
            try
            {
                if (presetConfig == null || presetConfig.presets.Count == 0)
                {
                    LogDebug("No presets available to delete");
                    return;
                }
                
                if (selectedPresetIndex < 0 || selectedPresetIndex >= presetConfig.presets.Count)
                {
                    LogDebug($"Invalid preset index: {selectedPresetIndex}");
                    return;
                }
                
                string presetName = presetConfig.presets[selectedPresetIndex].presetName;
                
                if (PresetConfigManager.RemovePreset(presetName))
                {
                    LogDebug($"Deleted preset: {presetName}");
                    ReloadPresets();
                    
                    // Adjust selected index if necessary
                    if (selectedPresetIndex >= presetConfig.presets.Count)
                    {
                        selectedPresetIndex = Mathf.Max(0, presetConfig.presets.Count - 1);
                    }
                }
                else
                {
                    LogDebug($"Failed to delete preset: {presetName}");
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error deleting preset: {e.Message}");
            }
        }
        
        /// <summary>
        /// Reload presets from the configuration file
        /// </summary>
        public void ReloadPresets()
        {
            try
            {
                presetConfig = PresetConfigManager.LoadConfiguration();
                RefreshAvailablePresets();
                SetupKeyBindings();
                LogDebug($"Reloaded {presetConfig.presets.Count} presets");
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error reloading presets: {e.Message}");
            }
        }
        
        /// <summary>
        /// Execute a preset by name
        /// </summary>
        public void ExecutePreset(string presetName)
        {
            try
            {
                ActionPreset preset = PresetConfigManager.GetPreset(presetName);
                if (preset == null)
                {
                    LogDebug($"Preset not found: {presetName}");
                    return;
                }
                
                ExecutePreset(preset);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error executing preset by name: {e.Message}");
            }
        }
        
        /// <summary>
        /// Execute a preset by applying its transforms and control event
        /// </summary>
        public void ExecutePreset(ActionPreset preset)
        {
            try
            {
                if (preset == null)
                {
                    LogDebug("Cannot execute null preset");
                    return;
                }
                
                LogDebug($"Executing preset: {preset.presetName}");
                
                // Apply transforms
                if (deviceController.hmdTransform != null)
                {
                    deviceController.hmdTransform.position = preset.hmdPose.position;
                    deviceController.hmdTransform.rotation = Quaternion.Euler(preset.hmdPose.rotation);
                }
                
                if (deviceController.leftControllerTransform != null)
                {
                    deviceController.leftControllerTransform.position = preset.leftControllerPose.position;
                    deviceController.leftControllerTransform.rotation = Quaternion.Euler(preset.leftControllerPose.rotation);
                }
                
                if (deviceController.rightControllerTransform != null)
                {
                    deviceController.rightControllerTransform.position = preset.rightControllerPose.position;
                    deviceController.rightControllerTransform.rotation = Quaternion.Euler(preset.rightControllerPose.rotation);
                }
                
                // Apply small delay to ensure transforms are processed before control event
                StartCoroutine(ExecuteControlEventAfterDelay(preset.controlEvent, 0.1f));
                
                LogDebug($"Preset '{preset.presetName}' executed successfully");
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error executing preset: {e.Message}");
            }
        }
        
        /// <summary>
        /// Execute preset by index
        /// </summary>
        public void ExecutePresetByIndex(int index)
        {
            try
            {
                if (presetConfig == null || index < 0 || index >= presetConfig.presets.Count)
                {
                    LogDebug($"Invalid preset index: {index}");
                    return;
                }
                
                ExecutePreset(presetConfig.presets[index]);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[InferenceClientKeyboardController] Error executing preset by index: {e.Message}");
            }
        }
        
        /// <summary>
        /// Get the number of available presets
        /// </summary>
        public int GetPresetCount()
        {
            return presetConfig?.presets.Count ?? 0;
        }
        
        /// <summary>
        /// Get all preset names
        /// </summary>
        public List<string> GetPresetNames()
        {
            return PresetConfigManager.GetPresetNames();
        }
        
        /// <summary>
        /// Execute control event after a specified delay (non-blocking)
        /// </summary>
        private IEnumerator ExecuteControlEventAfterDelay(ControlEventData controlEvent, float delay)
        {
            yield return new WaitForSeconds(delay);
            
            // Execute control event if it's not None
            if (controlEvent.eventType != PresetControlEvent.None)
            {
                ControlEventExecutor.ExecuteControlEvent(deviceController, controlEvent);
                LogDebug($"Control event {controlEvent.eventType} executed after {delay}s delay");
            }
        }
        
        #endregion
    }
}
