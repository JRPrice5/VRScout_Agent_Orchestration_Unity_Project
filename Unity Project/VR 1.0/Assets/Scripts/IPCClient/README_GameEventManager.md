# GameEventManager Documentation

## Overview

The GameEventManager is a powerful system for creating user-defined game events that respond to changes in the VR system status. It monitors properties from the InferencePoseClient and can trigger various actions including executing presets, sending TCP messages to the chat agent, and logging events.

## Components

### Core Files
- **GameEventSystem.cs** - Data structures and enums for game events
- **GameEventManager.cs** - Main manager component
- **GameEventManagerExtensions.cs** - Additional functionality and TCP communication
- **game_event_client.py** - Python client for receiving game events

### Key Features
- **Status Monitoring** - Tracks changes in connection status, window size, decay factor, update rate, timestep, and queued actions
- **User-Defined Events** - JSON-configurable events with flexible conditions and actions
- **TCP Communication** - Sends events back to Python chat agent
- **Preset Integration** - Can execute existing action presets
- **Cooldown & Sustained Duration** - Advanced timing controls for event triggering

## Setup Instructions

### 1. Unity Setup
1. Add the GameEventManager component to a GameObject in your scene
2. Assign references to:
   - **InferencePoseClient** - The client to monitor
   - **InferenceClientKeyboardController** - For preset execution
3. Configure settings:
   - **Enable Game Events** - Turn the system on/off
   - **Monitoring Interval** - How often to check conditions (default: 0.1s)
   - **TCP Settings** - Host/port for chat agent communication

### 2. Python Setup
```python
from utils.game_event_client import GameEventTCPServer, GameEventChatIntegration

# Simple event server
server = GameEventTCPServer(host="localhost", port=12346)
server.start_server()

# Or integrate with chat agent
integration = GameEventChatIntegration(chat_agent=your_chat_agent)
integration.start()
```

## Configuration File

The system uses a JSON configuration file located at:
`{Application.streamingAssetsPath}/GameEvents/game_events_config.json`

This follows the same pattern as the existing PresetConfigManager and makes the configuration easily accessible for editing.

### Example Configuration
```json
{
  "events": [
    {
      "eventName": "Connection Lost",
      "description": "Triggered when inference connection is lost",
      "isEnabled": true,
      "requireAllConditions": true,
      "maxTriggers": 0,
      "conditions": [
        {
          "property": "IsConnected",
          "operatorType": "BecameFalse",
          "cooldownTime": 1.0
        }
      ],
      "actions": [
        {
          "actionType": "LogMessage",
          "message": "Inference connection has been lost!"
        },
        {
          "actionType": "SendTcpMessage",
          "message": "game_event:connection_lost"
        }
      ]
    }
  ],
  "configVersion": "1.0",
  "enableDebugLogging": true
}
```

## Monitored Properties

| Property | Type | Description |
|----------|------|-------------|
| IsConnected | bool | Inference server connection status |
| CurrentWindowSize | int | Current window size for inference |
| CurrentDecayFactor | string | Current decay factor value |
| CurrentInferenceUpdateRate | float | Current update rate in seconds |
| CurrentTimestep | int | Current timestep counter |
| QueuedActions | int | Number of queued actions |

## Condition Operators

| Operator | Description | Supported Types |
|----------|-------------|-----------------|
| Equals | Value equals comparison | All types |
| NotEquals | Value not equals comparison | All types |
| GreaterThan | Value greater than comparison | int, float |
| LessThan | Value less than comparison | int, float |
| GreaterThanOrEqual | Value >= comparison | int, float |
| LessThanOrEqual | Value <= comparison | int, float |
| Changed | Value changed from previous | All types |
| BecameTrue | Boolean became true | bool only |
| BecameFalse | Boolean became false | bool only |

## Action Types

| Action Type | Description | Parameters |
|-------------|-------------|------------|
| ExecutePreset | Execute a single preset | presetName |
| ExecutePresetSequence | Execute multiple presets | presetSequence (preset1+preset2+preset3) |
| SendTcpMessage | Send message to chat agent | message |
| LogMessage | Log message to Unity console | message |
| TriggerUnityEvent | Trigger Unity event (future) | - |

## Advanced Features

### Cooldown Time
Prevents rapid triggering of the same condition:
```json
{
  "property": "IsConnected",
  "operatorType": "BecameFalse",
  "cooldownTime": 5.0
}
```

### Sustained Duration
Requires condition to be true for a specific duration:
```json
{
  "property": "CurrentInferenceUpdateRate",
  "operatorType": "LessThan",
  "floatValue": 0.01,
  "sustainedDuration": 2.0
}
```

### Action Delays
Delay action execution:
```json
{
  "actionType": "ExecutePreset",
  "presetName": "SafePosition",
  "delaySeconds": 1.5
}
```

### Max Triggers
Limit how many times an event can trigger:
```json
{
  "eventName": "Startup Event",
  "maxTriggers": 1
}
```

## Example Use Cases

### 1. Connection Monitoring
```json
{
  "eventName": "Connection Lost",
  "conditions": [
    {
      "property": "IsConnected",
      "operatorType": "BecameFalse"
    }
  ],
  "actions": [
    {
      "actionType": "ExecutePreset",
      "presetName": "SafePosition"
    },
    {
      "actionType": "SendTcpMessage",
      "message": "game_event:connection_lost"
    }
  ]
}
```

### 2. Performance Monitoring
```json
{
  "eventName": "High Update Rate Warning",
  "conditions": [
    {
      "property": "CurrentInferenceUpdateRate",
      "operatorType": "LessThan",
      "floatValue": 0.01,
      "sustainedDuration": 3.0,
      "cooldownTime": 30.0
    }
  ],
  "actions": [
    {
      "actionType": "LogMessage",
      "message": "High update rate detected - consider optimizing"
    },
    {
      "actionType": "SendTcpMessage",
      "message": "game_event:performance_warning"
    }
  ]
}
```

### 3. Queue Management
```json
{
  "eventName": "Action Queue Full",
  "conditions": [
    {
      "property": "QueuedActions",
      "operatorType": "GreaterThan",
      "intValue": 8
    }
  ],
  "actions": [
    {
      "actionType": "SendTcpMessage",
      "message": "game_event:queue_full"
    }
  ]
}
```

## Public Methods

### GameEventManager
- `TriggerEventByName(string eventName)` - Manually trigger an event
- `SetEventEnabled(string eventName, bool enabled)` - Enable/disable an event
- `GetSystemStatus()` - Get current system status
- `ReloadConfiguration()` - Reload config from file
- `SaveGameEventConfiguration()` - Save current config to file

## Integration with Chat Agent

The Python `game_event_client.py` provides easy integration:

```python
# Custom event handler
def handle_connection_lost(event_type, event_data):
    print(f"VR connection lost at {event_data['timestamp']}")
    # Notify user, log event, etc.

# Setup server
server = GameEventTCPServer()
server.add_event_handler("connection_lost", handle_connection_lost)
server.start_server()

# Or use the chat integration class
integration = GameEventChatIntegration(chat_agent)
integration.start()
```

## Troubleshooting

### Common Issues
1. **Events not triggering** - Check that references are assigned and events are enabled
2. **TCP messages not received** - Verify host/port settings and firewall
3. **Configuration not loading** - Check file path and JSON syntax
4. **Performance issues** - Increase monitoring interval or add cooldowns

### Debug Information
- Enable debug logging in the configuration file
- Check Unity console for GameEventManager messages
- Use `GetSystemStatus()` to check system state
- Monitor the configuration file location in StreamingAssets/GameEvents/
- Configuration files are now easily accessible for manual editing

## Performance Considerations

- **Monitoring Interval** - Lower values = more responsive but higher CPU usage
- **Cooldown Times** - Prevent event spam and reduce processing overhead
- **TCP Queue** - Messages are queued and sent asynchronously to avoid blocking
- **Condition Complexity** - Simple conditions are evaluated faster

## Future Enhancements

- Unity Events integration for TriggerUnityEvent action type
- Custom condition scripting support
- Event scheduling and time-based triggers
- Integration with Unity Analytics
- Visual event editor in Unity Inspector
