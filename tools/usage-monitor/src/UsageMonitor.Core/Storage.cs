using System.Text.Json;
using System.Text.RegularExpressions;

namespace UsageMonitor.Core;

public sealed class Storage
{
    public string Root { get; }
    public string SettingsPath => Path.Combine(Root, "config.json");
    public Storage(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsageMonitor");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Path.Combine(Root, "state"));
    }
    public static bool ValidId(string id) => !string.IsNullOrEmpty(id) && Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);
    public string SnapshotPath(string id) => ValidId(id) ? Path.Combine(Root, "state", id + ".json") : throw new ArgumentException("Invalid profile ID");
    public AppSettings LoadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            var settings = new AppSettings();
            SaveSettings(settings);
            return settings;
        }
        string json = File.ReadAllText(SettingsPath);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonData.Options) ?? throw new InvalidDataException("설정 파일을 읽을 수 없습니다.");
        using var document = JsonDocument.Parse(json);
        bool migrate = loaded.Version < 3 || document.RootElement.Get("browserPairingKey") is not null || document.RootElement.Get("notifications") is not null;
        migrate |= loaded.Profiles.RemoveAll(profile => profile.Kind is not ("claude" or "codex")) > 0;
        if (migrate)
        {
            loaded.Version = 3;
            SaveSettings(loaded);
        }
        return loaded;
    }
    public void SaveSettings(AppSettings settings) => AtomicWrite(SettingsPath, JsonSerializer.Serialize(settings, JsonData.Options));
    public UsageSnapshot? Read(string id)
    {
        try { return JsonSerializer.Deserialize<UsageSnapshot>(File.ReadAllText(SnapshotPath(id)), JsonData.Options); }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }
    public void Save(UsageSnapshot snapshot)
    {
        Validate(snapshot);
        string name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Root + snapshot.ProfileId)))[..24];
        using var mutex = new Mutex(false, "UsageMonitor.Snapshot." + name);
        bool acquired;
        try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException("사용량 파일이 사용 중입니다.");
        try
        {
            var old = Read(snapshot.ProfileId);
            if (old is not null && old.ObservedAt > snapshot.ObservedAt) return;
            AtomicWrite(SnapshotPath(snapshot.ProfileId), JsonSerializer.Serialize(snapshot, JsonData.Options));
        }
        finally { mutex.ReleaseMutex(); }
    }
    public static void Validate(UsageSnapshot s)
    {
        if (!ValidId(s.ProfileId) || s.Source is not ("claude-statusline" or "claude-usage" or "codex-app-server")) throw new InvalidDataException("Unknown source");
        if (s.Windows is null || s.Windows.Count > 20 || s.Account?.Length > 200 || s.SessionId?.Length > 128) throw new InvalidDataException("Invalid snapshot");
        if (s.ObservedAt > DateTimeOffset.UtcNow.AddMinutes(2) || s.ObservedAt < DateTimeOffset.UnixEpoch) throw new InvalidDataException("Invalid observation time");
        if (s.ContextRemainingPercent is { } context && (!double.IsFinite(context) || context < 0 || context > 100)) throw new InvalidDataException("Invalid context percentage");
        foreach (var w in s.Windows)
            if (w is null || w.Key is null || w.Label is null || !double.IsFinite(w.UsedPercent) || w.UsedPercent < 0 || w.UsedPercent > 1000 || w.Key.Length > 100 || w.Label.Length > 120 || w.ResetText?.Length > 200)
                throw new InvalidDataException("Invalid usage window");
    }
    public static void AtomicWrite(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, contents, new System.Text.UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
