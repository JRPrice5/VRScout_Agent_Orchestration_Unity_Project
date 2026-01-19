using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace XRT_OVR_Grabber
{
    public class ExternalVRAudioRecorder
    {
        private Process _process;
        private string _stopFilePath;
        private string _timestampsJsonlPath;
        private string _timestampsCsvPath;
        private string _episodeAnchorPath;
        private double _episodeUnityTimeS;

        public bool IsRunning => _process != null && !_process.HasExited;

        public bool StartRecording(string wrapperExePath, string wavPath, string timestampsJsonlPath, string timestampsCsvPath, string episodeAnchorPath, string metaPath, string stopFilePath, double episodeUnityTimeS)
        {
            if (IsRunning)
            {
                return false;
            }

            _stopFilePath = stopFilePath;
            _timestampsJsonlPath = timestampsJsonlPath;
            _timestampsCsvPath = timestampsCsvPath;
            _episodeAnchorPath = episodeAnchorPath;
            _episodeUnityTimeS = episodeUnityTimeS;

            try
            {
                var exeFull = Path.GetFullPath(wrapperExePath);
                var workingDir = Path.GetDirectoryName(exeFull);

                if (string.IsNullOrWhiteSpace(workingDir) || !Directory.Exists(workingDir))
                {
                    UnityEngine.Debug.LogError("Audio wrapper working directory not found: " + workingDir);
                    return false;
                }

                if (!File.Exists(exeFull))
                {
                    UnityEngine.Debug.LogError("Audio wrapper exe not found: " + exeFull);
                    return false;
                }

                TryDeleteStopFile(_stopFilePath);

                var args = new StringBuilder();
                args.Append("--out \"").Append(wavPath).Append("\" ");
                args.Append("--ts \"").Append(timestampsJsonlPath).Append("\" ");
                args.Append("--stopfile \"").Append(_stopFilePath).Append("\" ");
                args.Append("--parent-pid ").Append(Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture));

                _process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = exeFull,
                        Arguments = args.ToString(),
                        WorkingDirectory = workingDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    },
                    EnableRaisingEvents = true
                };

                _process.OutputDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                        UnityEngine.Debug.Log("[VRScoutAudioWrapper] " + e.Data);
                };

                _process.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data))
                        UnityEngine.Debug.LogError("[VRScoutAudioWrapper] " + e.Data);
                };

                bool started = _process.Start();
                if (!started)
                {
                    UnityEngine.Debug.LogError("Failed to start VRScoutAudioWrapper.");
                    _process = null;
                    return false;
                }

                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();

                _ = WriteMetaWhenReadyAsync(timestampsJsonlPath, metaPath, episodeUnityTimeS);
                return true;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(e);
                _process = null;
                return false;
            }
        }

        public void StopRecording(int waitMs = 2000)
        {
            if (!IsRunning)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_stopFilePath)) ?? ".");
                File.WriteAllText(_stopFilePath, "stop");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(e);
            }

            try
            {
                if (!_process.WaitForExit(waitMs))
                {
                    _process.Kill();
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(e);
            }

            try
            {
                PostProcessTimestamps(_timestampsJsonlPath, _timestampsCsvPath, _episodeAnchorPath, _episodeUnityTimeS);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError(e);
            }
        }

        private static void TryDeleteStopFile(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private static async Task WriteMetaWhenReadyAsync(string timestampsPath, string metaPath, double audioStartTimestamp)
        {
            int sampleRate = -1;

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5000)
            {
                try
                {
                    if (File.Exists(timestampsPath))
                    {
                        using var fs = new FileStream(timestampsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var sr = new StreamReader(fs);
                        var header = await sr.ReadLineAsync();
                        if (!string.IsNullOrWhiteSpace(header))
                        {
                            sampleRate = TryParseIntJsonField(header, "sr") ?? -1;
                            if (sampleRate > 0)
                            {
                                break;
                            }
                        }
                    }
                }
                catch
                {
                }

                await Task.Delay(50);
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(metaPath)) ?? ".");
                using var writer = new StreamWriter(metaPath, append: false, encoding: new UTF8Encoding(false));
                writer.WriteLine("audio_sample_rate,audio_start_timestamp");
                writer.WriteLine(sampleRate.ToString(CultureInfo.InvariantCulture) + "," + audioStartTimestamp.ToString(CultureInfo.InvariantCulture));
            }
            catch
            {
            }
        }

        private static int? TryParseIntJsonField(string jsonLine, string fieldName)
        {
            var key = "\"" + fieldName + "\":";
            int idx = jsonLine.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return null;
            idx += key.Length;

            while (idx < jsonLine.Length && (jsonLine[idx] == ' ')) idx++;

            int start = idx;
            while (idx < jsonLine.Length && char.IsDigit(jsonLine[idx])) idx++;

            if (idx <= start) return null;

            if (int.TryParse(jsonLine.Substring(start, idx - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                return value;
            }

            return null;
        }

        private static double Abs(double v)
        {
            return v < 0 ? -v : v;
        }

        private static double? TryParseDoubleJsonField(string jsonLine, string fieldName)
        {
            var key = "\"" + fieldName + "\":";
            int idx = jsonLine.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return null;
            idx += key.Length;

            while (idx < jsonLine.Length && (jsonLine[idx] == ' ')) idx++;

            int start = idx;
            if (idx < jsonLine.Length && jsonLine[idx] == '-') idx++;
            while (idx < jsonLine.Length && (char.IsDigit(jsonLine[idx]) || jsonLine[idx] == '.')) idx++;

            if (idx <= start) return null;

            if (double.TryParse(jsonLine.Substring(start, idx - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                return value;
            }

            return null;
        }

        private static long? TryParseLongJsonField(string jsonLine, string fieldName)
        {
            var key = "\"" + fieldName + "\":";
            int idx = jsonLine.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return null;
            idx += key.Length;

            while (idx < jsonLine.Length && (jsonLine[idx] == ' ')) idx++;

            int start = idx;
            if (idx < jsonLine.Length && jsonLine[idx] == '-') idx++;
            while (idx < jsonLine.Length && char.IsDigit(jsonLine[idx])) idx++;

            if (idx <= start) return null;

            if (long.TryParse(jsonLine.Substring(start, idx - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
            {
                return value;
            }

            return null;
        }

        private static void PostProcessTimestamps(string jsonlPath, string csvPath, string episodeAnchorPath, double episodeUnityTimeS)
        {
            if (string.IsNullOrWhiteSpace(jsonlPath) || !File.Exists(jsonlPath))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(episodeAnchorPath) || !File.Exists(episodeAnchorPath))
            {
                return;
            }

            long qpcFreq = 0;
            int sampleRate = 0;
            int channels = 0;
            int bitsPerSample = 0;
            long qpcStart = 0;

            long wrapperFirstQpc = 0;

            long qpcAnchorTicks = 0;
            double unityAnchorTimeS = 0;

            long tickAnchor100ns = 0;
            long tickFreq = 0;

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csvPath)) ?? ".");

            try
            {
                var anchorLine = File.ReadAllText(episodeAnchorPath);
                qpcAnchorTicks = TryParseLongJsonField(anchorLine, "qpc_ticks") ?? 0;
                qpcFreq = TryParseLongJsonField(anchorLine, "qpc_freq") ?? 0;
                unityAnchorTimeS = TryParseDoubleJsonField(anchorLine, "unity_time_s") ?? 0;

                tickAnchor100ns = TryParseLongJsonField(anchorLine, "tick_100ns") ?? 0;
                tickFreq = TryParseLongJsonField(anchorLine, "tick_freq") ?? 0;
            }
            catch
            {
                return;
            }

            using (var fs = new FileStream(jsonlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
            {
                string line;
                bool sawHeader = false;
                bool sawStart = false;
                bool sawFirstQpc = false;

                while ((line = sr.ReadLine()) != null)
                {
                    if (!sawHeader)
                    {
                        // qpc_freq is taken from the pose episode anchor to align clocks.
                        sampleRate = TryParseIntJsonField(line, "sr") ?? 0;
                        channels = TryParseIntJsonField(line, "ch") ?? 0;
                        bitsPerSample = TryParseIntJsonField(line, "bps") ?? 0;
                        sawHeader = true;
                        continue;
                    }

                    if (!sawStart)
                    {
                        if (line.IndexOf("\"qpc_start\"", StringComparison.Ordinal) >= 0)
                        {
                            qpcStart = TryParseLongJsonField(line, "qpc_start") ?? 0;
                            sawStart = true;
                        }
                        continue;
                    }

                    if (!sawFirstQpc)
                    {
                        if (line.IndexOf("\"qpc\"", StringComparison.Ordinal) >= 0)
                        {
                            wrapperFirstQpc = TryParseLongJsonField(line, "qpc") ?? 0;
                            sawFirstQpc = true;
                        }
                        continue;
                    }

                    break;
                }
            }

            if (qpcFreq <= 0 || sampleRate <= 0 || channels <= 0 || bitsPerSample <= 0)
            {
                return;
            }

            if (qpcAnchorTicks <= 0)
            {
                return;
            }

            bool wrapperUsesTick100ns = false;
            if (wrapperFirstQpc > 0 && tickAnchor100ns > 0 && tickFreq > 0)
            {
                // Heuristic: choose the anchor that is closest in magnitude to the wrapper clock.
                // If wrapper "qpc" is actually 100ns ticks (TickCount-based / uptime), it will be far from QPC.
                double dToQpc = Abs((double)wrapperFirstQpc - qpcAnchorTicks);
                double dToTick = Abs((double)wrapperFirstQpc - tickAnchor100ns);
                wrapperUsesTick100ns = dToTick < dToQpc;
            }

            long bytesPerFrame = (long)channels * (bitsPerSample / 8);
            if (bytesPerFrame <= 0)
            {
                return;
            }

            using (var csvWriter = new StreamWriter(csvPath, append: false, encoding: new UTF8Encoding(false)))
            {
                csvWriter.WriteLine("buffer_index,frame_index_start,frame_index_end,unity_time_start_s,unity_time_end_s,qpc_anchor,qpc_end");

                using var fs = new FileStream(jsonlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs);

                long bufferIndex = 0;
                long totalBytes = 0;
                string line;

                while ((line = reader.ReadLine()) != null)
                {
                    if (line.IndexOf("\"qpc_freq\"", StringComparison.Ordinal) >= 0) continue;
                    if (line.IndexOf("\"qpc_start\"", StringComparison.Ordinal) >= 0) continue;
                    if (line.IndexOf("\"qpc\"", StringComparison.Ordinal) < 0) continue;

                    long qpc = TryParseLongJsonField(line, "qpc") ?? 0;
                    long bytes = TryParseLongJsonField(line, "bytes") ?? 0;
                    long totalBytesInLine = TryParseLongJsonField(line, "total_bytes") ?? 0;

                    if (qpc <= 0 || bytes <= 0)
                    {
                        continue;
                    }

                    if (totalBytesInLine > 0)
                    {
                        totalBytes = totalBytesInLine;
                    }
                    else
                    {
                        totalBytes += bytes;
                    }

                    long framesInBuffer = bytes / bytesPerFrame;
                    long frameEnd = totalBytes / bytesPerFrame;
                    long frameStart = frameEnd - framesInBuffer;

                    double bufferDurationS = framesInBuffer / (double)sampleRate;
                    long qpcStartTicks = qpc - (long)Math.Round(bufferDurationS * qpcFreq);

                    double unityEnd;
                    double unityStart;
                    if (wrapperUsesTick100ns)
                    {
                        // Wrapper "qpc" is actually 100ns ticks at tickFreq.
                        unityEnd = unityAnchorTimeS + ((qpc - tickAnchor100ns) / (double)tickFreq);
                        unityStart = unityAnchorTimeS + ((qpcStartTicks - tickAnchor100ns) / (double)tickFreq);
                    }
                    else
                    {
                        unityEnd = unityAnchorTimeS + ((qpc - qpcAnchorTicks) / (double)qpcFreq);
                        unityStart = unityAnchorTimeS + ((qpcStartTicks - qpcAnchorTicks) / (double)qpcFreq);
                    }

                    csvWriter.Write(bufferIndex.ToString(CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(frameStart.ToString(CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(frameEnd.ToString(CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(unityStart.ToString("R", CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(unityEnd.ToString("R", CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(qpcAnchorTicks.ToString(CultureInfo.InvariantCulture));
                    csvWriter.Write(",");
                    csvWriter.Write(qpc.ToString(CultureInfo.InvariantCulture));
                    csvWriter.WriteLine();

                    bufferIndex++;
                }
            }
        }
    }
}
