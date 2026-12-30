using AssetCare.Api.Services;
using AssetCare.Domain;

namespace AssetCare.Api.Data;

/// <summary>An invented bottling plant with a year of history, and a small bakery next to it that must never see it.</summary>
public sealed class DemoData
{
    public const string Password = "asset-care-demo";
    private static readonly string[] Shared = ["owner@rupsha.demo", "manager@rupsha.demo", "technician@rupsha.demo", "reporter@rupsha.demo", "owner@fjell.demo", "service@assetcare.demo"];
    public static bool IsShared(string email) => Shared.Contains(email);

    private readonly Random _random = new(11);
    private readonly DateTimeOffset _now;
    private readonly DateOnly _today;
    private readonly List<Row> _rows = [];
    private Company _company = null!;
    private int _number;

    private DemoData(DateTimeOffset now) => (_now, _today) = (now, DateOnly.FromDateTime(now.UtcDateTime.AddHours(6)));

    public static async Task Fill(ISessions sessions, DateTimeOffset now)
    {
        var demo = new DemoData(now);
        demo.Plant();
        demo.Bakery();
        demo.Add(Companies.NewUser(null, "service@assetcare.demo", "Asset Care Service", Role.Platform, Password));
        await using var db = sessions.OpenPlatform();
        foreach (var row in demo._rows) db.Add(row);
        await db.Save();
    }

    private T Add<T>(T row) where T : Row
    {
        if (row is CompanyRow owned && owned.CompanyId == Guid.Empty) owned.CompanyId = _company.Id;
        _rows.Add(row);
        return row;
    }

    private User Person(string email, string name, Role role, long rate = 0)
    {
        var user = Companies.NewUser(_company.Id, email, name, role, Password);
        user.HourlyRate = rate;
        return Add(user);
    }

    private sealed record Machine(Asset Asset, decimal PerDay, int DaysBetweenFaults, string[] Faults);
    private sealed record Event(DateTimeOffset At, Action Do);

    private void Plant()
    {
        _company = Add(new Company { Name = "Rupsha Beverages", Currency = "BDT", TimeZone = "Asia/Dhaka", Plan = PlanName.Business, Since = _now.AddDays(-400) });
        var owner = Person("owner@rupsha.demo", "Tania Rahman", Role.Owner);
        Person("manager@rupsha.demo", "Kamal Hossain", Role.Manager, 45_000);
        var arif = Person("technician@rupsha.demo", "Arif Mollah", Role.Technician, 22_000);
        var liton = Person("liton@rupsha.demo", "Liton Das", Role.Technician, 24_000);
        var mina = Person("mina@rupsha.demo", "Mina Khatun", Role.Technician, 26_000);
        var line = Person("reporter@rupsha.demo", "Sabbir Ahmed", Role.Reporter);
        User[] crew = [arif, liton, mina];

        var plant = Add(new Location { Name = "Main plant" });
        Location Place(string name, Location? parent = null) => Add(new Location { Name = name, ParentId = (parent ?? plant).Id });
        var hall = Place("Filling hall");
        var (line1, line2) = (Place("Line 1", hall), Place("Line 2", hall));
        var (utility, water, store, gate) = (Place("Utility room"), Place("Water treatment"), Place("Cold store"), Place("Loading bay"));

        Machine New(string code, string name, string category, Location place, string maker, string model, long price, double years, int life, Criticality criticality, decimal perDay, int between, params string[] faults) =>
            new(Add(new Asset
            {
                Code = code, Name = name, Category = category, LocationId = place.Id, Maker = maker, Model = model, Serial = $"{_random.Next(10, 99)}-{_random.Next(10_000, 99_999)}", Price = price * 100, BoughtOn = _today.AddDays(-(int)(years * 365)),
                LifeYears = life, Criticality = criticality, MeterUnit = perDay > 0 ? "h" : "", LabelToken = $"demo-{code.ToLowerInvariant()}",
            }), perDay, between, faults);

        Machine[] machines =
        [
            New("FIL-01", "Bottle filler", "Filling", line1, "Norvik", "RF-24", 18_500_000, 6, 15, Criticality.High, 14, 38, "Valve leaks", "Star wheel out of time", "Sensor dirty"),
            New("CAP-01", "Capping head", "Filling", line1, "Norvik", "CH-8", 4_200_000, 6, 12, Criticality.High, 14, 55, "Torque too low", "Clutch worn"),
            New("LAB-01", "Labeller", "Packing", line1, "Etiko", "L300", 5_600_000, 4, 12, Criticality.Medium, 13, 30, "Labels skew", "Glue unit blocked", "Belt slips"),
            New("CNV-01", "Infeed conveyor", "Conveying", line1, "Transbelt", "C-12", 1_250_000, 9, 10, Criticality.Medium, 14, 48, "Belt slips", "Bearing noisy"),
            New("FIL-02", "Can filler", "Filling", line2, "Norvik", "CF-18", 21_000_000, 2, 15, Criticality.High, 12, 70, "Seam height off", "Valve leaks"),
            New("PCK-02", "Shrink packer", "Packing", line2, "Etiko", "SP-9", 6_800_000, 5, 12, Criticality.Medium, 11, 34, "Heater element broken", "Film jams"),
            New("PAL-01", "Palletiser", "Packing", gate, "Transbelt", "P-400", 9_400_000, 7, 15, Criticality.Medium, 12, 60, "Gripper cylinder leaks", "Light curtain fault"),
            New("CMP-01", "Air compressor 1", "Utilities", utility, "Aerodyne", "GX-55", 3_900_000, 8, 12, Criticality.High, 18, 75, "Oil carry-over", "High temperature trip"),
            New("CMP-02", "Air compressor 2", "Utilities", utility, "Aerodyne", "GX-37", 2_700_000, 13, 12, Criticality.Medium, 9, 26, "High temperature trip", "Belt broken", "Drain blocked"),
            New("BLR-01", "Steam boiler", "Utilities", utility, "Kesselwerk", "S-2000", 12_800_000, 10, 20, Criticality.High, 16, 95, "Burner does not light", "Feed pump leaks"),
            New("GEN-01", "Diesel generator", "Utilities", utility, "Powermark", "D-500", 8_600_000, 9, 20, Criticality.High, 3, 120, "Battery flat", "Coolant leak"),
            New("CHL-01", "Water chiller", "Cooling", utility, "Frostline", "W-120", 7_300_000, 5, 15, Criticality.High, 20, 65, "Low refrigerant", "Condenser dirty"),
            New("COL-01", "Cold room unit", "Cooling", store, "Frostline", "R-40", 1_900_000, 6, 12, Criticality.High, 21, 80, "Ice on evaporator", "Fan motor failed"),
            New("ROP-01", "Reverse osmosis unit", "Water", water, "Aquapure", "RO-15", 6_100_000, 4, 15, Criticality.High, 19, 85, "Low flow", "High pressure trip"),
            New("PMP-01", "Raw water pump", "Water", water, "Aquapure", "P-30", 480_000, 7, 10, Criticality.Medium, 17, 50, "Seal leaks", "Bearing noisy"),
            New("PMP-02", "Dosing pump", "Water", water, "Aquapure", "D-2", 160_000, 3, 8, Criticality.Low, 0, 90, "Lost prime"),
            New("FLT-01", "Forklift 1", "Transport", gate, "Haulmate", "E-25", 2_300_000, 5, 10, Criticality.Medium, 7, 58, "Battery weak", "Mast chain loose"),
            New("FLT-02", "Forklift 2", "Transport", gate, "Haulmate", "E-25", 2_300_000, 11, 10, Criticality.Low, 5, 33, "Brake soft", "Battery weak", "Hydraulic leak"),
        ];

        Part Stock(string code, string name, string unit, string shelf, decimal minimum, decimal cost) => Add(new Part { Code = code, Name = name, Unit = unit, Shelf = shelf, Minimum = minimum, AverageCost = cost * 100 });
        Part[] parts =
        [
            Stock("BRG-6205", "Ball bearing 6205", "pcs", "A1", 8, 420), Stock("BLT-A48", "V-belt A48", "pcs", "A2", 6, 650), Stock("SEL-30", "Mechanical seal 30 mm", "pcs", "A3", 4, 2_800), Stock("FLT-AIR", "Air filter", "pcs", "B1", 4, 3_200),
            Stock("FLT-OIL", "Oil filter", "pcs", "B1", 6, 1_450), Stock("OIL-46", "Compressor oil 46", "l", "B2", 40, 780), Stock("GRS-EP2", "Grease EP2", "kg", "B2", 5, 690), Stock("SNS-IND", "Proximity sensor", "pcs", "C1", 5, 1_900),
            Stock("VLV-FIL", "Filling valve kit", "set", "C2", 6, 5_400), Stock("HTR-2K", "Heater element 2 kW", "pcs", "C3", 3, 3_600), Stock("GAS-134", "Refrigerant R134a", "kg", "D1", 10, 1_650), Stock("MEM-RO", "RO membrane", "pcs", "D2", 2, 38_000),
        ];
        Dictionary<string, Part> part = parts.ToDictionary(p => p.Code);
        Part ForFault(string text) => part[text switch
        {
            _ when text.Contains("elt", StringComparison.Ordinal) => "BLT-A48", _ when text.Contains("earing", StringComparison.Ordinal) => "BRG-6205", _ when text.Contains("eal", StringComparison.Ordinal) || text.Contains("leak", StringComparison.Ordinal) => "SEL-30",
            _ when text.Contains("alve", StringComparison.Ordinal) => "VLV-FIL", _ when text.Contains("ensor", StringComparison.Ordinal) || text.Contains("curtain", StringComparison.Ordinal) => "SNS-IND", _ when text.Contains("eater", StringComparison.Ordinal) => "HTR-2K",
            _ when text.Contains("efrigerant", StringComparison.Ordinal) => "GAS-134", _ => "GRS-EP2",
        }];

        // Everything that happened is put on one time line first and carried out in order, so that stock, numbers
        // and meters come out as they would in real life.
        var events = new List<Event>();
        foreach (var p in parts) events.Add(new(_now.AddDays(-380), () => Move(p, MoveKind.Received, p.Minimum * 3, owner.Name, _now.AddDays(-380))));
        foreach (var p in parts)
            for (var day = -320; day < -10; day += 40)
            {
                var at = _now.AddDays(day + _random.Next(10));
                events.Add(new(at, () => { if (p.Quantity < p.Minimum * 1.6m) Move(p, MoveKind.Received, p.Minimum * 2, "Kamal Hossain", at); }));
            }

        foreach (var m in machines)
        {
            var meter = m.PerDay * 365 * (decimal)Math.Min(4, (_today.DayNumber - m.Asset.BoughtOn!.Value.DayNumber) / 365.0) * 0.8m;
            if (m.PerDay > 0)
                for (var day = -364; day <= 0; day += 7)
                {
                    var at = _now.AddDays(day).AddHours(-2);
                    events.Add(new(at, () =>
                    {
                        meter += Math.Round(7 * m.PerDay * (0.92m + (decimal)_random.NextDouble() * 0.14m), 1);
                        Add(new MeterReading { AssetId = m.Asset.Id, Value = meter, At = at, By = "Arif Mollah" });
                        (m.Asset.MeterValue, m.Asset.MeterAt) = (meter, at);
                    }));
                }

            // Old machines break down more often towards the end of the year.
            var next = _random.Next(5, m.DaysBetweenFaults);
            while (next < 362)
            {
                var from = _now.AddDays(-362 + next).AddHours(-_random.Next(1, 9));
                var hours = 0.7 + _random.NextDouble() * (m.Asset.Criticality == Criticality.High ? 4 : 9);
                var fault = m.Faults[_random.Next(m.Faults.Length)];
                var who = crew[_random.Next(crew.Length)];
                events.Add(new(from, () => Repair(m.Asset, fault, ForFault(fault), who, line, from, hours)));
                next += (int)(m.DaysBetweenFaults * (0.55 + _random.NextDouble() * 0.9) * (m.Asset.Code is "CMP-02" && next > 180 ? 0.55 : 1));
            }
        }

        MaintenanceSchedule Every(string code, string title, int? every, Interval unit, decimal? meter, int lastDaysAgo, User? who, bool stops, params Check[] checks)
        {
            var asset = machines.First(m => m.Asset.Code == code).Asset;
            var s = Add(new MaintenanceSchedule { AssetId = asset.Id, Title = title, Every = every, Unit = unit, EveryMeter = meter, LastOn = _today.AddDays(-lastDaysAgo), AssigneeId = who?.Id, StopsMachine = stops, Checks = checks });
            // The year's earlier rounds.
            var step = every is { } n ? n * (unit switch { Interval.Day => 1, Interval.Week => 7, Interval.Month => 30, _ => 365 }) : (int)(meter!.Value / machines.First(m => m.Asset.Code == code).PerDay);
            for (var ago = lastDaysAgo; ago < 350; ago += step)
            {
                var at = _now.AddDays(-ago).AddHours(-3);
                events.Add(new(at, () => { Service(asset, s, who ?? arif, at, late: _random.Next(6) == 0); s.LastMeter = asset.MeterValue; }));
            }
            return s;
        }
        Check Tick(string text) => new(text);
        Check Measure(string text, string unit, decimal min, decimal max) => new(text, CheckKind.Number, true, unit, min, max);
        Every("CMP-01", "Compressor service", null, Interval.Month, 2_000, 96, liton, true, Tick("Change the oil"), Tick("Change oil and air filter"), Measure("Oil temperature under load", "°C", 70, 95), Tick("Test the safety valve"));
        Every("CMP-02", "Compressor service", null, Interval.Month, 1_000, 102, liton, true, Tick("Change the oil"), Tick("Check belt tension"), Measure("Oil temperature under load", "°C", 70, 95));
        Every("BLR-01", "Boiler safety check", 1, Interval.Month, null, 26, mina, false, Measure("Steam pressure", "bar", 6, 8), Tick("Test the low-water cut-off"), Tick("Blow down"), new Check("Remarks", CheckKind.Text, false));
        Every("BLR-01", "Yearly boiler inspection", 1, Interval.Year, null, 341, mina, true, Tick("Inspector present"), Tick("Certificate filed"));
        Every("GEN-01", "Generator test run", 2, Interval.Week, null, 13, arif, false, Tick("Run for 20 minutes under load"), Measure("Battery voltage", "V", 24, 29), Measure("Coolant temperature", "°C", 70, 95));
        Every("FIL-01", "Grease and check the filler", 1, Interval.Month, null, 34, arif, true, Tick("Grease the main bearing"), Tick("Check the star wheel timing"), Tick("Clean the sensors"));
        Every("FIL-02", "Check seam height", 2, Interval.Week, null, 9, mina, false, Measure("Seam height", "mm", 2.4m, 2.6m), Tick("Clean the chuck"));
        Every("CHL-01", "Clean the condenser", 3, Interval.Month, null, 70, liton, true, Tick("Clean the condenser coil"), Measure("Suction pressure", "bar", 2, 3.5m));
        Every("ROP-01", "Membrane flush", 1, Interval.Month, null, 21, arif, false, Tick("Flush for 30 minutes"), Measure("Product flow", "m³/h", 12, 16));
        Every("COL-01", "Defrost and clean", 2, Interval.Month, null, 41, null, false, Tick("Defrost the evaporator"), Tick("Clean the drain"));
        Every("FLT-01", "Forklift safety check", 1, Interval.Month, null, 24, arif, false, Tick("Brakes"), Tick("Horn and lights"), Tick("Mast chain"));
        Every("FLT-02", "Forklift safety check", 1, Interval.Month, null, 31, arif, false, Tick("Brakes"), Tick("Horn and lights"), Tick("Mast chain"));
        Every("LAB-01", "Clean the glue unit", 2, Interval.Week, null, 12, mina, false, Tick("Clean the rollers"), Tick("Replace worn brushes"));

        foreach (var e in events.OrderBy(e => e.At).ToList()) e.Do();
        Today(machines.ToDictionary(m => m.Asset.Code, m => m.Asset), part, arif, liton, line);
        _company.FileBytes = 0;
    }

    /// <summary>What is going on right now: two machines down, new reports, work in every state.</summary>
    private void Today(Dictionary<string, Asset> a, Dictionary<string, Part> part, User arif, User liton, User reporter)
    {
        var since = _now.AddHours(-5.4);
        var belt = Job(a["CMP-02"], "Belt broken", WorkKind.Repair, Priority.High, liton, since, stops: true);
        (belt.Status, belt.StartedAt) = (WorkStatus.Waiting, since.AddHours(0.6));
        Entry(belt, EntryKind.Status, since.AddHours(0.6), liton, "InProgress");
        Entry(belt, EntryKind.Time, since.AddHours(1.4), liton, "Took off the guard, belt and pulley", 45);
        Entry(belt, EntryKind.Status, since.AddHours(1.5), liton, "Waiting: Pulley is worn too, new one ordered");
        Stopped(a["CMP-02"], belt, since);

        var heat = Job(a["PCK-02"], "Heater element broken", WorkKind.Repair, Priority.Urgent, arif, _now.AddHours(-1.8), stops: true);
        (heat.Status, heat.StartedAt) = (WorkStatus.InProgress, _now.AddHours(-1.2));
        Entry(heat, EntryKind.Status, _now.AddHours(-1.2), arif, "InProgress");
        Entry(heat, EntryKind.Note, _now.AddHours(-0.9), arif, "Element 3 has no resistance. Fuse is fine.");
        Stopped(a["PCK-02"], heat, _now.AddHours(-1.8));

        Job(a["FLT-02"], "Hydraulic leak at the tilt cylinder", WorkKind.Repair, Priority.Normal, null, _now.AddDays(-2), due: _today.AddDays(2));
        Job(a["PAL-01"], "Fit a guard at the infeed", WorkKind.Improvement, Priority.Low, null, _now.AddDays(-9), due: _today.AddDays(12));
        Job(a["CNV-01"], "Bearing at the drive end is noisy", WorkKind.Repair, Priority.High, arif, _now.AddDays(-4), due: _today.AddDays(-1));

        void Report(Asset asset, string text, string who, string contact, User? user, bool stops, double hoursAgo) => Add(new Fault { AssetId = asset.Id, Text = text, Reporter = who, Contact = contact, UserId = user?.Id, StopsMachine = stops, At = _now.AddHours(-hoursAgo) });
        Report(a["LAB-01"], "Every tenth label is crooked since the break.", reporter.Name, "", reporter, false, 0.7);
        Report(a["FLT-01"], "The horn does not work any more.", "Driver, night shift", "017…", null, false, 7.5);
        Report(a["COL-01"], "Water on the floor in front of the door.", "Rina", "", null, false, 20);
        // A few parts have run low.
        foreach (var code in new[] { "BLT-A48", "HTR-2K", "SEL-30" }) { var p = part[code]; if (p.Quantity >= p.Minimum) Move(p, MoveKind.Counted, Math.Floor(p.Minimum / 2) - p.Quantity, "Kamal Hossain", _now.AddDays(-1)); }
    }

    private void Stopped(Asset a, WorkOrder w, DateTimeOffset at) { a.State = AssetState.Down; Add(new Downtime { AssetId = a.Id, WorkOrderId = w.Id, From = at, Planned = false }); }

    private WorkOrder Job(Asset a, string title, WorkKind kind, Priority priority, User? who, DateTimeOffset at, bool stops = false, DateOnly? due = null, Guid? schedule = null, IReadOnlyList<Check>? checks = null) => Add(new WorkOrder
    {
        Number = ++_number, AssetId = a.Id, Title = title, Kind = kind, Priority = priority, AssigneeId = who?.Id, CreatedAt = at, DueOn = due, StopsMachine = stops, ScheduleId = schedule, Checks = checks ?? [],
    });

    private void Entry(WorkOrder w, EntryKind kind, DateTimeOffset at, User who, string text = "", int minutes = 0, Part? part = null, decimal quantity = 0)
    {
        var cost = kind == EntryKind.Time ? who.HourlyRate * minutes / 60 : part is null ? 0 : (long)Math.Round(quantity * part.AverageCost);
        w.Cost += cost;
        Add(new WorkEntry { WorkOrderId = w.Id, AssetId = w.AssetId, Kind = kind, At = at, By = who.Name, UserId = who.Id, Text = text, Minutes = minutes, PartId = part?.Id, Quantity = quantity, Cost = cost });
    }

    private void Repair(Asset a, string fault, Part part, User who, User reporter, DateTimeOffset at, double hours)
    {
        var end = at.AddHours(hours);
        if (end > _now.AddHours(-12)) return;
        var stops = _random.Next(4) != 0;
        var w = Job(a, fault, WorkKind.Repair, stops ? Priority.High : Priority.Normal, who, at, stops);
        Add(new Fault { AssetId = a.Id, Text = $"{fault}.", Reporter = reporter.Name, UserId = reporter.Id, StopsMachine = stops, At = at, Status = FaultStatus.Accepted, WorkOrderId = w.Id });
        w.StartedAt = at.AddMinutes(20);
        Entry(w, EntryKind.Status, w.StartedAt.Value, who, "InProgress");
        Entry(w, EntryKind.Time, end, who, minutes: Math.Max(15, (int)(hours * 45)));
        var quantity = part.Unit is "kg" or "l" ? 0.5m : 1;
        if (part.Quantity >= quantity) { Move(part, MoveKind.Used, -quantity, who.Name, end, w); Entry(w, EntryKind.Part, end, who, part: part, quantity: quantity); }
        Entry(w, EntryKind.Status, end, who, "Done");
        (w.Status, w.DoneAt, w.Resolution) = (WorkStatus.Done, end, "Repaired and tested with the line running.");
        w.Cause = fault.Contains("irty", StringComparison.Ordinal) || fault.Contains("lock", StringComparison.Ordinal) ? "Dirt" : fault.Contains("leak", StringComparison.Ordinal) || fault.Contains("worn", StringComparison.Ordinal) || fault.Contains("earing", StringComparison.Ordinal) || fault.Contains("elt", StringComparison.Ordinal) ? "Wear"
            : fault.Contains("attery", StringComparison.Ordinal) || fault.Contains("eater", StringComparison.Ordinal) || fault.Contains("ensor", StringComparison.Ordinal) ? "Electrical" : _random.Next(2) == 0 ? "Wrong setting" : "Unknown";
        if (stops) Add(new Downtime { AssetId = a.Id, WorkOrderId = w.Id, From = at, To = end, Planned = false });
    }

    private void Service(Asset a, MaintenanceSchedule s, User who, DateTimeOffset at, bool late)
    {
        var due = DateOnly.FromDateTime(at.UtcDateTime.AddHours(6)).AddDays(late ? -3 : 1);
        var answers = s.Checks.Select(c => c.Kind switch { CheckKind.Tick => c.With("yes"), CheckKind.Number => c.With(Math.Round(c.Min!.Value + (c.Max!.Value - c.Min.Value) * (decimal)(0.2 + _random.NextDouble() * 0.7), 1).ToString(System.Globalization.CultureInfo.InvariantCulture)), _ => c }).ToList();
        var w = Job(a, s.Title, WorkKind.Preventive, a.Criticality == Criticality.High ? Priority.High : Priority.Normal, who, at.AddDays(-6), s.StopsMachine, due, s.Id, answers);
        var minutes = _random.Next(25, 110);
        (w.Status, w.StartedAt, w.DoneAt, w.Resolution) = (WorkStatus.Done, at.AddMinutes(-minutes), at, "Done as planned.");
        Entry(w, EntryKind.Status, w.StartedAt.Value, who, "InProgress");
        Entry(w, EntryKind.Time, at, who, minutes: minutes);
        Entry(w, EntryKind.Status, at, who, "Done");
        if (s.StopsMachine) Add(new Downtime { AssetId = a.Id, WorkOrderId = w.Id, From = w.StartedAt.Value, To = at, Planned = true });
    }

    private void Move(Part p, MoveKind kind, decimal quantity, string by, DateTimeOffset at, WorkOrder? work = null)
    {
        p.Quantity += quantity;
        Add(new StockMove { PartId = p.Id, Kind = kind, Quantity = quantity, After = p.Quantity, UnitCost = p.AverageCost, At = at, By = by, WorkOrderId = work?.Id });
    }

    private void Bakery()
    {
        _number = 0;
        _company = Add(new Company { Name = "Fjell Bakery", Currency = "NOK", TimeZone = "Europe/Oslo", Since = _now.AddDays(-9), TrialEndsOn = _today.AddDays(5) });
        Person("owner@fjell.demo", "Ingrid Solberg", Role.Owner, 65_000);
        var hall = Add(new Location { Name = "Bakery hall" });
        Asset New(string code, string name, long price) => Add(new Asset { Code = code, Name = name, Category = "Baking", LocationId = hall.Id, Price = price * 100, BoughtOn = _today.AddYears(-3), LifeYears = 12, LabelToken = $"demo-fjell-{code.ToLowerInvariant()}" });
        New("OVN-01", "Deck oven", 180_000);
        var mixer = New("MIX-01", "Spiral mixer", 74_000);
        Job(mixer, "Bowl guard does not close", WorkKind.Repair, Priority.High, null, _now.AddDays(-1), due: _today.AddDays(1));
    }
}
