using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

namespace CLOVR.IPCClient
{
    /// <summary>
    /// Helper class to manage the VRScoutAudioWrapper process.
    /// Handles starting, stopping, and redirecting output of the external audio process.
    /// </summary>
    public class AudioWrapperLauncher
    {
        private Process _audioProcess;
        private string _executableName;
        private string _pipeName;

        public AudioWrapperLauncher(string executableName, string pipeName)
        {
            _executableName = executableName;
            _pipeName = pipeName;
        }

        public void Start()
        {
            if (_audioProcess != null && !_audioProcess.HasExited)
                return;

            string fullPath = Path.GetFullPath(_executableName);
            if (!File.Exists(fullPath))
            {
                // Try looking in StreamingAssets or other common locations if relative path fails
                fullPath = Path.Combine(Application.streamingAssetsPath, _executableName);
                if (!File.Exists(fullPath))
                {
                     // Fallback to project root for editor
                    fullPath = Path.GetFullPath(_executableName);
                }
            }

            if (!File.Exists(fullPath))
            {
                UnityEngine.Debug.LogWarning($"[AudioWrapperLauncher] Audio wrapper executable not found at: {fullPath}");
                return;
            }

            string workingDir = Path.GetDirectoryName(fullPath);
            
            var args = new StringBuilder();
            args.Append("--serve ");
            args.Append($"--pipe \"{_pipeName}\" ");
            args.Append($"--parent-pid {Process.GetCurrentProcess().Id} ");
            
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = fullPath,
                Arguments = args.ToString(),
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            try 
            {
                _audioProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                
                _audioProcess.OutputDataReceived += (s, e) => {
                    if (!string.IsNullOrWhiteSpace(e.Data)) UnityEngine.Debug.Log($"[AudioWrapper] {e.Data}");
                };
                _audioProcess.ErrorDataReceived += (s, e) => {
                    if (!string.IsNullOrWhiteSpace(e.Data)) UnityEngine.Debug.LogError($"[AudioWrapper] {e.Data}");
                };

                if (_audioProcess.Start())
                {
                    _audioProcess.BeginOutputReadLine();
                    _audioProcess.BeginErrorReadLine();
                    UnityEngine.Debug.Log($"[AudioWrapperLauncher] Started audio wrapper: {fullPath}");
                }
                else
                {
                    UnityEngine.Debug.LogError("[AudioWrapperLauncher] Failed to start audio wrapper.");
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"[AudioWrapperLauncher] Exception starting audio wrapper: {e.Message}");
            }
        }

        public void Stop()
        {
            if (_audioProcess != null)
            {
                try
                {
                    if (!_audioProcess.HasExited)
                    {
                        _audioProcess.Kill();
                        _audioProcess.WaitForExit(1000);
                    }
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogWarning($"[AudioWrapperLauncher] Error stopping audio wrapper: {e.Message}");
                }
                finally
                {
                    _audioProcess.Dispose();
                    _audioProcess = null;
                }
            }
        }
    }
}
