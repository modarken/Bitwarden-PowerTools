using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.AutoType.Desktop.Helpers;

public static class HostBuilderExtensions
{
    public static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions()
    { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="contents">Completes "The file with your ...".</param>
    public static IHostBuilder ConfigureUserLocalAppDataJsonFile<T>(this IHostBuilder hostBuilder, string folderName,
        string fileName, string contents, out T instance, out Action<T> saveSettingsToFile) where T : class, new()
    {
        var dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folderName);
        Directory.CreateDirectory(dataPath);

        var file = new SettingsFile<T>(Path.Combine(dataPath, fileName), contents);
        var singleton = instance = file.Load();
        Action<T> save = saveSettingsToFile = file.Save;

        return hostBuilder.ConfigureServices((_, services) =>
        {
            services.AddSingleton(singleton);
            services.AddSingleton(save);
            services.AddSingleton(file);
            services.AddSingleton<ISettingsFile>(file);
        });
    }
}