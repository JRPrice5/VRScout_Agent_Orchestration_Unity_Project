using UnityEngine;
using UnityEngine.UI;
using XRT_OVR_Grabber;

/// <summary>
/// Simple controller for PoseReplayManager that provides keyboard and optional UI controls
/// </summary>
public class PoseReplayController : MonoBehaviour
{
    [Header("References")]
    [SerializeField]
    [Tooltip("Reference to the PoseReplayManager to control")]
    private PoseReplayManager poseReplayManager;

    [Header("Keyboard Controls")]
    [SerializeField]
    [Tooltip("Key to start/stop replay")]
    private KeyCode toggleReplayKey = KeyCode.R;

    [SerializeField]
    [Tooltip("Key to pause/resume replay")]
    private KeyCode togglePauseKey = KeyCode.Space;

    [SerializeField]
    [Tooltip("Key to move replay time forward by 0.1 seconds")]
    private KeyCode forwardTimeKey = KeyCode.RightArrow;

    [SerializeField]
    [Tooltip("Key to move replay time backward by 0.1 seconds")]
    private KeyCode backwardTimeKey = KeyCode.LeftArrow;

    [Header("Optional UI Elements")]
    [SerializeField]
    [Tooltip("Button to start/stop replay")]
    private Button toggleReplayButton;

    [SerializeField]
    [Tooltip("Button to pause/resume replay")]
    private Button togglePauseButton;

    [SerializeField]
    [Tooltip("Text component to show current replay status")]
    private Text statusText;

    private void Start()
    {
        // Auto-find PoseReplayManager if not assigned
        if (poseReplayManager == null)
        {
            poseReplayManager = FindObjectOfType<PoseReplayManager>();
            if (poseReplayManager == null)
            {
                Debug.LogError("PoseReplayController: No PoseReplayManager found in the scene!");
            }
        }

        // Set up UI buttons if they exist
        if (toggleReplayButton != null)
        {
            toggleReplayButton.onClick.AddListener(ToggleReplay);
        }

        if (togglePauseButton != null)
        {
            togglePauseButton.onClick.AddListener(TogglePause);
        }

        UpdateStatusText();
    }

    private void Update()
    {
        if (poseReplayManager == null)
            return;

        // Check for keyboard input
        if (Input.GetKeyDown(toggleReplayKey))
        {
            ToggleReplay();
        }

        if (Input.GetKeyDown(togglePauseKey))
        {
            TogglePause();
        }

        // Time scrubbing controls
        if (Input.GetKeyDown(forwardTimeKey))
        {
            MoveTimeForward();
        }

        if (Input.GetKeyDown(backwardTimeKey))
        {
            MoveTimeBackward();
        }

        // Update UI status if needed
        UpdateStatusText();
    }

    /// <summary>
    /// Toggles between starting and stopping replay
    /// </summary>
    public void ToggleReplay()
    {
        if (poseReplayManager == null)
            return;

        if (poseReplayManager.isReplaying)
        {
            poseReplayManager.StopReplay();
            Debug.Log("Replay stopped via controller");
        }
        else
        {
            poseReplayManager.StartReplay();
            Debug.Log("Replay started via controller");
        }

        UpdateStatusText();
    }

    /// <summary>
    /// Toggles pause state of current replay
    /// </summary>
    public void TogglePause()
    {
        if (poseReplayManager == null)
            return;
        
        poseReplayManager.TogglePauseReplay();
        Debug.Log("Replay pause toggled via controller");
        
        UpdateStatusText();
    }

    /// <summary>
    /// Updates the status text UI element if it exists
    /// </summary>
    private void UpdateStatusText()
    {
        if (statusText == null || poseReplayManager == null)
            return;

        if (poseReplayManager.isReplaying)
        {
            statusText.text = "Status: Replaying";
        }
        else
        {
            statusText.text = "Status: Stopped";
        }
    }

    /// <summary>
    /// Helper method to set the PoseReplayManager reference
    /// </summary>
    public void SetPoseReplayManager(PoseReplayManager manager)
    {
        poseReplayManager = manager;
        UpdateStatusText();
    }

    /// <summary>
    /// Moves the replay time forward by 0.1 seconds
    /// </summary>
    public void MoveTimeForward()
    {
        if (poseReplayManager == null || !poseReplayManager.isReplaying)
            return;

        // Adjust the replay time and let PoseReplayManager handle the frame index update in its Update loop
        poseReplayManager.currentReplayTime += 0.1f;
        Debug.Log($"Moved replay time forward to {poseReplayManager.currentReplayTime:F2}s");
    }

    /// <summary>
    /// Moves the replay time backward by 0.1 seconds
    /// </summary>
    public void MoveTimeBackward()
    {
        if (poseReplayManager == null || !poseReplayManager.isReplaying)
            return;

        poseReplayManager.currentReplayTime -= 0.1f;
        // Ensure we don't go below 0
        if (poseReplayManager.currentReplayTime < 0)
            poseReplayManager.currentReplayTime = 0;
            
        // PoseReplayManager will handle the frame index update in its Update loop
        Debug.Log($"Moved replay time backward to {poseReplayManager.currentReplayTime:F2}s");
    }
}
