using UnityEngine;
using System;
using System.Collections.Generic;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Enum defining all available control events that can be triggered in presets
    /// </summary>
    [Serializable]
    public enum PresetControlEvent
    {
        None,
        // Button clicks
        TriggerClick,
        GripClick,
        MenuClick,
        SystemClick,
        JoystickClick,
        AButtonClick,
        BButtonClick,
        // Button touches
        TriggerTouch,
        GripTouch,
        SystemTouch,
        JoystickTouch,
        AButtonTouch,
        BButtonTouch,
        ThumbrestTouch,
        // Analog values
        TriggerValue,
        GripValue,
        JoystickPosition
    }

    /// <summary>
    /// Enum defining actions that can be executed after applying a control event
    /// </summary>
    [Serializable]
    public enum PresetPostAction
    {
        None,
        StartConnection,
        StopConnection,
        ResetTransforms
    }

    /// <summary>
    /// Data structure representing device pose (position and rotation)
    /// </summary>
    [Serializable]
    public struct DevicePose
    {
        public Vector3 position;
        public Vector3 rotation; // Euler angles
        
        public DevicePose(Vector3 pos, Vector3 rot)
        {
            position = pos;
            rotation = rot;
        }
        
        public DevicePose(Transform transform)
        {
            position = transform.position;
            rotation = transform.rotation.eulerAngles;
        }
    }

    /// <summary>
    /// Data structure for control event parameters
    /// </summary>
    [Serializable]
    public struct ControlEventData
    {
        public PresetControlEvent eventType;
        public bool isLeftController;
        public bool boolValue; // For button presses/touches
        public float floatValue; // For analog values
        public Vector2 vector2Value; // For joystick position
        
        public ControlEventData(PresetControlEvent type, bool isLeft, bool value)
        {
            eventType = type;
            isLeftController = isLeft;
            boolValue = value;
            floatValue = 0f;
            vector2Value = Vector2.zero;
        }
        
        public ControlEventData(PresetControlEvent type, bool isLeft, float value)
        {
            eventType = type;
            isLeftController = isLeft;
            boolValue = false;
            floatValue = value;
            vector2Value = Vector2.zero;
        }
        
        public ControlEventData(PresetControlEvent type, bool isLeft, Vector2 value)
        {
            eventType = type;
            isLeftController = isLeft;
            boolValue = false;
            floatValue = 0f;
            vector2Value = value;
        }
    }

    /// <summary>
    /// Complete action preset containing poses and control event
    /// </summary>
    [Serializable]
    public class ActionPreset
    {
        [Header("Preset Info")]
        public string presetName;
        public string description;
        
        [Header("Device Poses")]
        public DevicePose hmdPose;
        public DevicePose leftControllerPose;
        public DevicePose rightControllerPose;
        
        [Header("Control Event")]
        public ControlEventData controlEvent;
        
        [Header("Post-Control Action")]
        public PresetPostAction postAction = PresetPostAction.None;
        
        [Header("Keyboard Binding")]
        public KeyCode keyBinding = KeyCode.None;
        
        public ActionPreset()
        {
            presetName = "New Preset";
            description = "";
            hmdPose = new DevicePose();
            leftControllerPose = new DevicePose();
            rightControllerPose = new DevicePose();
            controlEvent = new ControlEventData();
            postAction = PresetPostAction.None;
            keyBinding = KeyCode.None;
        }
        
        public ActionPreset(string name, DevicePose hmd, DevicePose leftCtrl, DevicePose rightCtrl, ControlEventData ctrlEvent, KeyCode key = KeyCode.None, PresetPostAction postAct = PresetPostAction.None)
        {
            presetName = name;
            description = "";
            hmdPose = hmd;
            leftControllerPose = leftCtrl;
            rightControllerPose = rightCtrl;
            controlEvent = ctrlEvent;
            postAction = postAct;
            keyBinding = key;
        }
    }

    /// <summary>
    /// Configuration container for all action presets
    /// </summary>
    [Serializable]
    public class PresetConfiguration
    {
        public List<ActionPreset> presets;
        public string configVersion = "1.0";
        
        public PresetConfiguration()
        {
            presets = new List<ActionPreset>();
        }
    }

    /// <summary>
    /// Utility class for executing control events through OpenVRDeviceController
    /// </summary>
    public static class ControlEventExecutor
    {
        /// <summary>
        /// Execute a control event using the provided OpenVRDeviceController
        /// </summary>
        public static void ExecuteControlEvent(OpenVRDeviceController deviceController, ControlEventData eventData)
        {
            if (deviceController == null)
            {
                Debug.LogError("[ControlEventExecutor] OpenVRDeviceController is null");
                return;
            }

            switch (eventData.eventType)
            {
                case PresetControlEvent.None:
                    // No action
                    break;
                    
                // Button clicks
                case PresetControlEvent.TriggerClick:
                    deviceController.SetTriggerClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.GripClick:
                    deviceController.SetGripClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.MenuClick:
                    deviceController.SetMenuClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.SystemClick:
                    deviceController.SetSystemClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.JoystickClick:
                    deviceController.SetJoystickClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.AButtonClick:
                    deviceController.SetAButtonClick(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.BButtonClick:
                    deviceController.SetBButtonClick(eventData.isLeftController, eventData.boolValue);
                    break;
                    
                // Button touches
                case PresetControlEvent.TriggerTouch:
                    deviceController.SetTriggerTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.GripTouch:
                    deviceController.SetGripTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.SystemTouch:
                    deviceController.SetSystemTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.JoystickTouch:
                    deviceController.SetJoystickTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.AButtonTouch:
                    deviceController.SetAButtonTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.BButtonTouch:
                    deviceController.SetBButtonTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                case PresetControlEvent.ThumbrestTouch:
                    deviceController.SetThumbrestTouch(eventData.isLeftController, eventData.boolValue);
                    break;
                    
                // Analog values
                case PresetControlEvent.TriggerValue:
                    deviceController.SetTriggerValue(eventData.isLeftController, eventData.floatValue);
                    break;
                case PresetControlEvent.GripValue:
                    deviceController.SetGripValue(eventData.isLeftController, eventData.floatValue);
                    break;
                case PresetControlEvent.JoystickPosition:
                    deviceController.SetJoystickPosition(eventData.isLeftController, eventData.vector2Value.x, eventData.vector2Value.y);
                    break;
                    
                default:
                    Debug.LogWarning($"[ControlEventExecutor] Unknown control event type: {eventData.eventType}");
                    break;
            }
        }
    }
}
