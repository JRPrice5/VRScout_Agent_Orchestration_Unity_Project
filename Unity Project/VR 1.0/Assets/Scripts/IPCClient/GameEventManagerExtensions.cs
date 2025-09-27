using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Linq;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Extension methods and additional functionality for GameEventManager
    /// </summary>
    public partial class GameEventManager
    {
        /// <summary>
        /// Evaluate a condition operator against current and previous values
        /// </summary>
        private bool EvaluateConditionOperator(GameEventCondition condition, object currentValue)
        {
            switch (condition.operatorType)
            {
                case GameEventOperator.Equals:
                    return CompareValues(currentValue, GetConditionValue(condition), "==");
                
                case GameEventOperator.NotEquals:
                    return !CompareValues(currentValue, GetConditionValue(condition), "==");
                
                case GameEventOperator.GreaterThan:
                    return CompareValues(currentValue, GetConditionValue(condition), ">");
                
                case GameEventOperator.LessThan:
                    return CompareValues(currentValue, GetConditionValue(condition), "<");
                
                case GameEventOperator.GreaterThanOrEqual:
                    return CompareValues(currentValue, GetConditionValue(condition), ">=");
                
                case GameEventOperator.LessThanOrEqual:
                    return CompareValues(currentValue, GetConditionValue(condition), "<=");
                
                case GameEventOperator.Changed:
                    return !CompareValues(currentValue, GetPreviousPropertyValue(condition.property), "==");
                
                case GameEventOperator.BecameTrue:
                    if (currentValue is bool currentBool)
                    {
                        bool prevBool = GetPreviousPropertyValue(condition.property) is bool prev ? prev : false;
                        return currentBool && !prevBool;
                    }
                    return false;
                
                case GameEventOperator.BecameFalse:
                    if (currentValue is bool currentBoolFalse)
                    {
                        bool prevBoolFalse = GetPreviousPropertyValue(condition.property) is bool prev ? prev : true;
                        return !currentBoolFalse && prevBoolFalse;
                    }
                    return false;
                
                default:
                    return false;
            }
        }

        /// <summary>
        /// Get the condition value based on the property type
        /// </summary>
        private object GetConditionValue(GameEventCondition condition)
        {
            switch (condition.property)
            {
                case MonitoredProperty.IsConnected:
                    return condition.boolValue;
                case MonitoredProperty.CurrentWindowSize:
                case MonitoredProperty.CurrentTimestep:
                case MonitoredProperty.QueuedActions:
                    return condition.intValue;
                case MonitoredProperty.CurrentInferenceUpdateRate:
                    return condition.floatValue;
                case MonitoredProperty.CurrentDecayFactor:
                    return condition.stringValue;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Get the previous value of a monitored property
        /// </summary>
        private object GetPreviousPropertyValue(MonitoredProperty property)
        {
            switch (property)
            {
                case MonitoredProperty.IsConnected:
                    return prevIsConnected;
                case MonitoredProperty.CurrentWindowSize:
                    return prevCurrentWindowSize;
                case MonitoredProperty.CurrentDecayFactor:
                    return prevCurrentDecayFactor;
                case MonitoredProperty.CurrentInferenceUpdateRate:
                    return prevCurrentInferenceUpdateRate;
                case MonitoredProperty.CurrentTimestep:
                    return prevCurrentTimestep;
                case MonitoredProperty.QueuedActions:
                    return prevQueuedActions;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Compare two values using the specified operator
        /// </summary>
        private bool CompareValues(object value1, object value2, string operatorStr)
        {
            if (value1 == null || value2 == null) return false;

            try
            {
                if (value1 is bool bool1 && value2 is bool bool2)
                {
                    switch (operatorStr)
                    {
                        case "==": return bool1 == bool2;
                        default: return false;
                    }
                }
                else if (value1 is int int1 && value2 is int int2)
                {
                    switch (operatorStr)
                    {
                        case "==": return int1 == int2;
                        case ">": return int1 > int2;
                        case "<": return int1 < int2;
                        case ">=": return int1 >= int2;
                        case "<=": return int1 <= int2;
                        default: return false;
                    }
                }
                else if (value1 is float float1 && value2 is float float2)
                {
                    switch (operatorStr)
                    {
                        case "==": return Mathf.Approximately(float1, float2);
                        case ">": return float1 > float2;
                        case "<": return float1 < float2;
                        case ">=": return float1 >= float2;
                        case "<=": return float1 <= float2;
                        default: return false;
                    }
                }
                else if (value1 is string str1 && value2 is string str2)
                {
                    switch (operatorStr)
                    {
                        case "==": return str1 == str2;
                        default: return false;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameEventManager] Error comparing values: {e.Message}");
            }

            return false;
        }

        /// <summary>
        /// Update previous values for change detection
        /// </summary>
        private void UpdatePreviousValues()
        {
            if (inferenceClient != null)
            {
                prevIsConnected = inferenceClient.IsConnected;
                prevCurrentWindowSize = inferenceClient.CurrentWindowSize;
                prevCurrentDecayFactor = inferenceClient.CurrentDecayFactor;
                prevCurrentInferenceUpdateRate = inferenceClient.CurrentInferenceUpdateRate;
                prevCurrentTimestep = inferenceClient.CurrentTimestep;
                prevQueuedActions = inferenceClient.QueuedActions;
            }
        }

        /// <summary>
        /// Trigger a game event by executing all its actions
        /// </summary>
        private void TriggerGameEvent(GameEvent gameEvent)
        {
            gameEvent.triggerCount++;
            totalEventsTriggered++;

            LogDebug($"Triggering game event: {gameEvent.eventName} (trigger #{gameEvent.triggerCount})");

            foreach (var action in gameEvent.actions)
            {
                if (action.delaySeconds > 0f)
                {
                    StartCoroutine(ExecuteActionWithDelay(action, action.delaySeconds));
                }
                else
                {
                    ExecuteGameEventAction(action);
                }
            }
        }

        /// <summary>
        /// Execute a game event action with delay
        /// </summary>
        private IEnumerator ExecuteActionWithDelay(GameEventAction action, float delay)
        {
            yield return new WaitForSeconds(delay);
            ExecuteGameEventAction(action);
        }

        /// <summary>
        /// Execute a single game event action
        /// </summary>
        private void ExecuteGameEventAction(GameEventAction action)
        {
            try
            {
                switch (action.actionType)
                {
                    case GameEventActionType.ExecutePreset:
                        if (!string.IsNullOrEmpty(action.presetName) && keyboardController != null)
                        {
                            keyboardController.ExecutePreset(action.presetName);
                            LogDebug($"Executed preset: {action.presetName}");
                        }
                        break;

                    case GameEventActionType.ExecutePresetSequence:
                        if (!string.IsNullOrEmpty(action.presetSequence) && keyboardController != null)
                        {
                            keyboardController.ExecutePresetGroup(action.presetSequence);
                            LogDebug($"Executed preset sequence: {action.presetSequence}");
                        }
                        break;

                    case GameEventActionType.SendTcpMessage:
                        if (!string.IsNullOrEmpty(action.message))
                        {
                            QueueTcpMessage(action.message);
                            LogDebug($"Queued TCP message: {action.message}");
                        }
                        break;

                    case GameEventActionType.LogMessage:
                        if (!string.IsNullOrEmpty(action.message))
                        {
                            Debug.Log($"[GameEvent] {action.message}");
                        }
                        break;

                    case GameEventActionType.TriggerUnityEvent:
                        // This could be extended to support UnityEvents in the future
                        LogDebug("TriggerUnityEvent action not yet implemented");
                        break;

                    default:
                        Debug.LogWarning($"[GameEventManager] Unknown action type: {action.actionType}");
                        break;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameEventManager] Error executing action {action.actionType}: {e.Message}");
            }
        }

        /// <summary>
        /// Queue a TCP message for sending to the chat agent
        /// </summary>
        private void QueueTcpMessage(string message)
        {
            if (!enableTcpNotifications) return;

            lock (tcpQueueLock)
            {
                tcpMessageQueue.Enqueue(message);
            }
        }

        /// <summary>
        /// Process queued TCP messages
        /// </summary>
        private void ProcessTcpMessageQueue()
        {
            if (!enableTcpNotifications) return;

            lock (tcpQueueLock)
            {
                while (tcpMessageQueue.Count > 0)
                {
                    string message = tcpMessageQueue.Dequeue();
                    StartCoroutine(SendTcpMessageAsync(message));
                }
            }
        }

        /// <summary>
        /// Send a TCP message to the chat agent asynchronously
        /// </summary>
        private IEnumerator SendTcpMessageAsync(string message)
        {
            yield return new WaitForEndOfFrame(); // Ensure we're not blocking the main thread


            using (TcpClient client = new TcpClient())
            {
                // Set timeout
                client.ReceiveTimeout = (int)(tcpTimeout * 1000);
                client.SendTimeout = (int)(tcpTimeout * 1000);

                // Connect to the chat agent
                var connectTask = client.ConnectAsync(tcpHost, tcpPort);
                float startTime = Time.time;
                
                while (!connectTask.IsCompleted && (Time.time - startTime) < tcpTimeout)
                {
                    yield return null;
                }

                if (!connectTask.IsCompleted)
                {
                    LogDebug($"TCP connection timeout to {tcpHost}:{tcpPort}");
                    yield break;
                }

                if (connectTask.IsFaulted)
                {
                    LogDebug($"TCP connection failed: {connectTask.Exception?.GetBaseException().Message}");
                    yield break;
                }

                // Send the message
                NetworkStream stream = client.GetStream();
                byte[] data = Encoding.UTF8.GetBytes(message);
                
                yield return StartCoroutine(WriteToStreamAsync(stream, data));
                
                LogDebug($"Sent TCP message to chat agent: {message}");
            }
        }

        /// <summary>
        /// Write data to network stream asynchronously
        /// </summary>
        private IEnumerator WriteToStreamAsync(NetworkStream stream, byte[] data)
        {
            var writeTask = stream.WriteAsync(data, 0, data.Length);
            while (!writeTask.IsCompleted)
            {
                yield return null;
            }
            
            if (writeTask.IsFaulted)
            {
                throw writeTask.Exception?.GetBaseException() ?? new Exception("Write task failed");
            }
        }

        /// <summary>
        /// Public method to manually trigger a game event by name
        /// </summary>
        public void TriggerEventByName(string eventName)
        {
            if (config == null || config.events == null) return;

            foreach (var gameEvent in config.events)
            {
                if (gameEvent.eventName == eventName && gameEvent.isEnabled)
                {
                    TriggerGameEvent(gameEvent);
                    break;
                }
            }
        }

        /// <summary>
        /// Public method to enable/disable a specific event
        /// </summary>
        public void SetEventEnabled(string eventName, bool enabled)
        {
            if (config == null || config.events == null) return;

            foreach (var gameEvent in config.events)
            {
                if (gameEvent.eventName == eventName)
                {
                    gameEvent.isEnabled = enabled;
                    LogDebug($"Event '{eventName}' {(enabled ? "enabled" : "disabled")}");
                    break;
                }
            }
        }

        /// <summary>
        /// Get current status information about the game event system
        /// </summary>
        public string GetSystemStatus()
        {
            if (!enableGameEvents) return "Game Event System: Disabled";

            int enabledEvents = 0;
            int disabledEvents = 0;

            if (config != null && config.events != null)
            {
                foreach (var gameEvent in config.events)
                {
                    if (gameEvent.isEnabled) enabledEvents++;
                    else disabledEvents++;
                }
            }

            return $"Game Event System: Active | Events: {enabledEvents} enabled, {disabledEvents} disabled | Total Triggered: {totalEventsTriggered}";
        }

        /// <summary>
        /// Send game event configuration to the Chat agent on initialization
        /// </summary>
        public void SendConfigurationToChatAgent()
        {
            if (!enableTcpNotifications || config == null || config.events == null) return;

            try
            {
                // Create a simplified configuration object for the Chat agent
                var eventList = new List<ChatAgentEventInfo>();
                foreach (var gameEvent in config.events.Where(e => e.isEnabled))
                {
                    eventList.Add(new ChatAgentEventInfo
                    {
                        eventName = gameEvent.eventName,
                        description = gameEvent.description,
                        eventType = gameEvent.eventName // Use eventName as eventType for consistency
                    });
                }

                var configWrapper = new ChatAgentConfigWrapper
                {
                    config = new ChatAgentConfig
                    {
                        events = eventList.ToArray()
                    }
                };

                string configJson = JsonUtility.ToJson(configWrapper, true);
                string message = $"config_update:{configJson}";
                
                QueueTcpMessage(message);
                LogDebug($"Sent game event configuration to chat agent: {config.events.Count(e => e.isEnabled)} events");
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameEventManager] Failed to send configuration to chat agent: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Serializable class for sending event info to chat agent
    /// </summary>
    [System.Serializable]
    public class ChatAgentEventInfo
    {
        public string eventName;
        public string description;
        public string eventType;
    }

    /// <summary>
    /// Serializable class for chat agent configuration
    /// </summary>
    [System.Serializable]
    public class ChatAgentConfig
    {
        public ChatAgentEventInfo[] events;
    }

    /// <summary>
    /// Wrapper class for chat agent configuration
    /// </summary>
    [System.Serializable]
    public class ChatAgentConfigWrapper
    {
        public ChatAgentConfig config;
    }
}

