using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

/// <summary>
/// A thread-safe class which holds a queue of actions to execute on the next Update() call.
/// This is particularly useful for making thread-safe calls to Unity APIs.
/// </summary>
public class UnityMainThreadDispatcher : MonoBehaviour
{
    private static readonly Queue<Action> _executionQueue = new Queue<Action>();
    private static UnityMainThreadDispatcher _instance = null;
    
    public static UnityMainThreadDispatcher Instance()
    {
        if (_instance == null)
        {
            _instance = FindObjectOfType<UnityMainThreadDispatcher>();
            if (_instance == null)
            {
                GameObject go = new GameObject("UnityMainThreadDispatcher");
                _instance = go.AddComponent<UnityMainThreadDispatcher>();
                DontDestroyOnLoad(go);
            }
        }
        return _instance;
    }
    
    void Awake()
    {
        if (_instance == null)
        {
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }
    }
    
    void Update()
    {
        lock(_executionQueue)
        {
            while (_executionQueue.Count > 0)
            {
                _executionQueue.Dequeue().Invoke();
            }
        }
    }
    
    /// <summary>
    /// Enqueue an action to be executed on the main thread.
    /// </summary>
    /// <param name="action">The action to execute on the main thread.</param>
    public void Enqueue(Action action)
    {
        if (action == null)
        {
            Debug.LogError("UnityMainThreadDispatcher: Action cannot be null");
            return;
        }
        
        lock(_executionQueue)
        {
            _executionQueue.Enqueue(action);
        }
    }
    
    /// <summary>
    /// Enqueue an action to be executed on the main thread and wait until it's done.
    /// </summary>
    /// <param name="action">The action to execute on the main thread.</param>
    public void EnqueueAndWait(Action action)
    {
        if (action == null)
        {
            Debug.LogError("UnityMainThreadDispatcher: Action cannot be null");
            return;
        }
        
        // If we're already on the main thread, just execute the action
        if (Thread.CurrentThread.ManagedThreadId == 1)
        {
            action();
            return;
        }
        
        // Otherwise, use a ManualResetEvent to wait for the action to complete
        ManualResetEvent resetEvent = new ManualResetEvent(false);
        
        Enqueue(() =>
        {
            action();
            resetEvent.Set();
        });
        
        resetEvent.WaitOne();
    }
}
