using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Tests;

public sealed class DefaultMapTests
{
    [Fact]
    public void FreshInstall_HasNoMaps()
    {
        var s = new AppSettings();
        Assert.False(s.HasMainMap);
        Assert.Empty(s.BackupMaps);
    }

    [Fact]
    public void SavedMaps_SurviveUpdate()
    {
        var saved = JsonSerializer.Serialize(new AppSettings { MainMap = TestMaps.Main, BackupMaps = TestMaps.Backups }, AppSettings.Json);
        Assert.DoesNotContain("HasMainMap", saved);
        var s = JsonSerializer.Deserialize<AppSettings>(saved, AppSettings.Json)!;
        Assert.True(s.HasMainMap);
        Assert.Equal(TestMaps.Main.Name, s.MainMap.Name);
        Assert.Equal(2, s.BackupMaps.Count);
    }
}
