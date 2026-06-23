using System;
using System.Collections.Concurrent;
using UnityEngine;

/// Routes background-thread actions back onto Unity's main thread.
public class MainThreadDispatcher : MonoBehaviour
{
    static MainThreadDispatcher _instance;
    readonly ConcurrentQueue<Action> _queue = new();

    public static MainThreadDispatcher Instance => _instance;

    void Awake()
    {
        _instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Update()
    {
        while (_queue.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { Debug.LogError($"[MTD] {ex}"); }
        }
    }

    public static void Enqueue(Action action) => _instance?._queue.Enqueue(action);
}
