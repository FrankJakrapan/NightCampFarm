using NightCamp.Core;

namespace NightCamp.Tests;

public class MenuPrefsTests
{
    [Fact]
    public void Order_KeepsSaved_DropsUnknown_AppendsNew() =>
        Assert.Equal(["c", "a", "b"], MenuPrefs.Order(["c", "gone", "a", "c"], ["a", "b", "c"]));

    [Fact]
    public void Move_SwapsAndStopsAtEdges()
    {
        List<string> list = ["a", "b", "c"];
        MenuPrefs.Move(list, "c", -1);
        Assert.Equal(["a", "c", "b"], list);
        MenuPrefs.Move(list, "a", -1);
        MenuPrefs.Move(list, "b", 1);
        MenuPrefs.Move(list, "x", 1);
        Assert.Equal(["a", "c", "b"], list);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips_AndBrokenFileGivesDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "menu.json");
        new MenuPrefs { Groups = ["b"], Folded = ["a"], SideCompact = true, Home = [] }.Save(path);
        var p = MenuPrefs.Load(path);
        Assert.Equal(["b"], p.Groups);
        Assert.Equal(["a"], p.Folded);
        Assert.True(p.SideCompact);
        Assert.Empty(p.Home!);
        File.WriteAllText(path, "{ not json");
        Assert.Null(MenuPrefs.Load(path).Home);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
