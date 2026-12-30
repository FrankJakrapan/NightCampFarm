using System.Net;
using System.Text.Json;
using NightCamp.Core;

namespace NightCamp.Tests;

public sealed class CloudUsageTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 30, 5, 30, 0, TimeSpan.Zero);
    static readonly CloudAccount Acc = new(new string('a', 32), "test-token-not-a-real-one");

    sealed class Fake(Func<string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            Assert.Equal("https://api.cloudflare.com/client/v4/graphql", q.RequestUri!.ToString());
            Assert.Equal(Acc.Token, q.Headers.Authorization!.Parameter);
            var body = await q.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain(Acc.Token, body);
            var query = JsonDocument.Parse(body).RootElement.GetProperty("query").GetString()!;
            Assert.DoesNotContain("mutation", query);
            lock (Asked) Asked.Add(query);
            var (code, text) = answer(query);
            return new(code) { Content = new StringContent(text) };
        }
    }

    static string Rows(string field, params double[] v) => "{\"data\":{\"viewer\":{\"accounts\":[{\"use\":[" + string.Join(',', v.Select(x => $"{{\"sum\":{{\"{field}\":{x.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}}")) + "]}]}},\"errors\":null}";

    [Fact]
    public async Task Read_SumsToday_AndShowsWhatIsLeft_UnknownFieldStaysUnknown()
    {
        System.Globalization.CultureInfo.CurrentCulture = new("th-TH"); // ปี พ.ศ. ต้องไม่หลุดไปในคำถาม
        var f = new Fake(q => (HttpStatusCode.OK, q.Contains("workersInvocations") ? Rows("requests", 30_000, 5_000)
            : q.Contains("durableObjectsInvocations") ? Rows("requests", 120_000)
            : q.Contains("rowsWritten") ? Rows("rowsWritten")
            : q.Contains("rowsRead") ? Rows("rowsRead", 10) : "{\"data\":null,\"errors\":[{\"message\":\"unknown field\"}]}"));
        var r = await CloudUsage.ReadAsync(Acc, Now, default, f);
        Assert.Null(r.Error);
        Assert.Equal(5, r.Uses.Count);
        Assert.Equal((35_000d, 65_000d), (r.Uses[0].Used!.Value, r.Uses[0].Left!.Value));
        Assert.Equal((0d, 1d), (r.Uses[1].Left!.Value, r.Uses[1].Share)); // เกินลิมิต: เหลือ 0 ไม่ติดลบ
        Assert.Null(r.Uses[2].Used); Assert.Null(r.Uses[2].Left);          // อ่านไม่ได้ ไม่ใช่ 0
        Assert.Equal(0d, r.Uses[4].Used);                                   // ไม่มีแถว = ยังไม่ได้ใช้
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero), r.ResetsUtc);
        Assert.Contains(f.Asked, q => q.Contains("datetime_geq: \"2026-12-30T00:00:00Z\", datetime_leq: \"2026-12-30T05:30:00Z\""));
        Assert.Contains(f.Asked, q => q.Contains("date_geq: \"2026-12-30\""));
    }

    [Fact]
    public async Task Read_ExplainsBadTokenWrongAccountAndOutage()
    {
        async Task<string?> Err(HttpStatusCode c, string t) => (await CloudUsage.ReadAsync(Acc, Now, default, new Fake(_ => (c, t)))).Error;
        Assert.Contains("ไม่รับ token", await Err(HttpStatusCode.Forbidden, ""));
        Assert.Contains("ถี่เกินไป", await Err(HttpStatusCode.TooManyRequests, ""));
        Assert.Contains("(502)", await Err(HttpStatusCode.BadGateway, ""));
        Assert.Contains("สิทธิ์", await Err(HttpStatusCode.OK, "{\"data\":{\"viewer\":{\"accounts\":[]}}}"));
        Assert.Contains("Account ID", (await CloudUsage.ReadAsync(new("สั้น", "x"), Now, default)).Error);
    }

    [Fact]
    public void Account_SavedWithoutPlainToken_AndCanBeForgotten()
    {
        var path = Path.Combine(Path.GetTempPath(), "ncm-cf-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            Assert.Null(CloudAccount.Load(path));
            Assert.True(Acc.Save(path));
            Assert.DoesNotContain(Acc.Token, File.ReadAllText(path));
            Assert.Equal(Acc, CloudAccount.Load(path));
            File.WriteAllText(path, "เสีย"); Assert.Null(CloudAccount.Load(path));
        }
        finally { CloudAccount.Forget(path); }
        Assert.False(File.Exists(path));
    }
}
