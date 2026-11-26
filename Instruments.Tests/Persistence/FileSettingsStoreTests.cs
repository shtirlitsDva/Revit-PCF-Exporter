using CSharpFunctionalExtensions;
using Norsyn.Instruments.Application;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using Norsyn.Instruments.Persistence;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Persistence;

public sealed class FileSettingsStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "instruments-settings-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(folder, "sub", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Missing_file_gives_the_defaults() =>
        Assert.Equal(PanelSettings.Default, new FileSettingsStore(File).Load());

    [Fact]
    public void Saved_settings_come_back()
    {
        var store = new FileSettingsStore(File);
        var saved = new PanelSettings(Ok(ProfileName.Create("NN 2022 C02")), SnapStep.FortyFive);
        Assert.True(store.Save(saved).IsSuccess);
        PanelSettings loaded = store.Load();
        Assert.Equal("NN 2022 C02", loaded.LastProfile.Value.Value);
        Assert.Equal(SnapStep.FortyFive, loaded.SnapStep);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{ \"lastProfile\": \"a/b\", \"snapStep\": 7 }")]
    public void A_broken_file_gives_the_defaults(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, content);
        PanelSettings loaded = new FileSettingsStore(File).Load();
        Assert.Equal(Maybe<ProfileName>.None, loaded.LastProfile);
        Assert.Equal(PanelSettings.Default.SnapStep, loaded.SnapStep);
    }
}
