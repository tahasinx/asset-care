using System.Text.Json.Nodes;
using Xunit;

namespace AssetCare.Api.Tests;

public class WorkTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private static async Task<JsonNode> Asset(HttpClient web, string code) => (await web.Get("/api/assets")).With("code", code);

    [Fact]
    public async Task A_scanned_label_becomes_a_repair_and_the_machine_runs_again()
    {
        await using var app = await Factory.Open();
        using var passer = app.Visitor();
        using var manager = await app.As("manager");
        using var tech = await app.As("technician");
        Assert.Equal("CHL-01", (await passer.Get("/api/label/demo-chl-01")).Text("code"));
        Assert.Equal(404, await passer.Status("/api/label/guess"));
        Assert.Equal(200, (await passer.Post("/api/label/demo-chl-01", new { text = "It stopped", name = "Rina", stopsMachine = true, photo = new { name = "x.png", data = Png } })).Status);
        // A stranger's word alone does not mark a machine as down.
        Assert.Equal("running", (await Asset(manager, "CHL-01")).Text("state"));

        app.Clock.Now = app.Clock.Now.AddMinutes(30);
        var fault = (await manager.Get("/api/faults")).With("text", "It stopped");
        Assert.Equal(200, await manager.Status($"/api/files/{fault["photos"]![0]!.Text("id")}"));
        var me = (await tech.Get("/api/auth/me")).Text("id");
        var id = (await manager.Post($"/api/faults/{fault.Text("id")}/accept", new { title = "Chiller stopped", priority = "urgent", assigneeId = me })).Body!.GetValue<string>();
        Assert.Equal("fault.answered", (await manager.Post($"/api/faults/{fault.Text("id")}/decline", new { answer = "x" })).Body.Code());
        Assert.Equal("down", (await Asset(manager, "CHL-01")).Text("state"));

        Assert.Equal("work.step", await tech.Act(new { kind = "finish", workId = id, text = "Done" }));
        Assert.Equal("saved", await tech.Act(new { kind = "start", workId = id }));
        app.Clock.Now = app.Clock.Now.AddMinutes(90);
        Assert.Equal("saved", await tech.Act(new { kind = "time", workId = id, minutes = 90 }));
        Assert.Equal("work.resolution", await tech.Act(new { kind = "finish", workId = id, flag = true }));
        Assert.Equal("saved", await tech.Act(new { kind = "finish", workId = id, text = "New fuse", cause = "Electrical", flag = true }));

        var detail = await manager.Get($"/api/assets/{(await Asset(manager, "CHL-01")).Text("id")}");
        Assert.Equal("running", detail["asset"]!.Text("state"));
        // The machine stood still from the report to the end of the repair: two hours.
        var outage = detail["outages"]![0]!;
        Assert.Equal(120.0, (outage["to"]!.GetValue<DateTimeOffset>() - outage["from"]!.GetValue<DateTimeOffset>()).TotalMinutes);
        // 90 minutes at 220 an hour, and technicians do not see what things cost.
        Assert.Equal(33_000, (await manager.Get($"/api/work/{id}"))["work"]!.Int("cost"));
        Assert.Null((await tech.Get($"/api/work/{id}"))["work"]!["cost"]);
        Assert.Null((await tech.Get($"/api/assets/{detail["asset"]!.Text("id")}"))["worth"]);
        Assert.Null((await tech.Get("/api/parts"))[0]!["averageCost"]);
    }

    [Fact]
    public async Task What_a_phone_did_offline_arrives_late_once_and_in_order()
    {
        await using var app = await Factory.Open();
        using var tech = await app.As("technician");
        var work = (await tech.Get("/api/work")).With("assetCode", "CNV-01").Text("id");
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        object[] batch =
        [
            new { id = ids[2], kind = "finish", ageSeconds = 600, workId = work, text = "Bearing changed", flag = true },
            new { id = ids[0], kind = "start", ageSeconds = 7200, workId = work },
            new { id = ids[1], kind = "note", ageSeconds = 3600, workId = work, text = "Old one was dry" },
            new { id = ids[3], kind = "note", ageSeconds = 60, workId = work, text = "Too late" },
        ];
        var (_, first) = await tech.Post("/api/actions", batch);
        Assert.Equal(["saved", "saved", "saved", "refused"], first!.AsArray().Select(o => o!.Text("status")));
        Assert.Equal("work.closed", first[3]!.Text("error"));
        var (_, again) = await tech.Post("/api/actions", batch);
        Assert.Equal(["duplicate", "duplicate", "duplicate", "refused"], again!.AsArray().Select(o => o!.Text("status")));
        var detail = await tech.Get($"/api/work/{work}");
        Assert.Equal(1, detail["entries"]!.AsArray().Count(e => e!.Text("kind") == "note"));
        Assert.Equal(110.0, (detail["work"]!["doneAt"]!.GetValue<DateTimeOffset>() - detail["startedAt"]!.GetValue<DateTimeOffset>()).TotalMinutes);
        Assert.Equal("action.tooOld", await tech.Act(new { kind = "note", workId = work, text = "x", ageSeconds = 9_000_000 }));
    }

    [Fact]
    public async Task Parts_leave_the_shelf_for_a_job_and_come_back_from_it()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        using var tech = await app.As("technician");
        var part = (await manager.Post("/api/parts", new { code = "tst-1", name = "Test part", unit = "pcs", minimum = 5 })).Body!.GetValue<string>();
        Assert.Equal("part.codeTaken", (await manager.Post("/api/parts", new { code = "TST-1", name = "Again", minimum = 0 })).Body.Code());
        await manager.Post($"/api/parts/{part}/stock", new { kind = "receive", quantity = 10, unitCost = 1000 });
        await manager.Post($"/api/parts/{part}/stock", new { kind = "receive", quantity = 10, unitCost = 2000 });
        var work = (await tech.Get("/api/work")).With("assetCode", "CNV-01").Text("id");
        Assert.Equal("saved", await tech.Act(new { kind = "part", workId = work, partId = part, quantity = 16 }));
        Assert.Equal("stock.short", await tech.Act(new { kind = "part", workId = work, partId = part, quantity = 5 }));
        Assert.Equal(24_000, (await manager.Get($"/api/work/{work}"))["work"]!.Int("cost"));
        var row = (await manager.Get("/api/parts")).With("code", "TST-1");
        Assert.True(row["low"]!.GetValue<bool>());
        Assert.Equal("stock.notUsed", await tech.Act(new { kind = "partBack", workId = work, partId = part, quantity = 17 }));
        Assert.Equal("saved", await tech.Act(new { kind = "partBack", workId = work, partId = part, quantity = 4 }));
        Assert.Equal(18_000, (await manager.Get($"/api/work/{work}"))["work"]!.Int("cost"));
        await manager.Post($"/api/parts/{part}/stock", new { kind = "count", quantity = 7, unitCost = 0 });
        var moves = (await manager.Get($"/api/parts/{part}"))["moves"]!.AsArray();
        Assert.Equal([7m, 8m, 4m, 20m, 10m], moves.Select(m => m!.Number("after")));
    }

    [Fact]
    public async Task Two_people_cannot_take_the_last_part()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        using var tech = await app.As("technician");
        var part = (await manager.Post("/api/parts", new { code = "one", name = "The last one", minimum = 0 })).Body!.GetValue<string>();
        await manager.Post($"/api/parts/{part}/stock", new { kind = "receive", quantity = 3, unitCost = 100 });
        var work = (await tech.Get("/api/work")).With("assetCode", "CNV-01").Text("id");
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => (i % 2 == 0 ? tech : manager).Act(new { kind = "part", workId = work, partId = part, quantity = 1 })));
        // Whoever is refused is told the truth: none left, or too busy to say. Never a part that is not there.
        var left = (await manager.Get("/api/parts")).With("code", "ONE").Number("quantity");
        Assert.True(answers.All(a => a is "saved" or "stock.short" or "busy"));
        Assert.Equal(3 - answers.Count(a => a == "saved"), left);
        Assert.True(answers.Contains("saved"));
    }

    [Fact]
    public async Task Planned_work_appears_in_time_and_only_once()
    {
        await using var app = await Factory.Open();
        await app.Watch();
        using var manager = await app.As("manager");
        using var tech = await app.As("technician");
        var asset = await Asset(manager, "PMP-02");
        object Plan(int? every, decimal? meter = null) => new { assetId = asset.Text("id"), title = "Clean the strainer", every, unit = "month", everyMeter = meter, leadDays = 5, stopsMachine = true, active = true, checks = new object[] { new { text = "Strainer clean", kind = "tick", required = true }, new { text = "Pressure", kind = "number", required = true, unit = "bar", min = 2, max = 4 } } };
        Assert.Equal("plan.interval", (await manager.Post("/api/schedules", Plan(null))).Body.Code());
        Assert.Equal("meter.none", (await manager.Post("/api/schedules", Plan(1, 100))).Body.Code());
        Assert.Equal(200, (await manager.Post("/api/schedules", Plan(1))).Status);

        async Task<JsonNode[]> Jobs(string show = "open") => [.. (await manager.Get($"/api/work?show={show}")).AsArray().Where(w => w!.Text("title") == "Clean the strainer").Select(w => w!)];
        await app.Watch();
        Assert.Equal(0, (await Jobs()).Length);
        app.Clock.Now = app.Clock.Now.AddDays(27);
        await app.Watch();
        await app.Watch();
        var job = (await Jobs()).Single();
        Assert.Equal("2027-04-10", job.Text("dueOn"));

        var id = job.Text("id");
        await tech.Act(new { kind = "start", workId = id });
        Assert.Equal("down", (await Asset(manager, "PMP-02")).Text("state"));
        Assert.Equal("work.checksOpen", await tech.Act(new { kind = "finish", workId = id, text = "Done", flag = true }));
        Assert.Equal("check.number", await tech.Act(new { kind = "check", workId = id, check = 1, answer = "good" }));
        await tech.Act(new { kind = "check", workId = id, check = 0, answer = "yes" });
        await tech.Act(new { kind = "check", workId = id, check = 1, answer = "4.6" });
        Assert.Equal([false, true], (await tech.Get($"/api/work/{id}"))["outOfRange"]!.AsArray().Select(x => x!.GetValue<bool>()));
        Assert.Equal("saved", await tech.Act(new { kind = "finish", workId = id, text = "Cleaned", flag = true }));
        await app.Watch();
        Assert.Equal(0, (await Jobs()).Length);
        // The next round counts from the day it was done, not from the day it was due.
        app.Clock.Now = app.Clock.Now.AddDays(30);
        await app.Watch();
        Assert.Equal("2027-05-06", (await Jobs()).Single().Text("dueOn"));

        // A cancelled turn is skipped, not asked for again the next minute.
        await manager.Act(new { kind = "cancel", workId = (await Jobs()).Single().Text("id"), text = "Pump is off this month" });
        await app.Watch();
        await app.Watch();
        Assert.Equal(0, (await Jobs()).Length);
    }

    [Fact]
    public async Task Running_hours_make_work_due()
    {
        await using var app = await Factory.Open();
        await app.Watch();
        using var manager = await app.As("manager");
        var pump = await Asset(manager, "PMP-01");
        await manager.Post("/api/schedules", new { assetId = pump.Text("id"), title = "Change the seal", everyMeter = 100, unit = "month", leadDays = 0, stopsMachine = false, active = true });
        await app.Watch();
        Assert.Equal(false, (await manager.Get("/api/work")).Has("title", "Change the seal"));
        app.Clock.Now = app.Clock.Now.AddDays(6);
        Assert.Equal("meter.tooFast", await manager.Act(new { kind = "meter", assetId = pump.Text("id"), value = pump.Number("meterValue") + 1000 }));
        Assert.Equal("saved", await manager.Act(new { kind = "meter", assetId = pump.Text("id"), value = pump.Number("meterValue") + 101 }));
        await app.Watch();
        Assert.True((await manager.Get("/api/work")).Has("title", "Change the seal"));
    }

    [Fact]
    public async Task A_reporter_sees_their_own_reports_and_nothing_more()
    {
        await using var app = await Factory.Open();
        using var reporter = await app.As("reporter");
        using var manager = await app.As("manager");
        var asset = await Asset(reporter, "PAL-01");
        Assert.Equal("saved", await reporter.Act(new { kind = "fault", assetId = asset.Text("id"), text = "Gripper is slow", flag = true, file = new { name = "x.png", data = Png } }));
        // Somebody the company knows may say so, and the clock starts at once.
        Assert.Equal("down", (await Asset(manager, "PAL-01")).Text("state"));
        var faults = (await reporter.Get("/api/faults")).AsArray();
        Assert.True(faults.All(f => f!.Text("reporter") == "Sabbir Ahmed"));
        var mine = faults.First(f => f!.Text("text") == "Gripper is slow")!;
        Assert.Equal(200, await reporter.Status($"/api/files/{mine["photos"]![0]!.Text("id")}"));
        foreach (var url in new[] { "/api/work", "/api/parts", "/api/overview", $"/api/assets/{asset.Text("id")}" }) Assert.Equal(403, await reporter.Status(url));
        Assert.Equal("forbidden", await reporter.Act(new { kind = "meter", assetId = asset.Text("id"), value = 1 }));
        // Turned down: the machine never stood still.
        await manager.Post($"/api/faults/{mine.Text("id")}/decline", new { answer = "Speed was reduced on purpose" });
        Assert.Equal("running", (await Asset(manager, "PAL-01")).Text("state"));
        Assert.Equal("Speed was reduced on purpose", (await reporter.Get("/api/faults")).With("text", "Gripper is slow").Text("answer"));
    }

    [Fact]
    public async Task Files_are_checked_by_content_and_stay_inside_the_plan()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        using var tech = await app.As("technician");
        var asset = (await Asset(manager, "PMP-02")).Text("id");
        object File(byte[] bytes, string name) => new { name, data = Convert.ToBase64String(bytes) };
        Assert.Equal("file.type", (await manager.Post($"/api/assets/{asset}/files", File("<script>alert(1)</script>"u8.ToArray(), "manual.pdf"))).Body.Code());
        Assert.Equal("file.size", (await manager.Post($"/api/assets/{asset}/files", File([.. "%PDF-"u8, .. new byte[5 * 1024 * 1024]], "manual.pdf"))).Body.Code());
        var id = (await manager.Post($"/api/assets/{asset}/files", File([.. "%PDF-1.7"u8, .. new byte[100]], "../../manual.pdf"))).Body!;
        Assert.Equal("manual.pdf", id.Text("name"));
        var reply = await tech.GetAsync($"/api/files/{id.Text("id")}");
        Assert.Equal("application/pdf", reply.Content.Headers.ContentType!.MediaType);
        Assert.Equal(403, (await tech.Delete($"/api/files/{id.Text("id")}")).Status);
        Assert.Equal(200, (await manager.Delete($"/api/files/{id.Text("id")}")).Status);
        Assert.Equal(404, await tech.Status($"/api/files/{id.Text("id")}"));
    }

    [Fact]
    public async Task Retiring_a_machine_keeps_its_history_and_ends_its_work()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        var asset = await Asset(manager, "CMP-02");
        await manager.Post($"/api/assets/{asset.Text("id")}/retire", new { retired = true });
        Assert.Equal(false, (await manager.Get("/api/assets")).Has("code", "CMP-02"));
        Assert.True((await manager.Get("/api/assets?retired=true")).Has("code", "CMP-02"));
        Assert.Equal(false, (await manager.Get("/api/work")).Has("assetCode", "CMP-02"));
        var detail = await manager.Get($"/api/assets/{asset.Text("id")}");
        Assert.True(detail["work"]!.AsArray().Count > 5 && detail["outages"]!.AsArray().All(o => o!["to"] is not null));
        using var web = app.Visitor();
        Assert.Equal(404, await web.Status("/api/label/demo-cmp-02"));
        Assert.Equal("asset.retired", (await manager.Post("/api/work", new { assetId = asset.Text("id"), title = "x", kind = "repair", priority = "low", stopsMachine = false })).Body.Code());
        // A new label makes the old one worthless.
        var other = await Asset(manager, "FIL-01");
        await manager.Post($"/api/assets/{other.Text("id")}/label");
        Assert.Equal(404, await web.Status("/api/label/demo-fil-01"));
    }

    [Fact]
    public async Task Locations_form_a_tree()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        var places = await manager.Get("/api/locations");
        var (plant, hall) = (places.With("path", "Main plant").Text("id"), places.With("path", "Main plant / Filling hall").Text("id"));
        Assert.Equal("location.loop", (await manager.Put($"/api/locations/{plant}", new { name = "Main plant", parentId = hall })).Body.Code());
        Assert.Equal("location.used", (await manager.Delete($"/api/locations/{hall}")).Body.Code());
        var empty = (await manager.Post("/api/locations", new { name = "Attic", parentId = hall })).Body!.With("path", "Main plant / Filling hall / Attic").Text("id");
        Assert.Equal(200, (await manager.Delete($"/api/locations/{empty}")).Status);
    }

    [Fact]
    public async Task Reports_add_up()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        var report = await manager.Get("/api/reports?from=2026-04-01&to=2027-03-10");
        var assets = report["assets"]!.AsArray();
        Assert.Equal(report.Int("failures"), assets.Sum(a => a!["figures"]!.Int("failures")));
        Assert.Equal(report["labour"]!.GetValue<long>() + report["parts"]!.GetValue<long>() + report["other"]!.GetValue<long>(), assets.Sum(a => a!["cost"]!.GetValue<long>()));
        Assert.Equal(12, report["months"]!.AsArray().Count);
        var availability = report["availability"]!.GetValue<double>();
        Assert.True(availability is > 0.9 and < 1);
        Assert.Equal("report.period", (await manager.Post("/api/schedules", new { })).Status == 200 ? "" : (await Reply(manager, "/api/reports?from=2027-03-10&to=2027-01-01")).Code());
        var overview = await manager.Get("/api/overview");
        Assert.Equal(2, overview.Int("down"));
        Assert.Equal(3, overview.Int("newFaults"));
        Assert.True(overview.Int("lowParts") >= 3);

        static async Task<JsonNode?> Reply(HttpClient web, string url) => JsonNode.Parse(await (await web.GetAsync(url)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Changes_are_noted_with_who_made_them()
    {
        await using var app = await Factory.Open();
        using var manager = await app.As("manager");
        for (var i = 0; i < 55; i++) { app.Clock.Now = app.Clock.Now.AddSeconds(1); await manager.Post("/api/locations", new { name = $"Shelf {i}" }); }
        var page = await manager.Get("/api/activity?area=location");
        Assert.Equal(50, page["rows"]!.AsArray().Count);
        Assert.Equal("Shelf 54", page["rows"]![0]!.Text("subject"));
        Assert.Equal("Kamal Hossain", page["rows"]![0]!.Text("by"));
        Assert.Equal(5, (await manager.Get($"/api/activity?area=location&before={page.Text("older")}"))["rows"]!.AsArray().Count);
        Assert.Equal(0, (await manager.Get("/api/activity?area=user"))["rows"]!.AsArray().Count);
    }
}
