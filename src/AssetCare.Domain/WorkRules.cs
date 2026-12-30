namespace AssetCare.Domain;

public enum WorkStatus { Open, InProgress, Waiting, Done, Cancelled }
public enum Priority { Low, Normal, High, Urgent }
public enum CheckKind { Tick, Number, Text }

/// <summary>One line of a checklist, and the answer given to it.</summary>
public sealed record Check(string Text, CheckKind Kind = CheckKind.Tick, bool Required = true, string? Unit = null, decimal? Min = null, decimal? Max = null, string? Answer = null)
{
    public bool Answered => Kind == CheckKind.Tick ? Answer == "yes" : !string.IsNullOrWhiteSpace(Answer);

    /// <summary>True for a measured value outside its limits. It may be saved, but nobody should overlook it.</summary>
    public bool OutOfRange => Kind == CheckKind.Number && Number(Answer) is { } n && (n < Min || n > Max);

    public Check With(string? answer)
    {
        var text = answer?.Trim();
        if (string.IsNullOrEmpty(text)) return this with { Answer = null };
        if (text.Length > 500) throw new RuleException("check.long");
        if (Kind == CheckKind.Tick && text is not ("yes" or "no")) throw new RuleException("check.tick");
        if (Kind == CheckKind.Number && Number(text) is null) throw new RuleException("check.number", Text);
        return this with { Answer = text };
    }

    private static decimal? Number(string? s) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
}

public static class WorkRules
{
    private static readonly Dictionary<WorkStatus, WorkStatus[]> Steps = new()
    {
        [WorkStatus.Open] = [WorkStatus.InProgress, WorkStatus.Cancelled],
        [WorkStatus.InProgress] = [WorkStatus.Waiting, WorkStatus.Done, WorkStatus.Cancelled],
        [WorkStatus.Waiting] = [WorkStatus.InProgress, WorkStatus.Cancelled],
        [WorkStatus.Done] = [WorkStatus.InProgress],
        [WorkStatus.Cancelled] = [WorkStatus.Open],
    };

    public static void CheckStep(WorkStatus from, WorkStatus to)
    {
        if (!Steps[from].Contains(to)) throw new RuleException("work.step", from, to);
    }

    /// <summary>Work is only done when every required line is answered and somebody wrote down what was done.</summary>
    public static void CheckDone(IReadOnlyList<Check> checks, string? resolution)
    {
        var open = checks.Count(c => c.Required && !c.Answered);
        if (open > 0) throw new RuleException("work.checksOpen", open);
        if (string.IsNullOrWhiteSpace(resolution)) throw new RuleException("work.resolution");
    }

    public static bool IsOpen(this WorkStatus s) => s is WorkStatus.Open or WorkStatus.InProgress or WorkStatus.Waiting;
}
