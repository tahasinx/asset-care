using System.Text.RegularExpressions;
using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record SignUpInput(string Company, string Name, string Email, string Password, string Currency, string TimeZone);
public sealed record UserView(Guid Id, string Email, string Name, Role Role, long HourlyRate, bool Active);
public sealed record UserChange(string Name, Role Role, long HourlyRate, bool Active);
public sealed record PersonView(Guid Id, string Name, Role Role);
public sealed record InviteInput(string Email, Role Role);
public sealed record InviteView(Guid Id, string Email, Role Role, DateTimeOffset EndsAt);
public sealed record InviteMade(string Secret, InviteView Invite);
public sealed record InvitePage(string Company, string Email, Role Role);
public sealed record AcceptInvite(string Name, string Password);
public sealed record PasswordInput(string Current, string Next);
public sealed record CompanySettings(string Name, string Currency, string TimeZone);
public sealed record PlanView(PlanName Plan, PlanName Now, DateOnly? TrialEndsOn, int? TrialDaysLeft, PlanName? AskedFor, int Assets, int Users, long FileBytes, IReadOnlyList<PlanLimits> Plans);
public sealed record KeyInput(string Name);
public sealed record KeyView(Guid Id, string Name, string Prefix, DateTimeOffset Since, DateTimeOffset? LastUsedAt, bool Revoked);
public sealed record KeyMade(string Secret, KeyView Key);
public sealed record ActivityView(Guid Id, DateTimeOffset At, string By, string Action, string Subject, IReadOnlyList<string> Values);
public sealed record ActivityPage(IReadOnlyList<ActivityView> Rows, Guid? Older);

public sealed record CompanyRowView(Guid Id, string Name, PlanName Plan, DateOnly? TrialEndsOn, PlanName? AskedFor, bool Suspended, DateTimeOffset Since, int Users, int Assets, long FileBytes);
public sealed record CompanyChange(PlanName Plan, DateOnly? TrialEndsOn, bool Suspended);

/// <summary>True in the demo, where the shared accounts must keep working for the next visitor.</summary>
public sealed record DemoMode(bool On);

public sealed partial class Companies(Runner run, DemoMode demo)
{
    public static readonly string[] Currencies = ["BDT", "EUR", "USD", "GBP", "SEK", "NOK", "DKK", "PLN", "INR"];
    private const int ShortestPassword = 10;

    public Task<User> SignUp(SignUpInput input) => run.Platform((db, now) =>
    {
        var name = Guard.Text(input.Company, 100, "company.name");
        CheckPlace(input.Currency, input.TimeZone);
        var company = db.Add(new Company { Name = name, Currency = input.Currency, TimeZone = input.TimeZone, Since = now, TrialEndsOn = DateOnly.FromDateTime(now.UtcDateTime).AddDays(Plans.TrialDays) });
        var user = db.Add(NewUser(company.Id, input.Email, input.Name, Role.Owner, input.Password));
        db.Add(new Activity { CompanyId = company.Id, At = now, By = user.Name, Action = "company.start", Subject = name });
        return Task.FromResult(user);
    });

    internal static User NewUser(Guid? company, string? email, string? name, Role role, string password)
    {
        var user = new User { CompanyId = company, Email = Mail(email), Name = Guard.Text(name, 80, "user.name"), Role = role };
        CheckPassword(password);
        user.PasswordHash = Passwords.Hash(user, password);
        return user;
    }

    public Task<IReadOnlyList<UserView>> Users(Ctx c) => List(c);
    private static async Task<IReadOnlyList<UserView>> List(Ctx c) => [.. (await c.Db.List(c.Db.Query<User>().OrderBy(u => u.Name))).Select(u => new UserView(u.Id, u.Email, u.Name, u.Role, u.HourlyRate, u.Active))];

    /// <summary>Who work can be given to. Names only: what somebody earns is nobody else's business.</summary>
    public static async Task<IReadOnlyList<PersonView>> People(Ctx c) => [.. (await c.Db.List(c.Db.Query<User>().Where(u => u.Active && u.Role != Role.Reporter).OrderBy(u => u.Name))).Select(u => new PersonView(u.Id, u.Name, u.Role))];

    public async Task<IReadOnlyList<UserView>> ChangeUser(Ctx c, Guid id, UserChange input)
    {
        if (demo.On && DemoData.IsShared((await c.Find<User>(id, "user")).Email)) throw new RuleException("user.demo");
        if (input.Role == Role.Platform) throw new RuleException("user.role");
        var user = await c.Find<User>(id, "user");
        var losesOwner = user is { Role: Role.Owner, Active: true } && (input.Role != Role.Owner || !input.Active);
        if (losesOwner && await c.Db.Count(c.Db.Query<User>().Where(u => u.Role == Role.Owner && u.Active)) == 1) throw new RuleException("user.lastOwner");
        if (input.Active && !user.Active) Plans.CheckRoom(c.Limits.Users, await c.Db.Count(c.Db.Query<User>().Where(u => u.Active)), "users");
        if (user.Role != input.Role || user.Active != input.Active) user.Stamp = Guid.NewGuid();
        (user.Name, user.Role, user.HourlyRate, user.Active) = (Guard.Text(input.Name, 80, "user.name"), input.Role, Guard.Money(input.HourlyRate), input.Active);
        c.Note("user.change", user.Email, user.Role, user.Active);
        return await List(c);
    }

    public static async Task<IReadOnlyList<InviteView>> Invites(Ctx c) => [.. (await c.Db.List(c.Db.Query<Invite>().Where(i => i.UsedAt == null && i.EndsAt > c.Now))).Select(i => new InviteView(i.Id, i.Email, i.Role, i.EndsAt))];

    /// <summary>Gives a link to pass on. It works once, for a week, and only its hash is kept.</summary>
    public static async Task<InviteMade> Invite(Ctx c, InviteInput input)
    {
        if (input.Role == Role.Platform) throw new RuleException("user.role");
        await CheckSeats(c);
        var secret = Secrets.New();
        var invite = c.Db.Add(new Invite { SecretHash = Secrets.Hash(secret), Email = Mail(input.Email), Role = input.Role, EndsAt = c.Now.AddDays(7) });
        c.Note("user.invite", invite.Email, invite.Role);
        return new(secret, new(invite.Id, invite.Email, invite.Role, invite.EndsAt));
    }

    public static async Task<bool> Uninvite(Ctx c, Guid id) { c.Db.Remove(await c.Find<Invite>(id, "invite")); return true; }

    /// <summary>Invites still open count as people, or a company could invite its way past the limit.</summary>
    private static async Task CheckSeats(Ctx c, int joining = 0) =>
        Plans.CheckRoom(c.Limits.Users, await c.Db.Count(c.Db.Query<User>().Where(u => u.Active)) + await c.Db.Count(c.Db.Query<Invite>().Where(i => i.UsedAt == null && i.EndsAt > c.Now)) - joining, "users");

    public async Task<InvitePage> InviteFor(string secret)
    {
        var company = await CompanyOfInvite(secret);
        return await run.For(company, "", null, null, async c => { var i = await OpenInvite(c, secret); return new InvitePage(c.Company.Name, i.Email, i.Role); });
    }

    public async Task<User> Accept(string secret, AcceptInvite input)
    {
        var company = await CompanyOfInvite(secret);
        return await run.For(company, input.Name ?? "", null, null, async c =>
        {
            var invite = await OpenInvite(c, secret);
            await CheckSeats(c, joining: 1);
            var user = c.Db.Add(NewUser(company, invite.Email, input.Name, invite.Role, input.Password));
            invite.UsedAt = c.Now;
            c.Note("user.join", user.Email, user.Role);
            return user;
        });
    }

    private Task<Guid> CompanyOfInvite(string secret) { var hash = Secrets.Hash(secret); return run.Platform(async (db, _) => (await db.First(db.Query<Invite>().Where(i => i.SecretHash == hash)))?.CompanyId ?? throw new NotFoundException("invite")); }
    private static async Task<Invite> OpenInvite(Ctx c, string secret) { var hash = Secrets.Hash(secret); return await c.Db.First(c.Db.Query<Invite>().Where(i => i.SecretHash == hash && i.UsedAt == null && i.EndsAt > c.Now)) ?? throw new NotFoundException("invite"); }

    public async Task<User> ChangePassword(Ctx c, PasswordInput input)
    {
        var user = await c.Find<User>(c.UserId!.Value, "user");
        if (demo.On && DemoData.IsShared(user.Email)) throw new RuleException("user.demo");
        if (!Passwords.Verify(user, input.Current ?? "")) throw new RuleException("user.currentPassword");
        CheckPassword(input.Next);
        (user.PasswordHash, user.Stamp) = (Passwords.Hash(user, input.Next), Guid.NewGuid());
        c.Note("user.password", user.Email);
        return user;
    }

    public static Task<CompanySettings> SaveSettings(Ctx c, CompanySettings input)
    {
        CheckPlace(input.Currency, input.TimeZone);
        (c.Company.Name, c.Company.Currency, c.Company.TimeZone) = (Guard.Text(input.Name, 100, "company.name"), input.Currency, input.TimeZone);
        c.Note("company.settings", c.Company.Name);
        return Task.FromResult(new CompanySettings(c.Company.Name, c.Company.Currency, c.Company.TimeZone));
    }

    public static async Task<PlanView> Plan(Ctx c) => new(c.Company.Plan, c.Limits.Name, c.Company.TrialEndsOn, c.Company.TrialEndsOn is { } end && end >= c.Today ? end.DayNumber - c.Today.DayNumber : null, c.Company.AskedFor,
        await c.Db.Count(c.Db.Query<Asset>().Where(a => a.State != AssetState.Retired)), await c.Db.Count(c.Db.Query<User>().Where(u => u.Active)), c.Company.FileBytes, Plans.All);

    /// <summary>Asks for another plan. The service's own staff sends the invoice and switches it on.</summary>
    public static async Task<PlanView> AskFor(Ctx c, PlanName plan)
    {
        c.Company.AskedFor = plan == c.Company.Plan ? null : plan;
        c.Note("company.plan", c.Company.Name, plan);
        return await Plan(c);
    }

    public static async Task<IReadOnlyList<KeyView>> Keys(Ctx c) => [.. (await c.Db.List(c.Db.Query<ApiKey>().OrderByDescending(k => k.Since))).Select(View)];
    private static KeyView View(ApiKey k) => new(k.Id, k.Name, k.Prefix, k.Since, k.LastUsedAt, k.RevokedAt is not null);

    public static Task<KeyMade> AddKey(Ctx c, KeyInput input)
    {
        if (!c.Limits.Api) throw new RuleException("plan.api");
        var secret = $"ac_{Secrets.New(32)}";
        var key = c.Db.Add(new ApiKey { Name = Guard.Text(input.Name, 80, "key.name"), Prefix = secret[..9], SecretHash = Secrets.Hash(secret), Since = c.Now });
        c.Note("key.add", key.Name);
        return Task.FromResult(new KeyMade(secret, View(key)));
    }

    public static async Task<IReadOnlyList<KeyView>> RevokeKey(Ctx c, Guid id)
    {
        var key = await c.Find<ApiKey>(id, "key");
        key.RevokedAt ??= c.Now;
        c.Note("key.revoke", key.Name);
        return await Keys(c);
    }

    public static async Task<ActivityPage> Activity(Ctx c, string? area, Guid? before)
    {
        const int size = 50;
        var rows = c.Db.Query<Activity>();
        if (!string.IsNullOrEmpty(area)) rows = rows.Where(a => a.Action.StartsWith(area + "."));
        if (before is { } last && await c.Db.First(c.Db.Query<Activity>().Where(a => a.Id == last)) is { } mark) rows = rows.Where(a => a.At < mark.At);
        var page = await c.Db.List(rows.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Take(size + 1));
        return new([.. page.Take(size).Select(a => new ActivityView(a.Id, a.At, a.By, a.Action, a.Subject, a.Values))], page.Count > size ? page[size - 1].Id : null);
    }

    public Task<IReadOnlyList<CompanyRowView>> All() => run.Platform<IReadOnlyList<CompanyRowView>>(async (db, _) =>
    {
        var users = (await db.List(db.Query<User>().Where(u => u.Active && u.CompanyId != null).Select(u => u.CompanyId))).CountBy(u => u!.Value).ToDictionary(x => x.Key, x => x.Value);
        var assets = (await db.List(db.Query<Asset>().Where(a => a.State != AssetState.Retired).Select(a => a.CompanyId))).CountBy(a => a).ToDictionary(x => x.Key, x => x.Value);
        return [.. (await db.List(db.Query<Company>())).OrderByDescending(x => x.AskedFor is not null).ThenByDescending(x => x.Since).Select(x => new CompanyRowView(x.Id, x.Name, x.Plan, x.TrialEndsOn, x.AskedFor, x.Suspended, x.Since, users.GetValueOrDefault(x.Id), assets.GetValueOrDefault(x.Id), x.FileBytes))];
    });

    public async Task<IReadOnlyList<CompanyRowView>> Change(string by, Guid id, CompanyChange input)
    {
        await run.Platform(async (db, now) =>
        {
            var x = await db.First(db.Query<Company>().Where(c => c.Id == id)) ?? throw new NotFoundException("company");
            if (x.AskedFor == input.Plan) x.AskedFor = null;
            (x.Plan, x.TrialEndsOn, x.Suspended) = (input.Plan, input.TrialEndsOn, input.Suspended);
            db.Add(new Activity { CompanyId = id, At = now, By = by, Action = "company.changed", Subject = x.Name, Values = [input.Plan.ToString()] });
            return true;
        });
        return await All();
    }

    private static void CheckPlace(string? currency, string? zone)
    {
        if (!Currencies.Contains(currency)) throw new RuleException("company.currency");
        if (string.IsNullOrEmpty(zone) || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) throw new RuleException("company.zone");
    }

    private static string Mail(string? email)
    {
        var address = (email ?? "").Trim().ToLowerInvariant();
        return Address().IsMatch(address) && address.Length <= 200 ? address : throw new RuleException("user.email");
    }

    private static void CheckPassword(string? password)
    {
        if (password is null || password.Length is < ShortestPassword or > 200) throw new RuleException("user.passwordShort", ShortestPassword);
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex Address();
}
