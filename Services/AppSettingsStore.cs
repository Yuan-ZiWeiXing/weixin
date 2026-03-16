using System.Text.Json;
using WeixinMultiManager.Models;

namespace WeixinMultiManager.Services;

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;

    public AppSettingsStore()
    {
        var appDirectory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WeixinMultiManager");

        _settingsFilePath = System.IO.Path.Combine(appDirectory, "settings.json");
    }

    public async Task<AppSettings> LoadAsync()
    {
        try
        {
            if (!System.IO.File.Exists(_settingsFilePath))
            {
                return CreateDefaultSettings();
            }

            await using var stream = System.IO.File.OpenRead(_settingsFilePath);
            var settings = await JsonSerializer.DeserializeAsync<AppSettings>(stream, SerializerOptions);
            return settings ?? CreateDefaultSettings();
        }
        catch
        {
            return CreateDefaultSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings)
    {
        Save(settings);
        await Task.CompletedTask;
    }

    public void Save(AppSettings settings)
    {
        var directory = System.IO.Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        System.IO.File.WriteAllText(_settingsFilePath, json);
    }

    public string GetSettingsFilePath()
    {
        return _settingsFilePath;
    }

    private static AppSettings CreateDefaultSettings()
    {
        return new AppSettings
        {
            AccountSlots =
            {
                new WeChatAccountSlot
                {
                    DisplayName = "账号 1",
                    Notes = "第一个微信槽位"
                }
            }
        };
    }
}
