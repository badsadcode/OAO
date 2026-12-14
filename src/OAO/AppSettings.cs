using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OAO;

/// <summary>
/// Everything OAO remembers, saved as JSON in %APPDATA%\OAO\settings.json.
/// The stream key is encrypted with Windows DPAPI (only your Windows account can read it back).
/// </summary>
public sealed class AppSettings
{
    public string? ObsPath { get; set; }
    public string StreamServer { get; set; } = OAO.Engine.StreamTarget.YouTubeRtmps;
    public string? StreamKeyProtected { get; set; }
    public string RecordFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "OAO");
    public int VideoBitrateKbps { get; set; } = 6000;
    public uint Fps { get; set; } = 60;

    /// <summary>The UI's own layout + theme. OAO's C# side doesn't interpret it; the web UI owns its shape.</summary>
    public JsonObject? Ui { get; set; }

    [JsonIgnore]
    public string? StreamKey
    {
        get
        {
            if (string.IsNullOrEmpty(StreamKeyProtected)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(StreamKeyProtected), Entropy, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }
        set => StreamKeyProtected = string.IsNullOrWhiteSpace(value) ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser));
    }

    private static readonly byte[] Entropy = "OAO stream key v1"u8.ToArray();

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OAO");
    private static string FilePath => Path.Combine(Dir, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new() : new(); }
        catch { return new(); } // a broken file shouldn't stop the show; Save() will rewrite it
    }

    /// <summary>Writes to a temp file first, so a crash mid-save can't leave half a settings file.</summary>
    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
