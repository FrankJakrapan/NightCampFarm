using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Tests;

/// <summary>อัปเดตในแอป: รู้ว่ามีเวอร์ชันใหม่ โหลดเฉพาะไฟล์ของโปรเจกต์ และไม่ยอมใช้ไฟล์ที่ตรวจไม่ผ่าน</summary>
public sealed class UpdatesTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ncm-upd-" + Guid.NewGuid().ToString("N")[..8]);
    static readonly byte[] Setup = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("setup file ", 20000)));
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { } }

    static string Json(string tag = "v1.5.0", string? url = null, string? digest = "", string file = "NightCampFarm-Setup-v1.5.0.exe", bool draft = false, bool pre = false) =>
        JsonSerializer.Serialize(new
        {
            tag_name = tag, name = $"{tag} - ของใหม่ · แก้บั๊ก", body = "### หัวข้อ\r\n- ข้อแรก\r\n", draft, prerelease = pre,
            assets = new[]
            {
                new { name = "notes.txt", size = 3L, digest = (string?)null, browser_download_url = "https://example.com/notes.txt" },
                new { name = file, size = (long)Setup.Length, digest = digest == "" ? "sha256:" + Sha(Setup) : digest, browser_download_url = url ?? $"{Updates.Repo}/releases/download/{tag}/{file}" },
            },
        });

    sealed class Fake(byte[] body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? Agent;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            Agent = q.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });
        }
    }

    [Fact]
    public async Task Latest_ReadsVersionTopicNotesAndSetup()
    {
        var h = new Fake(Encoding.UTF8.GetBytes(Json()));
        var r = (await Updates.LatestAsync(Updates.NewClient(h), default))!;
        Assert.Equal(new Version(1, 5, 0), r.Version);
        Assert.Equal("ของใหม่ · แก้บั๊ก", r.Topic);
        Assert.Equal("### หัวข้อ\n- ข้อแรก", r.Notes);
        Assert.Equal(Sha(Setup), r.Sha256);
        Assert.True(r.CanInstall);
        Assert.Equal("NightCampFarm", h.Agent); // ไม่ส่งข้อมูลผู้ใช้
    }

    [Theory]
    [InlineData("1.4.2", "1.4.1", true)]
    [InlineData("1.10.0", "1.9.9", true)]
    [InlineData("1.4.1", "1.4.1.0", false)]
    [InlineData("1.4.0", "1.4.1", false)]
    public void IsNewer_ComparesNumbers(string latest, string current, bool want) => Assert.Equal(want, Updates.IsNewer(Version.Parse(latest), Version.Parse(current)));

    [Fact]
    public void DraftPrereleaseOrOddTag_IsIgnored()
    {
        Assert.Null(Updates.Parse(Json(draft: true)));
        Assert.Null(Updates.Parse(Json(pre: true)));
        Assert.Null(Updates.Parse(Json(tag: "nightly")));
    }

    [Theory]
    [InlineData("https://example.com/NightCampFarm-Setup-v1.5.0.exe", "", "NightCampFarm-Setup-v1.5.0.exe")] // เว็บอื่น
    [InlineData("https://github.com/someone/NightCampFarm/releases/download/v1.5.0/NightCampFarm-Setup-v1.5.0.exe", "", "NightCampFarm-Setup-v1.5.0.exe")]
    [InlineData(null, null, "NightCampFarm-Setup-v1.5.0.exe")] // ไม่มีรหัสตรวจไฟล์
    [InlineData(null, "", "Other.exe")]
    public async Task SetupWeCannotTrust_IsNotInstallable(string? url, string? digest, string file)
    {
        var r = Updates.Parse(Json(url: url, digest: digest, file: file))!;
        Assert.False(r.CanInstall);
        await Assert.ThrowsAsync<InvalidDataException>(() => Updates.DownloadAsync(Updates.NewClient(new Fake(Setup)), r, _dir, null, default));
    }

    [Fact]
    public async Task Download_SavesTheVerifiedFile_AndReportsProgress()
    {
        double last = 0;
        var path = await Updates.DownloadAsync(Updates.NewClient(new Fake(Setup)), Updates.Parse(Json())!, _dir, p => last = p, default);
        Assert.Equal(Setup, File.ReadAllBytes(path));
        Assert.Equal(100, last);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_ChangedCutOrTooLong_LeavesNothingBehind()
    {
        var r = Updates.Parse(Json())!;
        var changed = (byte[])Setup.Clone(); changed[100] ^= 1;
        foreach (var body in new[] { changed, Setup[..^1], [.. Setup, 1] })
            await Assert.ThrowsAsync<InvalidDataException>(() => Updates.DownloadAsync(Updates.NewClient(new Fake(body)), r, _dir, null, default));
        await Assert.ThrowsAsync<HttpRequestException>(() => Updates.DownloadAsync(Updates.NewClient(new Fake([], HttpStatusCode.NotFound)), r, _dir, null, default));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void InstallDir_FindsBothCopies_ButNotHandCopiedFolders()
    {
        var second = Directory.CreateDirectory(Path.Combine(_dir, "app", "ID2")).FullName;
        var app = Path.GetDirectoryName(second)!;
        Assert.Null(Updates.InstallDir(app));
        Assert.Null(Updates.InstallDir(second));
        File.WriteAllText(Path.Combine(app, "unins000.exe"), "");
        Assert.Equal(app, Updates.InstallDir(app + Path.DirectorySeparatorChar));
        Assert.Equal(app, Updates.InstallDir(second));
        Assert.Null(Updates.InstallDir(Directory.CreateDirectory(Path.Combine(app, "other")).FullName));
    }

    [Fact]
    public void SetupArgs_ReopenOnlyWhatWasOpen()
    {
        Assert.Contains("/OPENAFTER=main+second", Updates.SetupArgs(@"C:\My Apps\NC", true, true));
        Assert.Contains("/OPENAFTER=second", Updates.SetupArgs(@"C:\My Apps\NC", false, true));
        Assert.Contains(@"/DIR=C:\My Apps\NC", Updates.SetupArgs(@"C:\My Apps\NC", true, false));
    }
}
