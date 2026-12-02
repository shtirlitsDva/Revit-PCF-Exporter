using System.Text.Json;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Persistence;

/// <summary>
/// The place panel's per-user choices (last profile, snap step) in <c>%APPDATA%\Norsyn\Instruments\settings.json</c>.
/// An edge. Settings are a convenience: a missing, unreadable or broken file gives the defaults instead of an error.
/// </summary>
public sealed class FileSettingsStore(string path) : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Norsyn", "Instruments", "settings.json");

    public string Path { get; } = path;

    public PanelSettings Load()
    {
        try
        {
            if (!File.Exists(Path))
                return PanelSettings.Default;
            SettingsDto dto = JsonSerializer.Deserialize<SettingsDto>(File.ReadAllText(Path), Options) ?? new SettingsDto();
            return new PanelSettings(
                dto.LastProfile is { } name && ProfileName.Create(name) is { IsSuccess: true } valid ? valid.Value : Maybe<ProfileName>.None,
                dto.SnapStep is { } step && Enum.IsDefined(typeof(SnapStep), step) ? (SnapStep)step : PanelSettings.Default.SnapStep);
        }
        // Settings are a convenience: a missing, locked or garbled file means the defaults.
        catch (IOException)
        {
            return PanelSettings.Default;
        }
        catch (UnauthorizedAccessException)
        {
            return PanelSettings.Default;
        }
        catch (JsonException)
        {
            return PanelSettings.Default;
        }
    }

    public UnitResult<InstrumentsError> Save(PanelSettings settings)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path) ?? ".");
            var dto = new SettingsDto
            {
                LastProfile = settings.LastProfile.Match(n => (string?)n.Value, () => null),
                SnapStep = (int)settings.SnapStep,
            };
            File.WriteAllText(Path, JsonSerializer.Serialize(dto, Options));
            return UnitResult.Success<InstrumentsError>();
        }
        catch (IOException ex)
        {
            return InstrumentsError.Io("settings.save", $"Cannot save the panel settings to {Path}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            return InstrumentsError.Io("settings.save", $"Cannot save the panel settings to {Path}: {ex.Message}");
        }
    }

    private sealed class SettingsDto
    {
        public string? LastProfile { get; init; }
        public int? SnapStep { get; init; }
    }
}
