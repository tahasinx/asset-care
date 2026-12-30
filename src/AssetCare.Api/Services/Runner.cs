using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public interface IClock
{
    DateTimeOffset Now { get; }
}
public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.UtcNow;
}

/// <summary>One request: who asks, for which company, and when.</summary>
public sealed record Ctx(IDataSession Db, Company Company, string By, Guid? UserId, Role? Role, DateTimeOffset Now)
{
    public TimeZoneInfo Zone { get; } = TimeZoneInfo.TryFindSystemTimeZoneById(Company.TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
    /// <summary>The day on the company's own calendar.</summary>
    public DateOnly Today => DayOf(Now);
    public DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);
    public PlanLimits Limits => Plans.For(Company.Plan, Company.TrialEndsOn, Today);
    public bool Manages => Role is Data.Role.Owner or Data.Role.Manager;

    /// <summary>Notes the change for the activity list. The action is a code that the page puts into words.</summary>
    public void Note(string action, string subject, params object[] values) => Db.Add(new Activity
    {
        At = Now, By = By, Action = action, Subject = subject, Values = [.. values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "")],
    });

    public async Task<T> Find<T>(Guid id, string what) where T : Row => await Db.First(Db.Query<T>().Where(r => r.Id == id)) ?? throw new NotFoundException(what);
}

/// <summary>
/// Runs a piece of work in its own session and saves it. When somebody else was faster, it starts over with
/// fresh data, so two people taking the last bearing end with one bearing and one clear message.
/// </summary>
public sealed class Runner(ISessions sessions, IClock clock)
{
    private const int Tries = 5;

    public Task<T> For<T>(ClaimsPrincipal who, Func<Ctx, Task<T>> work) => For(CompanyOf(who), who.Identity!.Name!, Guid.TryParse(who.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null,
        Enum.TryParse<Role>(who.FindFirstValue(ClaimTypes.Role), out var role) ? role : null, work);

    public async Task<T> For<T>(Guid company, string by, Guid? userId, Role? role, Func<Ctx, Task<T>> work)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var db = sessions.Open(company);
            var owner = await db.First(db.Query<Company>().Where(c => c.Id == company)) ?? throw new NotFoundException("company");
            if (owner.Suspended) throw new RuleException("company.suspended");
            var result = await work(new(db, owner, by, userId, role, clock.Now));
            if (await Saved(db, attempt)) return result;
        }
    }

    public async Task<T> Platform<T>(Func<IDataSession, DateTimeOffset, Task<T>> work)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var db = sessions.OpenPlatform();
            var result = await work(db, clock.Now);
            if (await Saved(db, attempt)) return result;
        }
    }

    public static Guid CompanyOf(ClaimsPrincipal who) => Guid.Parse(who.FindFirstValue("company") ?? throw new NotFoundException("company"));

    private static async Task<bool> Saved(IDataSession db, int attempt)
    {
        try { await db.Save(); return true; }
        // The next number, or the same action sent twice, was saved in the same moment. That is worth another try, a taken email is not.
        catch (ConflictException e) when ((e.Rule is null or "work.number" or "id") && attempt < Tries) { return false; }
        catch (ConflictException e) { throw new RuleException(e.Rule is null or "work.number" or "id" ? "busy" : e.Rule); }
    }
}

public static class Secrets
{
    public static string New(int bytes = 24) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}

public static class Guard
{
    public static string Text(string? value, int most, string error)
    {
        var text = (value ?? "").Trim();
        return text.Length is 0 || text.Length > most ? throw new RuleException(error, most) : text;
    }

    public static string Optional(string? value, int most, string error)
    {
        var text = (value ?? "").Trim();
        return text.Length > most ? throw new RuleException(error, most) : text;
    }

    public static string Code(string? value, string error) => Text(value, 40, error).ToUpperInvariant();
    public static long Money(long value) => value is < 0 or > 1_000_000_000_000 ? throw new RuleException("money") : value;
}
