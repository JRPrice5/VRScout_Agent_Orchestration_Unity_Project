using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace OVRT
{
    /// <summary>
    /// Provides optimized texture processing methods for OVRT_Manager
    /// </summary>
    public class OVRT_TextureProcessor : MonoBehaviour
    {
        [Header("Texture Processing Settings")]
        [Tooltip("Enable texture compression to reduce file size")]
        public bool enableTextureCompression = false;

        [Tooltip("Width of compressed textures (if compression is enabled)")]
        public int compressedTextureWidth = 512;

        [Tooltip("Height of compressed textures (if compression is enabled)")]
        public int compressedTextureHeight = 512;

        [Tooltip("JPEG quality (0-100) for saved images")]
        [Range(0, 100)]
        public int jpgQuality = 95;

        [Tooltip("Compute shader for texture flipping and processing")]
        public ComputeShader flipTextureShader;

        // Texture pools for reusing textures
        private Dictionary<string, RenderTexture> renderTexturePool = new Dictionary<string, RenderTexture>();
        private Dictionary<string, Texture2D> texture2DPool = new Dictionary<string, Texture2D>();

        /// <summary>
        /// Synchronously processes and saves a texture for the specified eye
        /// </summary>
        /// <param name="texIn">Input texture to process</param>
        /// <param name="eyeSide">Eye side identifier ("leftEye/" or "rightEye/")</param>
        /// <param name="timeStamp">Timestamp for the filename</param>
        /// <param name="outputPath">Base output path for saving the file</param>
        /// <param name="fileExtension">File extension (.jpg or .png)</param>
        /// <returns>True if processing was successful, false otherwise</returns>
        public bool ProcessAndSaveTexture(Texture2D texIn, string eyeSide, string timeStamp, string outputPath, string fileExtension)
        {
            if (texIn == null)
            {
                Debug.LogError("[OVRT_TextureProcessor] Input texture is null");
                return false;
            }

            try
            {
                // Get or create a render texture from the pool
                RenderTexture source = GetSourceRenderTexture(texIn.width, texIn.height);
                
                // Blit the input texture to the source render texture
                Graphics.Blit(texIn, source);
                
                // Apply compression if enabled
                int finalWidth = texIn.width;
                int finalHeight = texIn.height;
                bool needsResize = enableTextureCompression && compressedTextureWidth > 0 && compressedTextureHeight > 0;
                
                if (needsResize)
                {
                    finalWidth = compressedTextureWidth;
                    finalHeight = compressedTextureHeight;
                }
                    
                // Get or create an output render texture from the pool
                RenderTexture outputRT = GetOutputRenderTexture(finalWidth, finalHeight);
                    
                // Use compute shader for flipping and resizing if available
                if (flipTextureShader != null)
                {
                    // Choose kernel based on whether we need to resize
                    int kernelIndex = needsResize ? 
                        flipTextureShader.FindKernel("FlipAndResize") : 
                        flipTextureShader.FindKernel("FlipVertical");
                        
                    // Set compute shader parameters
                    flipTextureShader.SetTexture(kernelIndex, "InputTexture", source);
                    flipTextureShader.SetTexture(kernelIndex, "OutputTexture", outputRT);
                    flipTextureShader.SetInt("InputWidth", texIn.width);
                    flipTextureShader.SetInt("InputHeight", texIn.height);
                    flipTextureShader.SetInt("OutputWidth", finalWidth);
                    flipTextureShader.SetInt("OutputHeight", finalHeight);
                        
                    // Calculate thread groups (8x8 threads per group)
                    int threadGroupsX = Mathf.CeilToInt(finalWidth / 8.0f);
                    int threadGroupsY = Mathf.CeilToInt(finalHeight / 8.0f);
                        
                    // Dispatch the compute shader
                    flipTextureShader.Dispatch(kernelIndex, threadGroupsX, threadGroupsY, 1);
                }
                else
                {
                    // CPU fallback path if compute shader is not available
                    // Blit to resize
                    Graphics.Blit(source, outputRT);
                        
                    // Get a pooled texture for CPU flipping
                    Texture2D tempTexture = GetResultTexture(finalWidth, finalHeight);
                    RenderTexture.active = outputRT;
                    tempTexture.ReadPixels(new Rect(0, 0, finalWidth, finalHeight), 0, 0);
                    tempTexture.Apply(false);
                        
                    // Flip the texture vertically using CPU method
                    FlipTextureVertically(tempTexture);
                        
                    // Copy back to output render texture
                    Graphics.Blit(tempTexture, outputRT);
                }
                
                // Get or create a result texture from the pool
                Texture2D resultTexture = GetResultTexture(finalWidth, finalHeight);
                
                // Read pixels from the output render texture
                RenderTexture.active = needsResize ? outputRT : source;
                resultTexture.ReadPixels(new Rect(0, 0, finalWidth, finalHeight), 0, 0);
                resultTexture.Apply(false);
                
                // Encode to JPG or PNG
                byte[] encodedData;
                if (fileExtension == ".png")
                {
                    encodedData = resultTexture.EncodeToPNG();
                }
                else
                {
                    encodedData = resultTexture.EncodeToJPG(jpgQuality);
                }
                
                // Reset render texture active
                RenderTexture.active = null;
                
                // Save the file
                string outputLocation = outputPath + eyeSide + timeStamp + fileExtension;
                File.WriteAllBytes(outputLocation, encodedData);
                
                // Log compression info if enabled
                if (needsResize)
                {
                    Debug.Log($"{eyeSide} texture compressed from {texIn.width}x{texIn.height} to {finalWidth}x{finalHeight}");
                }
                
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[OVRT_TextureProcessor] Error processing texture: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Flips a texture vertically using CPU
        /// </summary>
        private void FlipTextureVertically(Texture2D texture)
        {
            Color[] pixels = texture.GetPixels();
            Color[] flippedPixels = new Color[pixels.Length];
            
            int width = texture.width;
            int height = texture.height;
            
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    flippedPixels[y * width + x] = pixels[(height - y - 1) * width + x];
                }
            }
            
            texture.SetPixels(flippedPixels);
            texture.Apply();
        }

        /// <summary>
        /// Gets or creates a RenderTexture from the pool with the specified dimensions and format
        /// </summary>
        private RenderTexture GetRenderTextureFromPool(int width, int height, RenderTextureFormat format = RenderTextureFormat.ARGB32, bool enableRandomWrite = true)
        {
            
            // Create a unique key for this texture configuration
            string key = $"{width}x{height}_{format}_{enableRandomWrite}";
            
            // Check if we have this texture in the pool
            if (renderTexturePool.TryGetValue(key, out RenderTexture rt) && rt != null)
            {
                // Found a pooled texture, return it
                return rt;
            }
            
            // No suitable texture in pool, create a new one
            rt = new RenderTexture(width, height, 0, format, RenderTextureReadWrite.Linear);
            rt.enableRandomWrite = enableRandomWrite;
            rt.Create();
            
            // Add to pool
            renderTexturePool[key] = rt;
            
            return rt;
        }

        /// <summary>
        /// Gets or creates a Texture2D from the pool with the specified dimensions and format
        /// </summary>
        private Texture2D GetTexture2DFromPool(int width, int height, TextureFormat format = TextureFormat.RGB24, bool mipChain = false)
        {
            
            // Create a unique key for this texture configuration
            string key = $"{width}x{height}_{format}_{mipChain}";
            
            // Check if we have this texture in the pool
            if (texture2DPool.TryGetValue(key, out Texture2D tex) && tex != null)
            {
                // Found a pooled texture, return it
                return tex;
            }
            
            // No suitable texture in pool, create a new one
            tex = new Texture2D(width, height, format, mipChain);
            
            // Add to pool
            texture2DPool[key] = tex;
            
            return tex;
        }

        /// <summary>
        /// Gets or creates a RenderTexture from the pool with the specified dimensions (legacy method for backward compatibility)
        /// </summary>
        private RenderTexture GetSourceRenderTexture(int width, int height)
        {
            return GetRenderTextureFromPool(width, height);
        }

        /// <summary>
        /// Gets or creates an output RenderTexture from the pool with the specified dimensions
        /// </summary>
        private RenderTexture GetOutputRenderTexture(int width, int height)
        {
            return GetRenderTextureFromPool(width, height);
        }

        /// <summary>
        /// Gets or creates a result Texture2D from the pool with the specified dimensions (legacy method for backward compatibility)
        /// </summary>
        private Texture2D GetResultTexture(int width, int height)
        {
            return GetTexture2DFromPool(width, height, TextureFormat.RGB24, false);
        }

        /// <summary>
        /// Cleans up all texture pools when the component is destroyed
        /// </summary>
        private void OnDestroy()
        {
            CleanupTexturePool();
        }

        /// <summary>
        /// Releases all pooled textures
        /// </summary>
        public void CleanupTexturePool()
        {
            // Clean up all RenderTextures in the pool
            if (renderTexturePool != null)
            {
                foreach (var rt in renderTexturePool.Values)
                {
                    if (rt != null)
                    {
                        rt.Release();
                        Destroy(rt);
                    }
                }
                renderTexturePool.Clear();
            }
            
            // Clean up all Texture2Ds in the pool
            if (texture2DPool != null)
            {
                foreach (var tex in texture2DPool.Values)
                {
                    if (tex != null)
                    {
                        Destroy(tex);
                    }
                }
                texture2DPool.Clear();
            }
        }
    }
}
