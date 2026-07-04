using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using UnityEngine;

/// Named Pipe IPC server — accepts WPF client, dispatches line-delimited JSON to main thread.
public class PipeServer : MonoBehaviour
{
    public static PipeServer Instance { get; private set; }

    public event Action<string> LineReceived;

    Thread      _thread;
    StreamWriter _writer;
    bool         _running;

    void Awake()
    {
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        _running = true;
        _thread  = new Thread(Loop) { IsBackground = true, Name = "PipeServer" };
        _thread.Start();
    }

    void Loop()
    {
        while (_running)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(
                    "GustavosCompanion3D",
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.None, 8192, 8192);

                Debug.Log("[Pipe] Waiting for WPF connection...");
                pipe.WaitForConnection();
                Debug.Log("[Pipe] WPF connected.");

                var reader = new StreamReader(pipe, Encoding.UTF8);
                _writer    = new StreamWriter(pipe, Encoding.UTF8) { AutoFlush = true };

                _writer.WriteLine("{\"event\":\"ready\"}");

                while (pipe.IsConnected && _running)
                {
                    var line = reader.ReadLine();
                    if (line == null) break;
                    var captured = line;
                    MainThreadDispatcher.Enqueue(() => LineReceived?.Invoke(captured));
                }

                _writer = null;
                Debug.Log("[Pipe] WPF disconnected — restarting listener.");
            }
            catch (Exception ex) when (_running)
            {
                Debug.LogWarning($"[Pipe] {ex.Message}");
                Thread.Sleep(500);
            }
        }
    }

    public void Send(string json)
    {
        try { _writer?.WriteLine(json); }
        catch { }
    }

    void OnDestroy()
    {
        _running = false;
        _writer  = null;
    }
}
