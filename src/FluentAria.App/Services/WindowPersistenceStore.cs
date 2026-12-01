using System.Text.Json;
using WinUIEx;

namespace FluentAria.App.Services;

internal static class WindowPersistenceStore
{
    private static readonly string StoragePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FluentAria", "window-placement.json");

    public static void Initialize()
    {
        var storage = new Dictionary<string, object>();
        try
        {
            if (File.Exists(StoragePath))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StoragePath));
                if (saved is not null)
                    foreach (var entry in saved) storage[entry.Key] = entry.Value;
            }
        }
        catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to restore window placement"); }
        WindowManager.PersistenceStorage = storage;
    }

    public static void Save()
    {
        try
        {
            if (WindowManager.PersistenceStorage is not { } storage) return;
            Directory.CreateDirectory(Path.GetDirectoryName(StoragePath)!);
            var strings = storage.Where(entry => entry.Value is string)
                .ToDictionary(entry => entry.Key, entry => (string)entry.Value);
            File.WriteAllText(StoragePath, JsonSerializer.Serialize(strings));
        }
        catch (Exception ex) { Serilog.Log.Debug(ex, "Unable to save window placement"); }
    }
}
