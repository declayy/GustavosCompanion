using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

public class ImageGenerationService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private string _host = "http://localhost:7860";

    private static readonly JsonSerializerOptions _opts = new() { PropertyNameCaseInsensitive = false };

    public void Configure(string host) => _host = host.TrimEnd('/');

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await _http.GetAsync($"{_host}/info", ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// Calls AUTOMATIC1111 txt2img and saves the result as a PNG.
    /// Returns the absolute file path, or null on failure.
    public async Task<string?> GenerateAsync(
        string prompt,
        string negativePrompt    = "",
        int    width             = 512,
        int    height            = 768,
        int    steps             = 20,
        double cfgScale          = 7.0,
        string samplerName       = "DPM++ 2M Karras",
        bool   enableHires       = false,
        double hiresScale        = 1.5,
        double hiresDenoise      = 0.5,
        string hiresUpscaler     = "R-ESRGAN 4x+",
        CancellationToken ct     = default)
    {
        // Build payload as anonymous object — include hi-res fields only when enabled
        object payload;
        if (enableHires)
        {
            payload = new
            {
                prompt,
                negative_prompt        = negativePrompt,
                width,
                height,
                steps,
                cfg_scale              = cfgScale,
                sampler_name           = samplerName,
                batch_size             = 1,
                n_iter                 = 1,
                enable_hr              = true,
                hr_scale               = hiresScale,
                hr_upscaler            = hiresUpscaler,
                denoising_strength     = hiresDenoise,
            };
        }
        else
        {
            payload = new
            {
                prompt,
                negative_prompt = negativePrompt,
                width,
                height,
                steps,
                cfg_scale    = cfgScale,
                sampler_name = samplerName,
                batch_size   = 1,
                n_iter       = 1,
            };
        }

        var json = JsonSerializer.Serialize(payload, _opts);
        var body = new StringContent(json, Encoding.UTF8, "application/json");

        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/sdapi/v1/txt2img") { Content = body };
        using var response = await _http.SendAsync(request, ct);

        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("images", out var images) || images.GetArrayLength() == 0)
            return null;

        var base64 = images[0].GetString();
        if (string.IsNullOrEmpty(base64)) return null;

        var dir  = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                "GustavosCompanion", "images");
        Directory.CreateDirectory(dir);

        var stem = $"gen_{DateTime.Now:yyyyMMdd_HHmmss_fff}";
        var path = Path.Combine(dir, stem + ".png");
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(base64), ct);

        // Write sidecar so the gallery can show the prompt on hover
        var meta = System.Text.Json.JsonSerializer.Serialize(new { prompt, negativePrompt });
        await File.WriteAllTextAsync(Path.Combine(dir, stem + ".json"), meta, ct);

        return path;
    }

    /// Calls AUTOMATIC1111 img2img — uses an existing image as reference for variations.
    /// Returns the absolute file path of the result, or null on failure.
    public async Task<string?> Img2ImgAsync(
        string   sourcePath,
        string   prompt,
        string   negativePrompt  = "",
        double   denoise         = 0.65,
        int      steps           = 25,
        double   cfgScale        = 7.0,
        string   samplerName     = "DPM++ 2M Karras",
        CancellationToken ct     = default)
    {
        if (!File.Exists(sourcePath)) return null;

        var imageBytes  = await File.ReadAllBytesAsync(sourcePath, ct);
        var base64Image = Convert.ToBase64String(imageBytes);

        var payload = new
        {
            init_images          = new[] { base64Image },
            prompt,
            negative_prompt      = negativePrompt,
            steps,
            cfg_scale            = cfgScale,
            sampler_name         = samplerName,
            denoising_strength   = denoise,
            batch_size           = 1,
            n_iter               = 1,
        };

        var json = JsonSerializer.Serialize(payload, _opts);
        var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/sdapi/v1/img2img") { Content = body };
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (!doc.RootElement.TryGetProperty("images", out var images) || images.GetArrayLength() == 0)
            return null;

        var b64 = images[0].GetString();
        if (string.IsNullOrEmpty(b64)) return null;

        var dir  = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                "GustavosCompanion", "images");
        Directory.CreateDirectory(dir);

        var stem = $"img2img_{DateTime.Now:yyyyMMdd_HHmmss_fff}";
        var path = Path.Combine(dir, stem + ".png");
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(b64), ct);

        var meta = JsonSerializer.Serialize(new { prompt, negativePrompt });
        await File.WriteAllTextAsync(Path.Combine(dir, stem + ".json"), meta, ct);

        return path;
    }

    /// Returns all available LoRA names from A1111 (/sdapi/v1/loras).
    public async Task<List<string>> GetLorasAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_host}/sdapi/v1/loras", ct);
            using var doc = JsonDocument.Parse(json);
            var result = new List<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
                if (el.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    result.Add(name);
            return result;
        }
        catch { return []; }
    }

    /// Returns all available SD checkpoint names from A1111 (/sdapi/v1/sd-models).
    public async Task<List<string>> GetSdModelsAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_host}/sdapi/v1/sd-models", ct);
            using var doc = JsonDocument.Parse(json);
            var result = new List<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
                if (el.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title)
                    result.Add(title);
            return result;
        }
        catch { return []; }
    }

    /// Returns all available sampler names from A1111 (/sdapi/v1/samplers).
    public async Task<List<string>> GetSamplersAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_host}/sdapi/v1/samplers", ct);
            using var doc = JsonDocument.Parse(json);
            var result = new List<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
                if (el.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    result.Add(name);
            return result;
        }
        catch { return []; }
    }

    /// Switches the active SD checkpoint via POST /sdapi/v1/options.
    /// Returns true on success.
    public async Task<bool> SetSdModelAsync(string modelTitle, CancellationToken ct = default)
    {
        try
        {
            var payload = new { sd_model_checkpoint = modelTitle };
            var json    = JsonSerializer.Serialize(payload, _opts);
            var body    = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var req  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/sdapi/v1/options") { Content = body };
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// Returns the currently loaded SD checkpoint name.
    public async Task<string> GetCurrentSdModelAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await _http.GetStringAsync($"{_host}/sdapi/v1/options", ct);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("sd_model_checkpoint", out var v)
                ? v.GetString() ?? "" : "";
        }
        catch { return ""; }
    }

    /// Polls the A1111 progress endpoint. Returns (progress 0-1, eta seconds, -1 on error).
    public async Task<(double Progress, double Eta)> GetProgressAsync(CancellationToken ct = default)
    {
        try
        {
            var respJson = await _http.GetStringAsync($"{_host}/sdapi/v1/progress", ct);
            using var doc = JsonDocument.Parse(respJson);
            var root  = doc.RootElement;
            var prog  = root.TryGetProperty("progress",     out var p) ? p.GetDouble() : 0.0;
            var eta   = root.TryGetProperty("eta_relative", out var e) ? e.GetDouble() : -1.0;
            return (prog, eta);
        }
        catch { return (-1.0, -1.0); }
    }

    public void Dispose() => _http.Dispose();
}
