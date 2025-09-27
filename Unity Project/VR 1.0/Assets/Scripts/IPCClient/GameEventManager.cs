using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Manager for handling user-defined game events based on system status changes.
    /// Monitors InferencePoseClient properties and triggers configured actions.
    /// Can send events back to the chat agent via TCP communication.
    /// </summary>
    public partial class GameEventManager : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Reference to the InferencePoseClient to monitor")]
        [SerializeField] private InferencePoseClient inferenceClient;
        
        [Tooltip("Reference to the InferenceClientKeyboardController for preset execution")]
        [SerializeField] private InferenceClientKeyboardController keyboardController;

        [Header("Configuration")]
        [Tooltip("Enable the game event system")]
        [SerializeField] private bool enableGameEvents = true;
        
        [Tooltip("How often to check for game event conditions (in seconds)")]
        [SerializeField] private float monitoringInterval = 0.1f;
        
        [Tooltip("Enable debug logging for game events")]
        [SerializeField] private bool enableDebugLogging = true;

        [Header("TCP Communication")]
        [Tooltip("Enable sending game events to chat agent via TCP")]
        [SerializeField] private bool enableTcpNotifications = true;
        
        [Tooltip("TCP server host for sending notifications")]
        [SerializeField] private string tcpHost = "localhost";
        
        [Tooltip("TCP server port for sending notifications")]
        [SerializeField] private int tcpPort = 12346; // Different from the existing server port
        
        [Tooltip("Timeout for TCP connections in seconds")]
        [SerializeField] private float tcpTimeout = 5.0f;

        [Header("Configuration File")]
        [Tooltip("Folder name under StreamingAssets for game events configuration")]
        [SerializeField] private string configFolderName = "GameEvents";
        [Tooltip("Configuration file name")]
        [SerializeField] private string configFileName = "game_events_config.json";

        [Header("Runtime Status")]
        [SerializeField] private List<GameEvent> _loadedEvents = new List<GameEvent>();
        [SerializeField] private int totalEventsTriggered = 0;
        
        /// <summary>
        /// Loaded events with auto-save functionality when modified
        /// </summary>
        public List<GameEvent> loadedEvents
        {
            get { return _loadedEvents; }
            set 
            { 
                _loadedEvents = value;
                UpdateConfigFromLoadedEvents();
            }
        }

        // Private variables for monitoring
        private GameEventConfiguration config;
        private float monitoringTimer = 0f;
        
        // Previous values for change detection
        private bool prevIsConnected;
        private int prevCurrentWindowSize;
        private string prevCurrentDecayFactor;
        private float prevCurrentInferenceUpdateRate;
        private int prevCurrentTimestep;
        private int prevQueuedActions;
        
        // Thread-safe queue for TCP messages
        private Queue<string> tcpMessageQueue = new Queue<string>();
        private readonly object tcpQueueLock = new object();

        private void Start()
        {
            // Validate references
            if (inferenceClient == null)
            {
                Debug.LogError("[GameEventManager] InferencePoseClient reference is missing!");
                enabled = false;
                return;
            }

            if (keyboardController == null)
            {
                Debug.LogError("[GameEventManager] InferenceClientKeyboardController reference is missing!");
                enabled = false;
                return;
            }

            // Initialize the system
            if (enableGameEvents)
            {
                InitializeGameEventSystem();
            }

            LogDebug("GameEventManager initialized successfully");
        }

        private void Update()
        {
            if (!enableGameEvents) return;

            // Update monitoring timer
            monitoringTimer += Time.deltaTime;

            // Check conditions at specified intervals
            if (monitoringTimer >= monitoringInterval)
            {
                monitoringTimer = 0f;
                MonitorGameEventConditions();
            }

            // Process TCP message queue
            ProcessTcpMessageQueue();
        }

        /// <summary>
        /// Initialize the game event system by loading configuration
        /// </summary>
        private void InitializeGameEventSystem()
        {
            try
            {
                LoadGameEventConfiguration();
                InitializePreviousValues();
                
                // Send configuration to Chat agent after successful loading
                SendConfigurationToChatAgent();
                
                LogDebug($"Game event system initialized with {loadedEvents.Count} events");
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameEventManager] Failed to initialize game event system: {e.Message}");
                enableGameEvents = false;
            }
        }

        /// <summary>
        /// Get the full path to the game events configuration file
        /// </summary>
        private string GetConfigPath()
        {
            string streamingAssetsPath = Application.streamingAssetsPath;
            string configFolderPath = Path.Combine(streamingAssetsPath, configFolderName);
            
            // Ensure the directory exists
            if (!Directory.Exists(configFolderPath))
            {
                Directory.CreateDirectory(configFolderPath);
                LogDebug($"Created config directory: {configFolderPath}");
            }
            
            return Path.Combine(configFolderPath, configFileName);
        }

        /// <summary>
        /// Load game event configuration from file
        /// </summary>
        private void LoadGameEventConfiguration()
        {
            string fullPath = GetConfigPath();
            
            if (File.Exists(fullPath))
            {
                try
                {
                    string jsonContent = File.ReadAllText(fullPath);
                    config = JsonUtility.FromJson<GameEventConfiguration>(jsonContent);
                    
                    if (config == null)
                    {
                        config = new GameEventConfiguration();
                        LogDebug("Created new game event configuration");
                    }
                    else
                    {
                        LogDebug($"Loaded game event configuration with {config.events.Count} events");
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[GameEventManager] Error loading configuration: {e.Message}");
                    config = new GameEventConfiguration();
                }
            }
            else
            {
                // Create default configuration
                config = CreateDefaultConfiguration();
                SaveGameEventConfiguration();
                LogDebug("Created default game event configuration");
            }

            // Update loaded events list for inspector (use backing field to avoid triggering auto-save)
            _loadedEvents = config.events;
            enableDebugLogging = config.enableDebugLogging;
        }

        /// <summary>
        /// Create a default configuration with example events
        /// </summary>
        private GameEventConfiguration CreateDefaultConfiguration()
        {
            var defaultConfig = new GameEventConfiguration();

            // Example Event 1: Connection Lost
            var connectionLostEvent = new GameEvent
            {
                eventName = "Connection Lost",
                description = "Triggered when inference connection is lost",
                isEnabled = true,
                requireAllConditions = true
            };
            
            connectionLostEvent.conditions.Add(new GameEventCondition
            {
                property = MonitoredProperty.IsConnected,
                operatorType = GameEventOperator.BecameFalse,
                cooldownTime = 1.0f
            });
            
            connectionLostEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.LogMessage,
                message = "Inference connection has been lost!"
            });
            
            connectionLostEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.SendTcpMessage,
                message = "game_event:connection_lost"
            });

            // Example Event 2: Connection Established
            var connectionEstablishedEvent = new GameEvent
            {
                eventName = "Connection Established",
                description = "Triggered when inference connection is established",
                isEnabled = true,
                requireAllConditions = true
            };
            
            connectionEstablishedEvent.conditions.Add(new GameEventCondition
            {
                property = MonitoredProperty.IsConnected,
                operatorType = GameEventOperator.BecameTrue,
                cooldownTime = 1.0f
            });
            
            connectionEstablishedEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.LogMessage,
                message = "Inference connection established successfully!"
            });
            
            connectionEstablishedEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.SendTcpMessage,
                message = "game_event:connection_established"
            });

            // Example Event 3: High Update Rate
            var highUpdateRateEvent = new GameEvent
            {
                eventName = "High Update Rate",
                description = "Triggered when inference update rate is very high",
                isEnabled = true,
                requireAllConditions = true
            };
            
            highUpdateRateEvent.conditions.Add(new GameEventCondition
            {
                property = MonitoredProperty.CurrentInferenceUpdateRate,
                operatorType = GameEventOperator.LessThan,
                floatValue = 0.01f, // Less than 10ms = very high rate
                sustainedDuration = 2.0f, // Must be sustained for 2 seconds
                cooldownTime = 10.0f // Don't trigger again for 10 seconds
            });
            
            highUpdateRateEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.LogMessage,
                message = "High inference update rate detected - performance may be impacted"
            });
            
            highUpdateRateEvent.actions.Add(new GameEventAction
            {
                actionType = GameEventActionType.SendTcpMessage,
                message = "game_event:high_update_rate"
            });

            defaultConfig.events.Add(connectionLostEvent);
            defaultConfig.events.Add(connectionEstablishedEvent);
            defaultConfig.events.Add(highUpdateRateEvent);

            return defaultConfig;
        }

        /// <summary>
        /// Save current configuration to file
        /// </summary>
        public void SaveGameEventConfiguration()
        {
            try
            {
                string fullPath = GetConfigPath();
                string jsonContent = JsonUtility.ToJson(config, true);
                File.WriteAllText(fullPath, jsonContent);
                
                LogDebug($"Game event configuration saved to: {fullPath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameEventManager] Error saving configuration: {e.Message}");
            }
        }

        /// <summary>
        /// Update the config.events from loadedEvents and save to file
        /// </summary>
        private void UpdateConfigFromLoadedEvents()
        {
            if (config == null) return;
            
            config.events = _loadedEvents;
            SaveGameEventConfiguration();
            LogDebug("Configuration updated and saved from loadedEvents changes");
        }

        /// <summary>
        /// Called when values are changed in the inspector
        /// </summary>
        private void OnValidate()
        {
            // Only auto-save if we're in play mode and the system is initialized
            if (Application.isPlaying && config != null && _loadedEvents != null)
            {
                UpdateConfigFromLoadedEvents();
            }
        }

        /// <summary>
        /// Reload configuration from file
        /// </summary>
        public void ReloadConfiguration()
        {
            LoadGameEventConfiguration();
            InitializePreviousValues();
            LogDebug("Game event configuration reloaded");
        }

        /// <summary>
        /// Initialize previous values for change detection
        /// </summary>
        private void InitializePreviousValues()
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
        /// Monitor all game event conditions and trigger events as needed
        /// </summary>
        private void MonitorGameEventConditions()
        {
            if (config == null || config.events == null) return;

            float currentTime = Time.time;

            foreach (var gameEvent in config.events)
            {
                if (!gameEvent.isEnabled) continue;

                // Check if event has reached max triggers
                if (gameEvent.maxTriggers > 0 && gameEvent.triggerCount >= gameEvent.maxTriggers)
                    continue;

                // Evaluate all conditions for this event
                bool shouldTrigger = EvaluateEventConditions(gameEvent, currentTime);

                if (shouldTrigger)
                {
                    TriggerGameEvent(gameEvent);
                }
            }

            // Update previous values for next iteration
            UpdatePreviousValues();
        }

        /// <summary>
        /// Evaluate all conditions for a game event
        /// </summary>
        private bool EvaluateEventConditions(GameEvent gameEvent, float currentTime)
        {
            if (gameEvent.conditions == null || gameEvent.conditions.Count == 0)
                return false;

            bool allConditionsMet = true;
            bool anyConditionMet = false;

            for (int i = 0; i < gameEvent.conditions.Count; i++)
            {
                var condition = gameEvent.conditions[i];
                bool conditionMet = EvaluateCondition(condition, currentTime, gameEvent, i);

                if (gameEvent.requireAllConditions)
                {
                    allConditionsMet = allConditionsMet && conditionMet;
                }
                else
                {
                    anyConditionMet = anyConditionMet || conditionMet;
                }
            }

            return gameEvent.requireAllConditions ? allConditionsMet : anyConditionMet;
        }

        /// <summary>
        /// Evaluate a single condition
        /// </summary>
        private bool EvaluateCondition(GameEventCondition condition, float currentTime, GameEvent gameEvent, int conditionIndex)
        {
            // Check cooldown
            if (condition.cooldownTime > 0f)
            {
                if (gameEvent.conditionLastTriggerTime.ContainsKey(conditionIndex))
                {
                    float timeSinceLastTrigger = currentTime - gameEvent.conditionLastTriggerTime[conditionIndex];
                    if (timeSinceLastTrigger < condition.cooldownTime)
                    {
                        return false;
                    }
                }
            }

            // Get current value for the monitored property
            object currentValue = GetCurrentPropertyValue(condition.property);
            if (currentValue == null) return false;

            // Evaluate the condition
            bool conditionResult = EvaluateConditionOperator(condition, currentValue);

            // Handle sustained duration requirement
            if (condition.sustainedDuration > 0f)
            {
                if (conditionResult)
                {
                    // Condition is true, check if it's been sustained long enough
                    if (!gameEvent.conditionSustainedStartTime.ContainsKey(conditionIndex))
                    {
                        gameEvent.conditionSustainedStartTime[conditionIndex] = currentTime;
                        return false; // Not sustained long enough yet
                    }
                    else
                    {
                        float sustainedTime = currentTime - gameEvent.conditionSustainedStartTime[conditionIndex];
                        if (sustainedTime < condition.sustainedDuration)
                        {
                            return false; // Not sustained long enough yet
                        }
                    }
                }
                else
                {
                    // Condition is false, reset sustained timer
                    if (gameEvent.conditionSustainedStartTime.ContainsKey(conditionIndex))
                    {
                        gameEvent.conditionSustainedStartTime.Remove(conditionIndex);
                    }
                    return false;
                }
            }

            // If we get here and condition is true, update last trigger time
            if (conditionResult)
            {
                gameEvent.conditionLastTriggerTime[conditionIndex] = currentTime;
                // Reset sustained timer since we're triggering
                if (gameEvent.conditionSustainedStartTime.ContainsKey(conditionIndex))
                {
                    gameEvent.conditionSustainedStartTime.Remove(conditionIndex);
                }
            }

            return conditionResult;
        }

        /// <summary>
        /// Get the current value of a monitored property
        /// </summary>
        private object GetCurrentPropertyValue(MonitoredProperty property)
        {
            if (inferenceClient == null) return null;

            switch (property)
            {
                case MonitoredProperty.IsConnected:
                    return inferenceClient.IsConnected;
                case MonitoredProperty.CurrentWindowSize:
                    return inferenceClient.CurrentWindowSize;
                case MonitoredProperty.CurrentDecayFactor:
                    return inferenceClient.CurrentDecayFactor;
                case MonitoredProperty.CurrentInferenceUpdateRate:
                    return inferenceClient.CurrentInferenceUpdateRate;
                case MonitoredProperty.CurrentTimestep:
                    return inferenceClient.CurrentTimestep;
                case MonitoredProperty.QueuedActions:
                    return inferenceClient.QueuedActions;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Log debug message if debug logging is enabled
        /// </summary>
        private void LogDebug(string message)
        {
            if (enableDebugLogging)
            {
                Debug.Log($"[GameEventManager] {message}");
            }
        }
    }
}
