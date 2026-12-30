using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AssetCare.Api.Data;
using Xunit;

namespace AssetCare.Api.Tests;

public class CompanyTests
{
    private static object SignUp(string email) => new { company = "Test Works", name = "Nora", email, password = "long enough 1", currency = "EUR", timeZone = "Europe/Tallinn" };

    [Fact]
    public async Task One_company_never_sees_or_touches_another()
    {
        await using var app = await Factory.Open();
        using var plant = await app.As("owner");
        using var bakery = await app.As("owner", "fjell");
        var asset = (await plant.Get("/api/assets"))[0]!.Text("id");
        var work = (await plant.Get("/api/work"))[0]!.Text("id");
        var part = (await plant.Get("/api/parts"))[0]!.Text("id");
        var place = (await plant.Get("/api/locations"))[0]!.Text("id");
        var user = (await plant.Get("/api/users"))[0]!.Text("id");
        var fault = (await plant.Get("/api/faults"))[0]!.Text("id");
        var schedule = (await plant.Get("/api/schedules"))[0]!.Text("id");

        Assert.Equal(2, (await bakery.Get("/api/assets")).AsArray().Count);
        Assert.Equal(1, (await bakery.Get("/api/work")).AsArray().Count);
        Assert.Equal(1, (await bakery.Get("/api/users")).AsArray().Count);
        foreach (var url in new[] { "/api/parts", "/api/faults", "/api/schedules" }) Assert.Equal(0, (await bakery.Get(url)).AsArray().Count);
        foreach (var url in new[] { $"/api/assets/{asset}", $"/api/work/{work}", $"/api/parts/{part}" }) Assert.Equal(404, await bakery.Status(url));

        // Knowing an id is not enough to change something, or to point at it.
        var own = (await bakery.Get("/api/assets"))[0]!.Text("id");
        Assert.Equal(404, (await bakery.Post($"/api/assets/{asset}/retire", new { retired = true })).Status);
        Assert.Equal(404, (await bakery.Put($"/api/users/{user}", new { name = "x", role = "owner", hourlyRate = 0, active = true })).Status);
        Assert.Equal(404, (await bakery.Post($"/api/faults/{fault}/decline", new { answer = "no" })).Status);
        Assert.Equal(404, (await bakery.Put($"/api/schedules/{schedule}", new { assetId = own, title = "x", every = 1, unit = "day", leadDays = 1, active = true, stopsMachine = false })).Status);
        Assert.Equal(404, (await bakery.Post("/api/assets", new { code = "X", name = "x", locationId = place, price = 0, criticality = "low" })).Status);
        Assert.Equal("work.assignee", (await bakery.Post("/api/work", new { assetId = own, title = "x", kind = "repair", priority = "low", assigneeId = user, stopsMachine = false })).Body.Code());
        Assert.Equal("notFound.work", await bakery.Act(new { kind = "note", workId = work, text = "hello" }));
        Assert.Equal("notFound.asset", await bakery.Act(new { kind = "meter", assetId = asset, value = 1 }));
        // The other company's code is free to use here, because it is another company.
        Assert.Equal(200, (await bakery.Post("/api/assets", new { code = "fil-01", name = "Filler", price = 0, criticality = "low" })).Status);
    }

    [Fact]
    public async Task A_company_signs_up_and_starts_with_an_open_trial()
    {
        await using var app = await Factory.Open();
        using var web = app.Visitor();
        var (status, me) = await web.Post("/api/signup", SignUp("Nora@Works.test"));
        Assert.Equal(200, status);
        Assert.Equal("nora@works.test", me!.Text("email"));
        Assert.Equal("Test Works", me!["company"]!.Text("name"));
        Assert.Equal(0, (await web.Get("/api/assets")).AsArray().Count);
        var plan = await web.Get("/api/plan");
        Assert.Equal("business", plan.Text("now"));
        Assert.Equal(14, plan.Int("trialDaysLeft"));

        Assert.Equal("user.emailTaken", (await web.Post("/api/signup", SignUp("nora@works.test"))).Body.Code());
        Assert.Equal("user.passwordShort", (await web.Post("/api/signup", new { company = "A", name = "B", email = "a@b.test", password = "short", currency = "EUR", timeZone = "UTC" })).Body.Code());
        Assert.Equal("company.zone", (await web.Post("/api/signup", new { company = "A", name = "B", email = "a@b.test", password = "long enough 1", currency = "EUR", timeZone = "Mars/Base" })).Body.Code());
    }

    [Fact]
    public async Task After_the_trial_the_plan_limits_growth_and_keeps_the_data()
    {
        await using var app = await Factory.Open();
        using var web = app.Visitor();
        await web.Post("/api/signup", SignUp("n@works.test"));
        object Machine(int i) => new { code = $"M-{i}", name = "Machine", price = 0, criticality = "low" };
        for (var i = 0; i < 12; i++) Assert.Equal(200, (await web.Post("/api/assets", Machine(i))).Status);
        app.Clock.Now = app.Clock.Now.AddDays(15);
        Assert.Equal(12, (await web.Get("/api/assets")).AsArray().Count);
        Assert.Equal("plan.assetsLimit", (await web.Post("/api/assets", Machine(12))).Body.Code());
        Assert.Equal("plan.api", (await web.Post("/api/keys", new { name = "x" })).Body.Code());

        // The company asks, the service's staff agrees.
        await web.Post("/api/plan", new { plan = "team" });
        using var staff = await app.As("service", "assetcare");
        var row = (await staff.Get("/api/platform/companies"))[0]!;
        Assert.Equal("team", row.Text("askedFor"));
        await staff.Put($"/api/platform/companies/{row.Text("id")}", new { plan = "team", trialEndsOn = (string?)null, suspended = false });
        Assert.Equal(200, (await web.Post("/api/assets", Machine(12))).Status);
        Assert.Null((await web.Get("/api/plan"))["askedFor"]);
    }

    [Fact]
    public async Task People_join_by_a_link_that_works_once()
    {
        await using var app = await Factory.Open();
        using var owner = await app.As("owner", "fjell");
        var secret = (await owner.Post("/api/invites", new { email = "Per@fjell.test", role = "technician" })).Body!.Text("secret");
        using var web = app.Visitor();
        Assert.Equal("Fjell Bakery", (await web.Get($"/api/invites/{secret}")).Text("company"));
        var (status, me) = await web.Post($"/api/invites/{secret}", new { name = "Per", password = "long enough 1" });
        Assert.Equal(200, status);
        Assert.Equal("technician", me!.Text("role"));
        Assert.Equal(404, (await web.Post($"/api/invites/{secret}", new { name = "Per", password = "long enough 1" })).Status);
        // A technician has no business with accounts, invoices or reports.
        foreach (var url in new[] { "/api/users", "/api/plan", "/api/keys", "/api/reports?from=2027-01-01&to=2027-03-01", "/api/labels", "/api/platform/companies" }) Assert.Equal(403, await web.Status(url));

        var old = (await owner.Post("/api/invites", new { email = "late@fjell.test", role = "reporter" })).Body!.Text("secret");
        app.Clock.Now = app.Clock.Now.AddDays(8);
        Assert.Equal(404, await web.Status($"/api/invites/{old}"));
    }

    [Fact]
    public async Task Open_invites_count_against_the_plan()
    {
        await using var app = await Factory.Open();
        app.Clock.Now = app.Clock.Now.AddDays(6);
        using var owner = await app.As("owner", "fjell");
        for (var i = 0; i < 2; i++) Assert.Equal(200, (await owner.Post("/api/invites", new { email = $"p{i}@fjell.test", role = "technician" })).Status);
        Assert.Equal("plan.usersLimit", (await owner.Post("/api/invites", new { email = "p3@fjell.test", role = "technician" })).Body.Code());
    }

    [Fact]
    public async Task Blocking_an_account_or_a_company_works_at_once()
    {
        await using var app = await Factory.Open();
        using var owner = await app.As("owner", "fjell");
        var secret = (await owner.Post("/api/invites", new { email = "per@fjell.test", role = "manager" })).Body!.Text("secret");
        using var per = app.Visitor();
        var id = (await per.Post($"/api/invites/{secret}", new { name = "Per", password = "long enough 1" })).Body!.Text("id");
        Assert.Equal(200, await per.Status("/api/assets"));
        await owner.Put($"/api/users/{id}", new { name = "Per", role = "manager", hourlyRate = 0, active = false });
        Assert.Equal(401, await per.Status("/api/assets"));

        using var staff = await app.As("service", "assetcare");
        var row = (await staff.Get("/api/platform/companies")).With("name", "Fjell Bakery");
        await staff.Put($"/api/platform/companies/{row.Text("id")}", new { plan = "team", trialEndsOn = (string?)null, suspended = true });
        Assert.Equal(401, await owner.Status("/api/assets"));
        using var web = app.Visitor();
        Assert.Equal("company.suspended", (await web.Post("/api/auth/login", new { email = "owner@fjell.demo", password = DemoData.Password })).Body.Code());
        Assert.Equal("company.suspended", (await web.Post("/api/label/demo-fjell-ovn-01", new { text = "Smoke", name = "X", stopsMachine = false })).Body.Code());
        // The service's own staff runs the service. It has no way into a company's data.
        foreach (var url in new[] { "/api/assets", "/api/work", "/api/users", "/api/files/" + Guid.NewGuid() }) Assert.Equal(403, await staff.Status(url));
    }

    [Fact]
    public async Task There_is_always_an_owner_and_demo_accounts_stay()
    {
        await using var app = await Factory.Open();
        using var web = app.Visitor();
        var me = (await web.Post("/api/signup", SignUp("n@works.test"))).Body!.Text("id");
        Assert.Equal("user.lastOwner", (await web.Put($"/api/users/{me}", new { name = "Nora", role = "manager", hourlyRate = 0, active = true })).Body.Code());
        Assert.Equal("user.currentPassword", (await web.Post("/api/auth/password", new { current = "wrong", next = "another long 1" })).Body.Code());
        using var second = await app.As("n@works.test", password: "long enough 1");
        Assert.Equal(204, (await web.Post("/api/auth/password", new { current = "long enough 1", next = "another long 1" })).Status);
        Assert.Equal(200, await web.Status("/api/assets"));
        // Every other session of the account ends with the old password.
        Assert.Equal(401, await second.Status("/api/assets"));
        using var demo = await app.As("owner");
        Assert.Equal("user.demo", (await demo.Post("/api/auth/password", new { current = DemoData.Password, next = "another long 1" })).Body.Code());
    }

    [Fact]
    public async Task A_key_opens_the_public_api_of_one_company_and_nothing_else()
    {
        await using var app = await Factory.Open();
        using var owner = await app.As("owner");
        var made = (await owner.Post("/api/keys", new { name = "Sensors" })).Body!;
        using var sensor = app.Visitor();
        sensor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", made.Text("secret"));
        var fil = (await sensor.Get("/api/v1/assets")).With("code", "FIL-01");
        Assert.Equal("running", fil.Text("state"));
        var value = fil.Number("meterValue") + 1;
        Assert.Equal(200, (await sensor.Post("/api/v1/assets/fil-01/meter", new { value })).Status);
        Assert.Equal(value, (await owner.Get("/api/assets")).With("code", "FIL-01").Number("meterValue"));
        Assert.Equal("meter.backwards", (await sensor.Post("/api/v1/assets/FIL-01/meter", new { value = 1 })).Body.Code());
        Assert.Equal(404, (await sensor.Post("/api/v1/assets/OVN-01/faults", new { text = "x", stopsMachine = false })).Status);
        Assert.Equal(200, (await sensor.Post("/api/v1/assets/FIL-01/faults", new { text = "Vibration high", stopsMachine = false })).Status);
        Assert.True((await owner.Get("/api/faults")).Has("text", "Vibration high"));
        Assert.True((await sensor.Get("/api/v1/work")).AsArray().Count > 0);
        foreach (var url in new[] { "/api/assets", "/api/users", "/api/reports?from=2027-01-01&to=2027-02-01" }) Assert.Equal(401, await sensor.Status(url));
        // And signing in does not open the key's door.
        Assert.Equal(401, await owner.Status("/api/v1/assets"));
        await owner.Post($"/api/keys/{made["key"]!.Text("id")}/revoke");
        Assert.Equal(401, await sensor.Status("/api/v1/assets"));
    }

    [Fact]
    public async Task Requests_from_other_websites_and_endless_guessing_are_refused()
    {
        await using var app = await Factory.Open("--Limits:Strict=5");
        using var web = app.Visitor();
        using var form = new FormUrlEncodedContent([new("a", "b")]);
        Assert.Equal(415, (int)(await web.PostAsync("/api/auth/logout", form)).StatusCode);
        for (var i = 0; i < 5; i++) Assert.Equal("login.wrong", (await web.Post("/api/auth/login", new { email = "owner@rupsha.demo", password = "guess" })).Body.Code());
        Assert.Equal(429, (await web.Post("/api/auth/login", new { email = "owner@rupsha.demo", password = DemoData.Password })).Status);
    }
}
