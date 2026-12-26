using System;
using System.Windows;
using Microsoft.Win32;

namespace Bitwarden.AutoType.Desktop.Helpers;

public enum Look
{
    Light,
    Dark,
    HighContrast,
}

/// <summary>Gives the application the colours that fit the settings of Windows, and changes them when those change.</summary>
public sealed class ThemeService
{
    private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly ResourceDictionary _resources;
    private ResourceDictionary? _colours;

    public ThemeService(ResourceDictionary resources)
    {
        _resources = resources;
    }

    /// <summary>The colour of the taskbar can differ from that of the windows.</summary>
    public static bool IsTaskbarDark => IsDark("SystemUsesLightTheme", ifMissing: true);

    public static Look Current => SystemParameters.HighContrast ? Look.HighContrast : IsDark("AppsUseLightTheme", ifMissing: false) ? Look.Dark : Look.Light;

    /// <summary>Uses the colours of now and follows every change until the program ends.</summary>
    public static void Follow(Application application)
    {
        var service = new ThemeService(application.Resources);
        service.Use(Current);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
            {
                application.Dispatcher.BeginInvoke(() => service.Use(Current));
            }
        };
    }

    public void Use(Look look)
    {
        var colours = Load(look);
        _resources.MergedDictionaries.Add(colours);
        if (_colours is not null)
        {
            _resources.MergedDictionaries.Remove(_colours);
        }

        _colours = colours;
    }

    public static ResourceDictionary Load(Look look)
    {
        return new ResourceDictionary { Source = new Uri($"pack://application:,,,/Bitwarden.AutoType.Desktop;component/Themes/{look}.xaml") };
    }

    private static bool IsDark(string name, bool ifMissing) => Registry.GetValue(Personalize, name, null) is int value ? value == 0 : ifMissing;
}
