using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json.Linq;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Narrow loopback API for connecting Infliction to the running GC companion.
/// The bridge accepts only avatar and presentation commands understood by Unity.
/// </summary>
public sealed class CompanionLocalBridge : IDisposable
{
    public const int DefaultPort = 8378;
    private readonly TcpListener _listener = new(IPAddress.Loopback, DefaultPort);
    private readonly Func<object, Task<bool>> _send;
    private readonly Func<bool> _ready;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _capabilityLock = new();
    private string[] _supportedMorphs = [];
    private string[] _supportedMaterials = [];
    private string[] _supportedOutfits = [];
    private Task? _loop;

    public CompanionLocalBridge(Func<object, Task<bool>> send, Func<bool> ready)
    {
        _send = send;
        _ready = ready;
    }

    public void Start()
    {
        if (_loop != null) return;
        try
        {
            _listener.Start(4);
            _loop = ServeAsync(_stop.Token);
        }
        catch (SocketException)
        {
            // Another GC instance already owns the endpoint. Keep the desktop app usable.
        }
    }

    public void SetCapabilities(IEnumerable<string> morphs, IEnumerable<string> materials, IEnumerable<string> outfits)
    {
        var cleanMorphs = morphs.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(512).ToArray();
        var cleanMaterials = materials.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(32).ToArray();
        var cleanOutfits = outfits.Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(64).ToArray();
        lock (_capabilityLock)
        {
            _supportedMorphs = cleanMorphs;
            _supportedMaterials = cleanMaterials;
            _supportedOutfits = cleanOutfits;
        }
    }

    private async Task ServeAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = HandleAsync(client, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (ct.IsCancellationRequested) { break; }
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            var stream = client.GetStream();
            try
            {
                var headerBytes = new List<byte>(512);
                var one = new byte[1];
                var matched = 0;
                while (headerBytes.Count < 8192)
                {
                    if (await stream.ReadAsync(one.AsMemory(0, 1), ct) == 0) return;
                    var value = one[0];
                    headerBytes.Add(value);
                    matched = (matched, value) switch
                    {
                        (0, 13) => 1,
                        (1, 10) => 2,
                        (2, 13) => 3,
                        (3, 10) => 4,
                        (_, 13) => 1,
                        _ => 0
                    };
                    if (matched == 4) break;
                }
                if (matched != 4)
                {
                    await WriteJsonAsync(stream, 431, "{\"error\":\"headers_too_large\"}", ct);
                    return;
                }

                var headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
                var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (requestLine.Length < 2)
                {
                    await WriteJsonAsync(stream, 400, "{\"error\":\"invalid_request\"}", ct);
                    return;
                }
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator > 0) headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
                }
                if (headers.ContainsKey("Origin"))
                {
                    await WriteJsonAsync(stream, 403, "{\"error\":\"browser_origin_not_allowed\"}", ct);
                    return;
                }

                var method = requestLine[0];
                var path = requestLine[1].Split('?', 2)[0];
                if (method == "GET" && path == "/status")
                {
                    string[] supportedMorphs;
                    string[] supportedMaterials;
                    string[] supportedOutfits;
                    lock (_capabilityLock)
                    {
                        supportedMorphs = [.. _supportedMorphs];
                        supportedMaterials = [.. _supportedMaterials];
                        supportedOutfits = [.. _supportedOutfits];
                    }
                    var status = new JObject
                    {
                        ["service"] = "GustavosCompanion",
                        ["connected"] = _ready(),
                        ["supportedMorphs"] = JArray.FromObject(supportedMorphs),
                        ["supportedMaterials"] = JArray.FromObject(supportedMaterials),
                        ["supportedOutfits"] = JArray.FromObject(supportedOutfits),
                        ["availableAvatars"] = ScanAvailableAvatars(),
                        ["commands"] = new JArray("avatar.set", "avatar.customize", "avatar.learn_motion", "avatar.play_motion", "avatar.desktop_mode", "avatar.emotion", "avatar.pose", "avatar.outfit", "avatar.scene")
                    };
                    await WriteJsonAsync(stream, 200, status.ToString(), ct);
                    return;
                }
                if (method != "POST" || path != "/command")
                {
                    await WriteJsonAsync(stream, 404, "{\"error\":\"not_found\"}", ct);
                    return;
                }
                if (!_ready())
                {
                    await WriteJsonAsync(stream, 503, "{\"error\":\"companion_not_ready\"}", ct);
                    return;
                }
                if (!headers.TryGetValue("Content-Length", out var lengthText) ||
                    !int.TryParse(lengthText, out var length) || length < 0 || length > 65_536 ||
                    headers.ContainsKey("Transfer-Encoding"))
                {
                    await WriteJsonAsync(stream, 413, "{\"error\":\"invalid_or_oversized_body\"}", ct);
                    return;
                }
                var bodyBytes = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var count = await stream.ReadAsync(bodyBytes.AsMemory(read, length - read), ct);
                    if (count == 0) throw new EndOfStreamException();
                    read += count;
                }

                var input = JObject.Parse(Encoding.UTF8.GetString(bodyBytes));
                var command = (string?)input["command"];
                var args = input["arguments"] as JObject ?? new JObject();
                object? unityCommand = command switch
                {
                    "avatar.set" when SafeModelAssetPath((string?)args["path"]) => BuildLoadModelCommand((string)args["path"]!),
                    "avatar.customize" when TryBuildCustomization(args, out var customization) => customization,
                    "avatar.learn_motion" when TryBuildLearnedMotion(args, out var learnedMotion) => learnedMotion,
                    "avatar.play_motion" when SafeToken((string?)args["name"], 64) => new { cmd = "playLearnedMotion", name = (string)args["name"]! },
                    "avatar.desktop_mode" when args["enabled"]?.Type == JTokenType.Boolean => new { cmd = "desktopMode", enabled = (bool)args["enabled"]! },
                    "avatar.emotion" when SafeToken((string?)args["emotion"], 32) => new { cmd = "setEmotion", emotion = (string)args["emotion"]!, intensity = Math.Clamp((double?)args["intensity"] ?? 0.7, 0, 1) },
                    "avatar.pose" when SafeToken((string?)args["name"], 64) => new { cmd = "playPose", name = (string)args["name"]! },
                    "avatar.outfit" when SupportsOutfit((string?)args["outfit"]) => new { cmd = "setOutfit", outfit = (string)args["outfit"]! },
                    "avatar.scene" when SafeToken((string?)args["scene"], 64) => new { cmd = "setBackground", type = "preset", value = (string)args["scene"]! },
                    _ => null
                };
                if (unityCommand == null)
                {
                    await WriteJsonAsync(stream, 400, "{\"error\":\"invalid_command_or_arguments\"}", ct);
                    return;
                }
                if (!await _send(unityCommand))
                {
                    await WriteJsonAsync(stream, 503, "{\"error\":\"unity_did_not_acknowledge\"}", ct);
                    return;
                }
                await WriteJsonAsync(stream, 200, "{\"ok\":true}", ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                try { await WriteJsonAsync(stream, 400, "{\"error\":\"invalid_request\"}", CancellationToken.None); }
                catch { }
            }
        }
    }

    private static bool SafeToken(string? value, int max) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static bool SafeModelAssetPath(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 2048 && Path.IsPathFullyQualified(value) && File.Exists(value) &&
        new[] { ".vrm", ".bundle", ".unity3d" }.Contains(Path.GetExtension(value), StringComparer.OrdinalIgnoreCase);

    private static object BuildLoadModelCommand(string path) =>
        string.Equals(Path.GetExtension(path), ".vrm", StringComparison.OrdinalIgnoreCase)
            ? new { cmd = "loadVrm", path }
            : new { cmd = "loadDaz", path };

    private static JArray ScanAvailableAvatars()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GustavosCompanion", "Avatars"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GustavosCompanion", "Avatars"),
            Path.Combine(AppContext.BaseDirectory, "Assets", "Avatars")
        };
        var result = new JArray();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var pattern in new[] { "*.vrm", "*.bundle", "*.unity3d" })
                {
                    foreach (var path in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).Take(100 - result.Count))
                    {
                        result.Add(new JObject
                        {
                            ["name"] = Path.GetFileNameWithoutExtension(path),
                            ["path"] = path,
                            ["format"] = Path.GetExtension(path).TrimStart('.').ToLowerInvariant()
                        });
                        if (result.Count >= 100) return result;
                    }
                }
            }
            catch { }
        }
        return result;
    }

    private bool TryBuildCustomization(JObject args, out object? command)
    {
        command = null;
        var morphInput = args["morphs"] as JObject ?? new JObject();
        var materialInput = args["materials"] as JObject ?? new JObject();
        if (morphInput.Count == 0 && materialInput.Count == 0) return false;
        if (morphInput.Count > 512 || materialInput.Count > 32) return false;
        string[] supportedMorphs;
        string[] supportedMaterials;
        lock (_capabilityLock)
        {
            supportedMorphs = [.. _supportedMorphs];
            supportedMaterials = [.. _supportedMaterials];
        }
        var morphs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in morphInput.Properties())
        {
            if (!supportedMorphs.Contains(item.Name, StringComparer.OrdinalIgnoreCase) ||
                item.Value.Type != JTokenType.Float && item.Value.Type != JTokenType.Integer) return false;
            var value = (double)item.Value;
            if (!double.IsFinite(value) || value < -1 || value > 1) return false;
            morphs[item.Name] = (float)value;
        }
        var materials = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in materialInput.Properties())
        {
            var color = (string?)item.Value;
            if (!supportedMaterials.Contains(item.Name, StringComparer.OrdinalIgnoreCase) ||
                color is null || color.Length != 7 || color[0] != '#' ||
                !color.Skip(1).All(Uri.IsHexDigit)) return false;
            materials[item.Name] = color;
        }
        command = new { cmd = "loadConfig", morphs, materials };
        return true;
    }

    private bool SupportsOutfit(string? name)
    {
        if (!SafeToken(name, 64)) return false;
        lock (_capabilityLock) return _supportedOutfits.Contains(name!, StringComparer.OrdinalIgnoreCase);
    }

    private static bool TryBuildLearnedMotion(JObject args, out object? command)
    {
        command = null;
        var name = (string?)args["name"];
        var description = (string?)args["description"];
        var frames = args["frames"] as JArray;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 ||
            !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
            string.IsNullOrWhiteSpace(description) || description.Length > 400 ||
            frames is null || frames.Count is < 2 or > 10) return false;
        var knownBones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Hips","Spine","Chest","UpperChest","Neck","Head","LeftShoulder","RightShoulder",
            "LeftUpperArm","RightUpperArm","LeftLowerArm","RightLowerArm","LeftHand","RightHand",
            "LeftIndexDistal","LeftIndexIntermediate","LeftIndexProximal","RightIndexDistal","RightIndexIntermediate","RightIndexProximal",
            "LeftThumbDistal","LeftThumbIntermediate","LeftThumbProximal","RightThumbDistal","RightThumbIntermediate","RightThumbProximal",
            "LeftUpperLeg","RightUpperLeg","LeftLowerLeg","RightLowerLeg","LeftFoot","RightFoot","LeftToes","RightToes"
        };
        var outputFrames = new JArray();
        var totalDuration = 0d;
        foreach (var frame in frames.OfType<JObject>())
        {
            if (!TryNumber(frame["duration"], out var duration) || duration is < 0.1 or > 10 ||
                frame["bones"] is not JArray bones || bones.Count is < 1 or > 32) return false;
            totalDuration += duration;
            var entries = new JArray();
            foreach (var item in bones.OfType<JObject>())
            {
                var bone = (string?)item["bone"];
                if (bone is null || !knownBones.Contains(bone) ||
                    !TryNumber(item["x"], out var x) || x is < -180 or > 180 ||
                    !TryNumber(item["y"], out var y) || y is < -180 or > 180 ||
                    !TryNumber(item["z"], out var z) || z is < -180 or > 180) return false;
                var blend = TryNumber(item["blend"], out var blendValue) ? Math.Clamp(blendValue, 0.05, 1.5) : 0.5;
                entries.Add(new JObject { ["bone"] = bone, ["ex"] = x, ["ey"] = y, ["ez"] = z, ["blend"] = blend });
            }
            if (entries.Count != bones.Count) return false;
            outputFrames.Add(new JObject { ["duration"] = duration, ["bones"] = entries });
        }
        if (outputFrames.Count != frames.Count || totalDuration > 60) return false;
        command = new JObject { ["cmd"] = "learnMotion", ["name"] = name, ["description"] = description, ["frames"] = outputFrames };
        return true;
    }

    private static bool TryNumber(JToken? token, out double value) =>
        double.TryParse(token?.ToString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static async Task WriteJsonAsync(NetworkStream stream, int status, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 413 => "Payload Too Large", 431 => "Request Header Fields Too Large", 503 => "Service Unavailable", _ => "Error" };
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(bytes, ct);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch { }
        _stop.Dispose();
    }
}
