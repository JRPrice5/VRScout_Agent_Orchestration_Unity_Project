using UnityEngine;
using System;
using System.Collections.Generic;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Enum defining comparison operators for game event conditions
    /// </summary>
    [Serializable]
    public enum GameEventOperator
    {
        Equals,
        NotEquals,
        GreaterThan,
        LessThan,
        GreaterThanOrEqual,
        LessThanOrEqual,
        Changed,
        BecameTrue,
        BecameFalse
    }

    /// <summary>
    /// Enum defining the types of actions that can be triggered by game events
    /// </summary>
    [Serializable]
    public enum GameEventActionType
    {
        ExecutePreset,
        SendTcpMessage,
        LogMessage,
        TriggerUnityEvent,
        ExecutePresetSequence
    }

    /// <summary>
    /// Enum defining the properties that can be monitored for game events
    /// </summary>
    [Serializable]
    public enum MonitoredProperty
    {
        IsConnected,
        CurrentWindowSize,
        CurrentDecayFactor,
        CurrentInferenceUpdateRate,
        CurrentTimestep,
        QueuedActions
    }

    /// <summary>
    /// Data structure representing a condition for triggering a game event
    /// </summary>
    [Serializable]
    public class GameEventCondition
    {
        [Header("Condition Settings")]
        public MonitoredProperty property;
        public GameEventOperator operatorType;
        
        [Header("Comparison Values")]
        public bool boolValue;
        public int intValue;
        public float floatValue;
        public string stringValue;
        
        [Header("Advanced Settings")]
        [Tooltip("Minimum time in seconds between triggers for this condition")]
        public float cooldownTime = 0f;
        
        [Tooltip("Only trigger if condition has been true for this duration")]
        public float sustainedDuration = 0f;

        public GameEventCondition()
        {
            property = MonitoredProperty.IsConnected;
            operatorType = GameEventOperator.Equals;
            boolValue = false;
            intValue = 0;
            floatValue = 0f;
            stringValue = "";
            cooldownTime = 0f;
            sustainedDuration = 0f;
        }
    }

    /// <summary>
    /// Data structure representing an action to be executed when a game event is triggered
    /// </summary>
    [Serializable]
    public class GameEventAction
    {
        [Header("Action Settings")]
        public GameEventActionType actionType;
        
        [Header("Action Parameters")]
        [Tooltip("Preset name for ExecutePreset action")]
        public string presetName;
        
        [Tooltip("Message content for SendTcpMessage or LogMessage actions")]
        public string message;
        
        [Tooltip("Preset names separated by '+' for ExecutePresetSequence")]
        public string presetSequence;
        
        [Tooltip("Delay in seconds before executing this action")]
        public float delaySeconds = 0f;

        public GameEventAction()
        {
            actionType = GameEventActionType.LogMessage;
            presetName = "";
            message = "";
            presetSequence = "";
            delaySeconds = 0f;
        }
    }

    /// <summary>
    /// Data structure representing a complete game event with conditions and actions
    /// </summary>
    [Serializable]
    public class GameEvent
    {
        [Header("Event Info")]
        public string eventName;
        public string description;
        public bool isEnabled = true;
        
        [Header("Trigger Conditions")]
        public List<GameEventCondition> conditions = new List<GameEventCondition>();
        
        [Header("Actions to Execute")]
        public List<GameEventAction> actions = new List<GameEventAction>();
        
        [Header("Event Settings")]
        [Tooltip("Require all conditions to be true (AND) or just one (OR)")]
        public bool requireAllConditions = true;
        
        [Tooltip("Maximum number of times this event can trigger (0 = unlimited)")]
        public int maxTriggers = 0;
        
        // Runtime tracking variables
        [System.NonSerialized]
        public int triggerCount = 0;
        [System.NonSerialized]
        public Dictionary<int, float> conditionLastTriggerTime = new Dictionary<int, float>();
        [System.NonSerialized]
        public Dictionary<int, float> conditionSustainedStartTime = new Dictionary<int, float>();

        public GameEvent()
        {
            eventName = "New Game Event";
            description = "";
            isEnabled = true;
            conditions = new List<GameEventCondition>();
            actions = new List<GameEventAction>();
            requireAllConditions = true;
            maxTriggers = 0;
            triggerCount = 0;
            conditionLastTriggerTime = new Dictionary<int, float>();
            conditionSustainedStartTime = new Dictionary<int, float>();
        }
    }

    /// <summary>
    /// Configuration container for all game events
    /// </summary>
    [Serializable]
    public class GameEventConfiguration
    {
        public List<GameEvent> events = new List<GameEvent>();
        public string configVersion = "1.0";
        public bool enableDebugLogging = true;
        
        public GameEventConfiguration()
        {
            events = new List<GameEvent>();
            configVersion = "1.0";
            enableDebugLogging = true;
        }
    }
}
