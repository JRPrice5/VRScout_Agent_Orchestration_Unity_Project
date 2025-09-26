using UnityEngine;
using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Manages saving and loading of action preset configurations
    /// </summary>
    public static class PresetConfigManager
    {
        private static readonly string CONFIG_FOLDER = "ActionPresets";
        private static readonly string CONFIG_FILENAME = "action_presets.json";
        
        /// <summary>
        /// Get the full path to the configuration file
        /// </summary>
        private static string GetConfigPath()
        {
            string streamingAssetsPath = Application.streamingAssetsPath;
            string configFolderPath = Path.Combine(streamingAssetsPath, CONFIG_FOLDER);
            
            // Ensure the directory exists
            if (!Directory.Exists(configFolderPath))
            {
                Directory.CreateDirectory(configFolderPath);
                Debug.Log($"[PresetConfigManager] Created config directory: {configFolderPath}");
            }
            
            return Path.Combine(configFolderPath, CONFIG_FILENAME);
        }
        
        /// <summary>
        /// Save preset configuration to file
        /// </summary>
        public static bool SaveConfiguration(PresetConfiguration config)
        {
            try
            {
                string configPath = GetConfigPath();
                
                // Configure JSON serializer to avoid Unity Vector circular references
                JsonSerializerSettings settings = GetJsonSettings();
                string jsonData = JsonConvert.SerializeObject(config, settings);
                
                File.WriteAllText(configPath, jsonData);
                Debug.Log($"[PresetConfigManager] Configuration saved successfully to: {configPath}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to save configuration: {e.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Load preset configuration from file
        /// </summary>
        public static PresetConfiguration LoadConfiguration()
        {
            try
            {
                string configPath = GetConfigPath();
                
                if (!File.Exists(configPath))
                {
                    Debug.Log($"[PresetConfigManager] Configuration file not found, creating default: {configPath}");
                    return CreateDefaultConfiguration();
                }
                
                string jsonData = File.ReadAllText(configPath);
                
                // Use the same serializer settings for consistency
                JsonSerializerSettings settings = GetJsonSettings();
                PresetConfiguration config = JsonConvert.DeserializeObject<PresetConfiguration>(jsonData, settings);
                
                if (config == null)
                {
                    Debug.LogWarning("[PresetConfigManager] Failed to deserialize configuration, creating default");
                    return CreateDefaultConfiguration();
                }
                
                Debug.Log($"[PresetConfigManager] Configuration loaded successfully from: {configPath}");
                Debug.Log($"[PresetConfigManager] Loaded {config.presets.Count} presets");
                
                return config;
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to load configuration: {e.Message}");
                return CreateDefaultConfiguration();
            }
        }
        
        /// <summary>
        /// Create a default configuration with some example presets
        /// </summary>
        private static PresetConfiguration CreateDefaultConfiguration()
        {
            PresetConfiguration config = new PresetConfiguration();
            
            // Add a sample preset
            ActionPreset samplePreset = new ActionPreset();
            samplePreset.presetName = "Sample Preset";
            samplePreset.description = "Example preset - press A button on left controller";
            samplePreset.hmdPose = new DevicePose(Vector3.zero, Vector3.zero);
            samplePreset.leftControllerPose = new DevicePose(new Vector3(-0.3f, 1.2f, 0.5f), Vector3.zero);
            samplePreset.rightControllerPose = new DevicePose(new Vector3(0.3f, 1.2f, 0.5f), Vector3.zero);
            samplePreset.controlEvent = new ControlEventData(PresetControlEvent.AButtonClick, true, true);
            samplePreset.keyBinding = KeyCode.F6;
            
            config.presets.Add(samplePreset);
            
            // Save the default configuration
            SaveConfiguration(config);
            
            return config;
        }
        
        /// <summary>
        /// Add a new preset to the configuration and save it
        /// </summary>
        public static bool AddPreset(ActionPreset preset)
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                
                // Check for duplicate names
                if (config.presets.Exists(p => p.presetName.Equals(preset.presetName, StringComparison.OrdinalIgnoreCase)))
                {
                    Debug.LogWarning($"[PresetConfigManager] Preset with name '{preset.presetName}' already exists");
                    return false;
                }
                
                config.presets.Add(preset);
                return SaveConfiguration(config);
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to add preset: {e.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Remove a preset by name and save the configuration
        /// </summary>
        public static bool RemovePreset(string presetName)
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                
                int removedCount = config.presets.RemoveAll(p => p.presetName.Equals(presetName, StringComparison.OrdinalIgnoreCase));
                
                if (removedCount > 0)
                {
                    SaveConfiguration(config);
                    Debug.Log($"[PresetConfigManager] Removed preset: {presetName}");
                    return true;
                }
                else
                {
                    Debug.LogWarning($"[PresetConfigManager] Preset not found: {presetName}");
                    return false;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to remove preset: {e.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Update an existing preset and save the configuration
        /// </summary>
        public static bool UpdatePreset(string originalName, ActionPreset updatedPreset)
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                
                int index = config.presets.FindIndex(p => p.presetName.Equals(originalName, StringComparison.OrdinalIgnoreCase));
                
                if (index >= 0)
                {
                    config.presets[index] = updatedPreset;
                    SaveConfiguration(config);
                    Debug.Log($"[PresetConfigManager] Updated preset: {originalName}");
                    return true;
                }
                else
                {
                    Debug.LogWarning($"[PresetConfigManager] Preset not found for update: {originalName}");
                    return false;
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to update preset: {e.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Get a preset by name
        /// </summary>
        public static ActionPreset GetPreset(string presetName)
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                return config.presets.Find(p => p.presetName.Equals(presetName, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to get preset: {e.Message}");
                return null;
            }
        }
        
        /// <summary>
        /// Get all preset names
        /// </summary>
        public static List<string> GetPresetNames()
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                List<string> names = new List<string>();
                
                foreach (var preset in config.presets)
                {
                    names.Add(preset.presetName);
                }
                
                return names;
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to get preset names: {e.Message}");
                return new List<string>();
            }
        }
        
        /// <summary>
        /// Check if a preset with the given name exists
        /// </summary>
        public static bool PresetExists(string presetName)
        {
            try
            {
                PresetConfiguration config = LoadConfiguration();
                return config.presets.Exists(p => p.presetName.Equals(presetName, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e)
            {
                Debug.LogError($"[PresetConfigManager] Failed to check preset existence: {e.Message}");
                return false;
            }
        }
        
        /// <summary>
        /// Get JSON serializer settings that handle Unity Vector types properly
        /// </summary>
        private static JsonSerializerSettings GetJsonSettings()
        {
            return new JsonSerializerSettings
            {
                Formatting = Formatting.Indented,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                ContractResolver = new UnityVectorContractResolver()
            };
        }
    }
    
    /// <summary>
    /// Custom contract resolver to handle Unity Vector types and avoid circular references
    /// </summary>
    public class UnityVectorContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
        {
            JsonProperty property = base.CreateProperty(member, memberSerialization);
            
            // Skip problematic Unity Vector properties that cause circular references
            if (IsUnityVectorType(property.DeclaringType))
            {
                if (property.PropertyName == "normalized" || 
                    property.PropertyName == "magnitude" || 
                    property.PropertyName == "sqrMagnitude")
                {
                    property.ShouldSerialize = instance => false;
                }
            }
            
            return property;
        }
        
        private bool IsUnityVectorType(Type type)
        {
            return type == typeof(Vector2) || 
                   type == typeof(Vector3) || 
                   type == typeof(Vector4) ||
                   type == typeof(Vector2Int) ||
                   type == typeof(Vector3Int);
        }
    }
}
