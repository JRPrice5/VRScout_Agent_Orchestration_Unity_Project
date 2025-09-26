# Action Preset System

The Action Preset System allows you to record and replay combinations of VR device positions/rotations along with control events. This is useful for creating repeatable actions, testing scenarios, or automating common interactions.

## Features

- **Record Current State**: Capture HMD and controller positions/rotations along with a specified control event
- **Keyboard Bindings**: Assign optional keyboard shortcuts to trigger presets instantly
- **Persistent Storage**: Presets are saved in JSON format in `StreamingAssets/ActionPresets/action_presets.json`
- **Runtime Management**: Add, delete, and execute presets during runtime
- **Full Control Event Support**: Supports all button presses, touches, and analog values from OpenVRDeviceController

## How to Use

### 1. Setup in Unity Inspector

1. Select the GameObject with `InferenceClientKeyboardController`
2. In the **Preset Actions** section:
   - Enable `Enable Preset Actions` (enabled by default)
   - Configure keyboard shortcuts (F6-F8 by default)

### 2. Creating Presets

#### Method 1: Runtime Creation (Recommended)
1. Position your HMD and controllers where you want them
2. In the Inspector, configure the **Preset Creation Settings**:
   - `Next Preset Name`: Give your preset a unique name
   - `Next Preset Description`: Optional description
   - `Next Control Event Type`: Choose the control event (e.g., AButtonClick, TriggerValue, etc.)
   - `Next Event Is Left Controller`: Choose which controller for the event
   - `Next Event Bool/Float/Vector2 Value`: Set the event parameter based on type
   - `Next Preset Key Binding`: Optional keyboard shortcut
3. Press **F6** (or your configured `Add Preset Key`) to save the preset

#### Method 2: Direct Configuration File Editing
Edit `StreamingAssets/ActionPresets/action_presets.json` directly (advanced users)

### 3. Managing Presets

- **View Presets**: Check the `Available Presets` list in the Inspector
- **Delete Preset**: 
  1. Set `Selected Preset Index` to the preset you want to delete
  2. Press **F7** (or your configured `Delete Preset Key`)
- **Reload Presets**: Press **F8** to reload from the configuration file

### 4. Executing Presets

- **Keyboard Shortcut**: Press the key binding assigned to a preset
- **Code**: Call `ExecutePreset(presetName)` or `ExecutePresetByIndex(index)`

## Control Event Types

The system supports all control events from OpenVRDeviceController:

### Button Events (Boolean Values)
- `TriggerClick`, `GripClick`, `MenuClick`, `SystemClick`
- `JoystickClick`, `AButtonClick`, `BButtonClick`
- `TriggerTouch`, `GripTouch`, `SystemTouch`, `JoystickTouch`
- `AButtonTouch`, `BButtonTouch`, `ThumbrestTouch`

### Analog Events (Float Values)
- `TriggerValue`: Trigger pressure (0.0 - 1.0)
- `GripValue`: Grip pressure (0.0 - 1.0)

### Vector Events (Vector2 Values)
- `JoystickPosition`: Joystick X,Y position (-1.0 to 1.0)

### Special
- `None`: No control event, only apply transforms

## Default Keyboard Controls

| Key | Action |
|-----|--------|
| F6  | Add preset from current state |
| F7  | Delete selected preset |
| F8  | Reload presets from file |
| Custom | Execute preset (based on preset's key binding) |

## Configuration File Structure

```json
{
  "presets": [
    {
      "presetName": "Sample Preset",
      "description": "Example preset - press A button on left controller",
      "hmdPose": {
        "position": {"x": 0, "y": 0, "z": 0},
        "rotation": {"x": 0, "y": 0, "z": 0}
      },
      "leftControllerPose": {
        "position": {"x": -0.3, "y": 1.2, "z": 0.5},
        "rotation": {"x": 0, "y": 0, "z": 0}
      },
      "rightControllerPose": {
        "position": {"x": 0.3, "y": 1.2, "z": 0.5},
        "rotation": {"x": 0, "y": 0, "z": 0}
      },
      "controlEvent": {
        "eventType": "AButtonClick",
        "isLeftController": true,
        "boolValue": true,
        "floatValue": 0,
        "vector2Value": {"x": 0, "y": 0}
      },
      "keyBinding": "F6"
    }
  ],
  "configVersion": "1.0"
}
```

## API Reference

### Public Methods

```csharp
// Execute presets
public void ExecutePreset(string presetName)
public void ExecutePreset(ActionPreset preset)
public void ExecutePresetByIndex(int index)

// Preset management
public void AddPresetFromCurrentState()
public void DeleteSelectedPreset()
public void ReloadPresets()

// Utility
public int GetPresetCount()
public List<string> GetPresetNames()
```

## Example Usage Scenarios

1. **Testing Button Combinations**: Create presets that position controllers and press specific buttons
2. **Automated Interactions**: Record common UI interactions for automated testing
3. **Training Scenarios**: Set up specific poses for training or demonstration purposes
4. **Quick Positioning**: Instantly move to predefined positions during development

## Troubleshooting

- **Preset not saving**: Check that the preset name is unique and not empty
- **Key binding not working**: Ensure the key isn't already used by another preset or system function
- **Configuration file errors**: Check the JSON syntax in the configuration file
- **Transforms not applying**: Verify that the HMD and controller transforms are assigned in OpenVRDeviceController

## File Locations

- **Configuration**: `StreamingAssets/ActionPresets/action_presets.json`
- **Scripts**: 
  - `ActionPresetSystem.cs` - Data structures and utilities
  - `PresetConfigManager.cs` - Configuration file management
  - `InferenceClientKeyboardController.cs` - Main integration and UI
