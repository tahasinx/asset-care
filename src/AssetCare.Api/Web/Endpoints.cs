using System.Security.Claims;
using AssetCare.Api.Data;
using AssetCare.Api.Services;
using AssetCare.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AssetCare.Api.Web;

public sealed record LoginInput(string Email, string Password);
public sealed record Me(Guid Id, string Name, string Email, Role Role, CompanySettings? Company, bool Trial);
public sealed record Status(bool Demo, IReadOnlyList<string> Currencies);
public sealed record PlanInput(PlanName Plan);
public sealed record RetireInput(bool Retired);

// What the public API gives out. Its own types, so that a change to a page never breaks somebody's integration.
public sealed record ApiAsset(string Code, string Name, string Category, string Location, string State, string MeterUnit, decimal MeterValue, int OpenWork);
public sealed record ApiWork(int Number, string Title, string Kind, string Priority, string Status, string Asset, DateOnly? DueOn, DateTimeOffset CreatedAt, DateTimeOffset? DoneAt);
public sealed record ApiMeter(decimal Value, DateTimeOffset? At);
public sealed record ApiFault(string Text, bool StopsMachine);

public static class Endpoints
{
    public static void MapAssetCare(this WebApplication app)
    {
        var open = app.MapGroup("/api");
        open.MapGet("/status", (DemoMode demo) => new Status(demo.On, Companies.Currencies));
        open.MapPost("/signup", async (SignUpInput input, Companies s, Runner run, HttpContext http) => { var user = await s.SignUp(input); await SignedIn.In(http, user); return await Self(run, user); }).RequireRateLimiting("strict");
        open.MapPost("/auth/login", async (LoginInput input, Runner run, HttpContext http) =>
        {
            var email = (input.Email ?? "").Trim().ToLowerInvariant();
            var user = await run.Platform(async (db, _) => await db.First(db.Query<User>().Where(u => u.Email == email && u.Active)));
            if (!Passwords.Verify(user, input.Password ?? "")) throw new RuleException("login.wrong");
            var self = await Self(run, user!);
            await SignedIn.In(http, user!);
            return self;
        }).RequireRateLimiting("strict");
        open.MapPost("/auth/logout", async (HttpContext http) => { await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return Results.NoContent(); });
        // Asked on every page load, so "nobody" is an answer here and not an error.
        open.MapGet("/auth/me", async (ClaimsPrincipal who, Runner run) => Guid.TryParse(who.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && await run.Platform(async (db, _) => await db.First(db.Query<User>().Where(u => u.Id == id))) is { } user ? await Self(run, user) : null);
        open.MapGet("/invites/{secret}", (string secret, Companies s) => s.InviteFor(secret)).RequireRateLimiting("open");
        open.MapPost("/invites/{secret}", async (string secret, AcceptInvite input, Companies s, Runner run, HttpContext http) => { var user = await s.Accept(secret, input); await SignedIn.In(http, user); return await Self(run, user); }).RequireRateLimiting("strict");
        open.MapGet("/label/{token}", (string token, PublicReports s) => s.Find(token)).RequireRateLimiting("open");
        open.MapPost("/label/{token}", (string token, PublicFault input, PublicReports s) => s.Report(token, input)).RequireRateLimiting("strict");

        var everyone = app.MapGroup("/api").RequireAuthorization(Can.Report);
        everyone.MapGet("/assets", (ClaimsPrincipal who, Runner run, bool retired = false) => run.For(who, c => Assets.List(c, retired)));
        everyone.MapGet("/faults", (ClaimsPrincipal who, Runner run) => run.For(who, Faults.List));
        everyone.MapGet("/files/{id:guid}", async (Guid id, ClaimsPrincipal who, Runner run) => { var (file, bytes) = await run.For(who, c => Files.Read(c, id)); return Results.File(bytes, file.Type, file.Type == "application/pdf" ? file.Name : null); });
        everyone.MapPost("/auth/password", async (PasswordInput input, ClaimsPrincipal who, Companies s, Runner run, HttpContext http) => { await SignedIn.In(http, await run.For(who, c => s.ChangePassword(c, input))); return Results.NoContent(); }).RequireRateLimiting("strict");
        everyone.MapPost("/actions", async (ActionInput[] input, ClaimsPrincipal who, Runner run) =>
        {
            if (input.Length > 200) throw new RuleException("action.many", 200);
            var outcomes = new List<ActionOutcome>();
            // Oldest first, each on its own: one that breaks a rule is handed back, the others still count.
            foreach (var action in input.OrderByDescending(a => a.AgeSeconds))
            {
                if (who.IsInRole(nameof(Role.Reporter)) && action.Kind != "fault") { outcomes.Add(new(action.Id, "refused", "forbidden", [], action.WorkId)); continue; }
                try { outcomes.Add(await run.For(who, c => Work.Act(c, action))); }
                catch (RuleException e) { outcomes.Add(new(action.Id, "refused", e.Code, [.. e.Values.Select(Say)], action.WorkId)); }
                catch (NotFoundException e) { outcomes.Add(new(action.Id, "refused", $"notFound.{e.What}", [], action.WorkId)); }
            }
            return outcomes;
        });

        var work = app.MapGroup("/api").RequireAuthorization(Can.Work);
        work.MapGet("/overview", (ClaimsPrincipal who, Runner run) => run.For(who, Reports.Overview));
        work.MapGet("/assets/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.Get(c, id)));
        work.MapGet("/locations", (ClaimsPrincipal who, Runner run) => run.For(who, Assets.Locations));
        work.MapGet("/people", (ClaimsPrincipal who, Runner run) => run.For(who, Companies.People));
        work.MapGet("/work", (ClaimsPrincipal who, Runner run, string show = "open", Guid? assignee = null) => run.For(who, c => Work.List(c, show, assignee)));
        work.MapGet("/work/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Work.Get(c, id)));
        work.MapPost("/work", (WorkInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Work.Create(c, input)));
        work.MapGet("/phone", (ClaimsPrincipal who, Runner run) => run.For(who, Work.Pack));
        work.MapGet("/parts", (ClaimsPrincipal who, Runner run) => run.For(who, Parts.List));
        work.MapGet("/parts/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Parts.Get(c, id)));
        work.MapGet("/schedules", (ClaimsPrincipal who, Runner run) => run.For(who, Schedules.List));

        var manage = app.MapGroup("/api").RequireAuthorization(Can.Manage);
        manage.MapPost("/assets", (AssetInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.Save(c, null, input)));
        manage.MapPut("/assets/{id:guid}", (Guid id, AssetInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.Save(c, id, input)));
        manage.MapPost("/assets/{id:guid}/retire", (Guid id, RetireInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.Retire(c, id, input.Retired)));
        manage.MapPost("/assets/{id:guid}/label", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.NewLabel(c, id)));
        manage.MapPost("/assets/{id:guid}/files", (Guid id, FileInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.AddFile(c, id, input)));
        manage.MapDelete("/files/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Files.Delete(c, id)));
        manage.MapGet("/labels", (ClaimsPrincipal who, Runner run) => run.For(who, Assets.Labels));
        manage.MapPost("/locations", (LocationInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.SaveLocation(c, null, input)));
        manage.MapPut("/locations/{id:guid}", (Guid id, LocationInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.SaveLocation(c, id, input)));
        manage.MapDelete("/locations/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Assets.RemoveLocation(c, id)));
        manage.MapPut("/work/{id:guid}", (Guid id, WorkChange input, ClaimsPrincipal who, Runner run) => run.For(who, c => Work.Change(c, id, input)));
        manage.MapPost("/faults/{id:guid}/accept", (Guid id, AcceptInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Faults.Accept(c, id, input)));
        manage.MapPost("/faults/{id:guid}/decline", (Guid id, DeclineInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Faults.Decline(c, id, input)));
        manage.MapPost("/schedules", (ScheduleInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Schedules.Save(c, null, input)));
        manage.MapPut("/schedules/{id:guid}", (Guid id, ScheduleInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Schedules.Save(c, id, input)));
        manage.MapPost("/parts", (PartInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Parts.Save(c, null, input)));
        manage.MapPut("/parts/{id:guid}", (Guid id, PartInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Parts.Save(c, id, input)));
        manage.MapPost("/parts/{id:guid}/stock", (Guid id, StockInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Parts.Stock(c, id, input)));
        manage.MapGet("/reports", (DateOnly from, DateOnly to, ClaimsPrincipal who, Runner run) => run.For(who, c => Reports.Get(c, from, to)));
        manage.MapGet("/activity", (string? area, Guid? before, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.Activity(c, area, before)));

        var own = app.MapGroup("/api").RequireAuthorization(Can.Own);
        own.MapGet("/users", (ClaimsPrincipal who, Companies s, Runner run) => run.For(who, s.Users));
        own.MapPut("/users/{id:guid}", (Guid id, UserChange input, ClaimsPrincipal who, Companies s, Runner run) => run.For(who, c => s.ChangeUser(c, id, input)));
        own.MapGet("/invites", (ClaimsPrincipal who, Runner run) => run.For(who, Companies.Invites));
        own.MapPost("/invites", (InviteInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.Invite(c, input)));
        own.MapDelete("/invites/{id:guid}", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.Uninvite(c, id)));
        own.MapPut("/company", (CompanySettings input, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.SaveSettings(c, input)));
        own.MapGet("/plan", (ClaimsPrincipal who, Runner run) => run.For(who, Companies.Plan));
        own.MapPost("/plan", (PlanInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.AskFor(c, input.Plan)));
        own.MapGet("/keys", (ClaimsPrincipal who, Runner run) => run.For(who, Companies.Keys));
        own.MapPost("/keys", (KeyInput input, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.AddKey(c, input)));
        own.MapPost("/keys/{id:guid}/revoke", (Guid id, ClaimsPrincipal who, Runner run) => run.For(who, c => Companies.RevokeKey(c, id)));

        var platform = app.MapGroup("/api/platform").RequireAuthorization(Can.Platform);
        platform.MapGet("/companies", (Companies s) => s.All());
        platform.MapPut("/companies/{id:guid}", (Guid id, CompanyChange input, ClaimsPrincipal who, Companies s) => s.Change(who.Identity!.Name!, id, input));

        MapPublicApi(app.MapGroup("/api/v1").RequireAuthorization(Can.Key).RequireRateLimiting("key"));
    }

    private static void MapPublicApi(RouteGroupBuilder v1)
    {
        v1.MapGet("/assets", (ClaimsPrincipal who, Runner run) => run.For(who, async c => (await Assets.List(c, false)).Select(a => new ApiAsset(a.Code, a.Name, a.Category, a.Location, Say(a.State), a.MeterUnit, a.MeterValue, a.OpenWork)).ToList()));
        v1.MapGet("/work", (ClaimsPrincipal who, Runner run, string show = "open") => run.For(who, async c => (await Work.List(c, show, null)).Select(w => new ApiWork(w.Number, w.Title, Say(w.Kind), Say(w.Priority), Say(w.Status), w.AssetCode, w.DueOn, w.CreatedAt, w.DoneAt)).ToList()));
        v1.MapPost("/assets/{code}/meter", (string code, ApiMeter input, ClaimsPrincipal who, Runner run) => run.For(who, async c =>
        {
            if (input.At > c.Now.AddMinutes(5)) throw new RuleException("meter.future");
            await Assets.Read(c, await ByCode(c, code), input.Value, (input.At ?? c.Now).ToUniversalTime());
            return true;
        }));
        v1.MapPost("/assets/{code}/faults", (string code, ApiFault input, ClaimsPrincipal who, Runner run) => run.For(who, async c => (await Faults.Report(c, await ByCode(c, code), input.Text, c.By, "", input.StopsMachine, null, c.Now)).Id));
    }

    private static async Task<Asset> ByCode(Ctx c, string code) { var wanted = code.Trim().ToUpperInvariant(); return await c.Db.First(c.Db.Query<Asset>().Where(a => a.Code == wanted)) ?? throw new NotFoundException("asset"); }

    private static async Task<Me> Self(Runner run, User user) => user.CompanyId is not { } company ? new(user.Id, user.Name, user.Email, user.Role, null, false)
        : await run.For(company, user.Name, user.Id, user.Role, c => Task.FromResult(new Me(user.Id, user.Name, user.Email, user.Role, new(c.Company.Name, c.Company.Currency, c.Company.TimeZone), c.Company.TrialEndsOn >= c.Today)));

    internal static string Say(object value) => value is Enum e ? System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(e.ToString()) : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
}
