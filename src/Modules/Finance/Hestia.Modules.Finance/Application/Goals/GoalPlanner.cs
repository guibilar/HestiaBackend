using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Goals;

/// <summary>A real GIC of a goal.</summary>
/// <param name="NewMoney">The principal without the money that comes from a renewed GIC of the same goal.</param>
/// <param name="Contribution">The part of the principal that uses contribution room: not the money of a renewed GIC in the same plan.</param>
/// <param name="MovedOn">The part of its maturity value that went into its renewal, when that GIC is in the goal too.</param>
public sealed record HeldGic(Guid Id, GicTerms Terms, RegisteredPlan Plan, Guid AccountId, string AccountName, string Issuer,
    GicKind Kind, decimal NewMoney, decimal Contribution, decimal MovedOn);

/// <summary>A GIC that no planned goal has, for the deposit insurance.</summary>
/// <param name="GoalId">Its goal when that one is archived; else null.</param>
public sealed record OtherDeposit(string IssuerKey, RegisteredPlan Plan, decimal MaturityValue, Guid? GoalId);

/// <summary>The accounts of a registered plan.</summary>
/// <param name="Room">What can still go in this year; null when it is not known.</param>
/// <param name="LifetimeRoom">What can still go in at all (FHSA only); null when it is not known.</param>
public sealed record PlanAccount(Guid Id, string Name, decimal? Room, decimal? LifetimeRoom = decimal.MaxValue);

/// <summary>All that the plans depend on.</summary>
/// <param name="Goals">The goals that are not archived: they share the contribution room.</param>
/// <param name="Rates">The newest rate of each bank (its key) and term.</param>
/// <param name="Fhsa">Null without an FHSA account; <paramref name="Tfsa"/> and <paramref name="Open"/> alike.</param>
/// <param name="Limits">By year, at least one.</param>
public sealed record PlannerInputs(
    DateOnly Today,
    IReadOnlyList<SavingsGoal> Goals,
    ILookup<Guid, HeldGic> Held,
    IReadOnlyDictionary<(string IssuerKey, int TermMonths), SavingsRate> Rates,
    PlanAccount? Fhsa,
    PlanAccount? Tfsa,
    PlanAccount? Open,
    decimal? TaxRate,
    IReadOnlyList<SavingsLimits> Limits,
    IReadOnlyList<OtherDeposit> Others);

/// <summary>
/// The GIC plans of the savings goals. Each monthly deposit is its own GIC: the longest term that matures in time, then
/// the notice account until the purchase. The FHSA is filled first (a first home only), then the TFSA, then accounts
/// outside a plan. All goals are planned together, by date, because they share the contribution room.
/// <para>A planned term counts in months: compound interest for full years, simple interest for a part of a year. A real
/// GIC keeps its own rule, by days (<see cref="GicCalculator"/>).</para>
/// </summary>
public static class GoalPlanner
{
    public const decimal FhsaLifetimeLimit = 40_000m;
    public const decimal NearLimit = 0.95m;
    private const int MaxDelayMonths = 120;

    /// <summary>A GIC bought some days before its deposit day still uses that deposit.</summary>
    private const int EarlyDays = 7;

    /// <summary>"EQ  Bank" and "eq bank" are one bank.</summary>
    public static string IssuerKey(string issuer) => Spaced(issuer).ToUpperInvariant();

    public static string Spaced(string issuer) =>
        string.Join(' ', issuer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The limits of a year: its own, or the ones of the last year before it.</summary>
    public static (SavingsLimits Limits, bool Assumed) LimitsOf(IReadOnlyList<SavingsLimits> limits, int year)
    {
        var known = limits.Where(l => l.Year <= year).MaxBy(l => l.Year) ?? limits.MinBy(l => l.Year)!;
        return (known, known.Year != year);
    }

    /// <summary>The plan of one goal. An archived goal is planned with the others as if it was not archived.</summary>
    /// <param name="details">False leaves out the ways to close the gap, for a list.</param>
    public static GoalPlan Plan(PlannerInputs inputs, SavingsGoal goal, bool details = true)
    {
        if (inputs.Goals.All(g => g.Id != goal.Id))
        {
            inputs = inputs with { Goals = [.. inputs.Goals, goal] };
        }
        var draft = Simulate(inputs)[goal.Id];
        var plan = new GoalPlan { Goal = ToOutput(goal), AsOf = inputs.Today, Deposits = draft.Deposits };
        plan.Goal.Missing = draft.Missing.Values.ToList();
        if (draft.Stopped)
        {
            return plan;
        }

        plan.Steps = draft.Steps;
        plan.NextSteps = draft.NextSteps;
        plan.TotalDeposited = draft.Deposited;
        plan.TotalInterest = draft.Interest;
        plan.TaxableInterest = draft.Taxable;
        plan.Goal.TotalBeforeTax = draft.BeforeTax;
        plan.Tax = draft.Tax;
        plan.Goal.TotalAfterTax = draft.AfterTax;
        plan.Goal.Gap = draft.AfterTax is { } after ? Math.Max(0m, goal.TargetAmount - after) : null;
        plan.Rates = draft.Rates.Values.OrderBy(r => r.TermMonths).Select(r => ToOutput(r, inputs.Today)).ToList();
        plan.Assumptions = Assumptions(inputs, draft);
        if (details)
        {
            plan.Insurance = Insurance(inputs, goal);
            if (plan.Goal.Gap is > 0m)
            {
                plan.ExtraMonthlyDeposit = ExtraDeposit(inputs, goal, plan.Goal.Gap.Value);
                plan.LaterPurchaseDate = LaterDate(inputs, goal);
            }
        }
        plan.Warnings = Warnings(inputs, goal, draft, plan);
        return plan;
    }

    /// <summary>The longest term that starts on <paramref name="start"/> and ends on <paramref name="deadline"/> or before; null when none fits.</summary>
    public static int? LongestTerm(DateOnly start, DateOnly deadline)
    {
        foreach (var term in GoalLimits.Terms.Reverse())
        {
            if (start.AddMonths(term) <= deadline)
            {
                return term;
            }
        }
        return null;
    }

    /// <summary>The value of a planned GIC at maturity, in cents.</summary>
    public static decimal MaturityValue(decimal amount, decimal percent, int months)
    {
        var rate = percent / 100m;
        if (months < 12)
        {
            return Cents(amount * (1m + (rate * months / 12m)));
        }
        var value = amount;
        for (var year = 0; year < months / 12; year++)
        {
            value *= 1m + rate;
        }
        return Cents(value);
    }

    /// <summary><paramref name="purchase"/> less a number of days from Monday to Friday. Holidays count as business days.</summary>
    public static DateOnly Deadline(DateOnly purchase, int businessDays)
    {
        var day = purchase;
        while (businessDays > 0)
        {
            day = day.AddDays(-1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                businessDays--;
            }
        }
        return day;
    }

    /// <summary>The months between two days, with a part of a month by its days.</summary>
    private static decimal Months(DateOnly from, DateOnly to)
    {
        if (to <= from)
        {
            return 0m;
        }
        var full = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        if (from.AddMonths(full) > to)
        {
            full--;
        }
        var start = from.AddMonths(full);
        return full + ((decimal)(to.DayNumber - start.DayNumber) / (from.AddMonths(full + 1).DayNumber - start.DayNumber));
    }

    /// <summary>The plan of a goal while it is made.</summary>
    private sealed class Draft
    {
        public int Deposits { get; set; }
        public decimal Deposited { get; set; }
        public decimal Unrecorded { get; set; }
        public List<GoalPlanStep> Steps { get; set; } = [];
        public List<GoalPlanStep> NextSteps { get; set; } = [];
        public Dictionary<string, GoalMissingValue> Missing { get; } = [];
        public Dictionary<int, SavingsRate> Rates { get; } = [];
        public HashSet<int> AssumedYears { get; } = [];
        public decimal BeforeTax { get; set; }
        public decimal Interest { get; set; }
        public decimal Taxable { get; set; }
        public decimal? Tax { get; set; }
        public decimal? AfterTax => Tax is { } tax ? BeforeTax - tax : null;
        public bool Stopped => Missing.Values.Any(value => value.StopsThePlan);

        public void Need(string field, string message, bool stops = true) =>
            Missing.TryAdd(field, new GoalMissingValue { Field = field, Message = message, StopsThePlan = stops });
    }

    private sealed record Slot(SavingsGoal Goal, DateOnly Date, decimal Amount, bool Past);

    /// <summary>What can still go into the registered plans, from year to year.</summary>
    private sealed class RoomLeft(PlannerInputs inputs, IReadOnlyList<HeldGic> held)
    {
        private int _year = inputs.Today.Year;
        private decimal _fhsa = inputs.Fhsa?.Room ?? 0m;
        private decimal _lifetime = inputs.Fhsa?.LifetimeRoom ?? 0m;
        private decimal _tfsa = inputs.Tfsa?.Room ?? 0m;

        public void MoveTo(int year, HashSet<int> assumed)
        {
            while (_year < year)
            {
                _year++;
                var (limits, _) = LimitsOf(inputs.Limits, _year);
                // The FHSA takes over at most one year of room that was not used. The TFSA takes over all.
                _fhsa = Math.Min(_fhsa, limits.Fhsa) + limits.Fhsa;
                _tfsa += limits.Tfsa;
                // A real GIC that starts in that year takes its room first.
                Take(RegisteredPlan.Fhsa, Recorded(RegisteredPlan.Fhsa));
                Take(RegisteredPlan.Tfsa, Recorded(RegisteredPlan.Tfsa));
            }
            for (var used = inputs.Today.Year + 1; used <= year; used++)
            {
                if (LimitsOf(inputs.Limits, used).Assumed)
                {
                    assumed.Add(used);
                }
            }
        }

        public decimal Fhsa => Math.Max(0m, Math.Min(_fhsa, _lifetime));
        public decimal Tfsa => Math.Max(0m, _tfsa);

        public void Take(RegisteredPlan plan, decimal amount)
        {
            if (plan == RegisteredPlan.Fhsa)
            {
                _fhsa -= amount;
                _lifetime -= amount;
            }
            else if (plan == RegisteredPlan.Tfsa)
            {
                _tfsa -= amount;
            }
        }

        private decimal Recorded(RegisteredPlan plan) =>
            held.Where(g => g.Plan == plan && g.Terms.StartDate.Year == _year).Sum(g => g.Contribution);
    }

    /// <param name="changed">A goal with another purchase date, to try.</param>
    /// <param name="extra">More for each deposit of one goal that is still to come, to try.</param>
    private static Dictionary<Guid, Draft> Simulate(PlannerInputs inputs, (Guid GoalId, DateOnly PurchaseDate)? changed = null,
        (Guid GoalId, decimal Amount)? extra = null)
    {
        DateOnly Purchase(SavingsGoal goal) => changed is { } other && other.GoalId == goal.Id ? other.PurchaseDate : goal.PurchaseDate;

        var drafts = inputs.Goals.ToDictionary(goal => goal.Id, _ => new Draft());
        var slots = new List<Slot>();
        foreach (var goal in inputs.Goals)
        {
            var draft = drafts[goal.Id];
            NeedRoom(inputs, goal, draft);
            AddHeld(inputs, goal, Purchase(goal), draft);
            slots.AddRange(Slots(inputs, goal, Purchase(goal), draft, extra is { } more && more.GoalId == goal.Id ? more.Amount : 0m));
        }

        var room = new RoomLeft(inputs, inputs.Goals.SelectMany(goal => inputs.Held[goal.Id]).ToList());
        foreach (var slot in slots.OrderBy(s => s.Date).ThenBy(s => Purchase(s.Goal)).ThenBy(s => s.Goal.Id))
        {
            var draft = drafts[slot.Goal.Id];
            var steps = new List<GoalPlanStep>();
            if (slot.Past)
            {
                // Money of a past deposit in the notice account: its plan is not known, so its interest counts as taxed.
                steps.Add(Planned(inputs, slot, slot.Amount, RegisteredPlan.None, inputs.Open, Purchase(slot.Goal), draft));
            }
            else
            {
                room.MoveTo(slot.Date.Year, draft.AssumedYears);
                var rest = slot.Amount;
                foreach (var (plan, account, left) in new[]
                         {
                             (RegisteredPlan.Fhsa, slot.Goal.FirstHome ? inputs.Fhsa : null, room.Fhsa),
                             (RegisteredPlan.Tfsa, inputs.Tfsa, room.Tfsa),
                             (RegisteredPlan.None, inputs.Open, decimal.MaxValue)
                         })
                {
                    var part = plan == RegisteredPlan.None ? rest : account is null ? 0m : Math.Min(rest, left);
                    if (part > 0m)
                    {
                        room.Take(plan, part);
                        rest -= part;
                        steps.Add(Planned(inputs, slot, part, plan, account, Purchase(slot.Goal), draft));
                    }
                }
                if (draft.NextSteps.Count == 0)
                {
                    draft.NextSteps = steps;
                }
            }
            draft.Steps.AddRange(steps);
            draft.Deposited += slot.Amount;
        }

        foreach (var draft in drafts.Values)
        {
            Total(inputs, draft);
        }
        return drafts;
    }

    private static void NeedRoom(PlannerInputs inputs, SavingsGoal goal, Draft draft)
    {
        var year = inputs.Today.Year;
        if (goal.FirstHome && inputs.Fhsa is { Room: null })
        {
            draft.Need("fhsaRoom", $"What is your FHSA contribution room for {year}? Enter it in the FHSA account.");
        }
        if (goal.FirstHome && inputs.Fhsa is { LifetimeRoom: null })
        {
            draft.Need("fhsaDeposits", $"How much did you deposit into an FHSA before {year}?");
        }
        if (inputs.Tfsa is { Room: null })
        {
            draft.Need("tfsaRoom", $"What is your TFSA contribution room for {year}? Enter it in the TFSA account.");
        }
    }

    /// <summary>The real GICs, with each payment in the notice account until the purchase.</summary>
    private static void AddHeld(PlannerInputs inputs, SavingsGoal goal, DateOnly purchase, Draft draft)
    {
        foreach (var gic in inputs.Held[goal.Id])
        {
            var payments = GicCalculator.Payments(gic.Terms);
            var value = 0m;
            foreach (var payment in payments)
            {
                var kept = payment.AtMaturity ? payment.Amount - gic.MovedOn : payment.Amount;
                value += WithNotice(inputs, goal, kept, payment.Date, purchase, draft);
            }
            value = Cents(value);
            draft.Deposited += gic.NewMoney;
            draft.Steps.Add(new GoalPlanStep
            {
                GicId = gic.Id,
                Date = gic.Terms.StartDate,
                Plan = gic.Plan,
                AccountId = gic.AccountId,
                AccountName = gic.AccountName,
                Issuer = gic.Issuer,
                Amount = gic.Terms.Principal,
                Rate = gic.Terms.Rate,
                MaturityDate = gic.Terms.MaturityDate,
                MaturityValue = payments[^1].Amount,
                ValueAtPurchase = value,
                Interest = value + gic.MovedOn - gic.Terms.Principal
            });
        }
    }

    /// <summary>The deposits that no real GIC used.</summary>
    private static List<Slot> Slots(PlannerInputs inputs, SavingsGoal goal, DateOnly purchase, Draft draft, decimal extra)
    {
        var days = new List<DateOnly>();
        for (var day = goal.FirstDepositDate; day < purchase; day = goal.FirstDepositDate.AddMonths(days.Count))
        {
            days.Add(day);
        }
        draft.Deposits = days.Count;

        var open = days.Select((_, i) => goal.MonthlyDeposit + (i == 0 ? goal.StartAmount : 0m)).ToList();
        var used = new bool[days.Count];
        foreach (var gic in inputs.Held[goal.Id].OrderBy(g => g.Terms.StartDate))
        {
            // The oldest deposit first. More money than the deposits up to that day is extra money.
            var money = gic.NewMoney;
            for (var i = 0; i < days.Count && money > 0m && (i == 0 || days[i] <= gic.Terms.StartDate.AddDays(EarlyDays)); i++)
            {
                var part = Math.Min(money, open[i]);
                open[i] -= part;
                money -= part;
                used[i] |= part > 0m;
            }
        }

        var deadline = Deadline(purchase, goal.BufferDays);
        var slots = new List<Slot>();
        for (var i = 0; i < days.Count; i++)
        {
            var end = i + 1 < days.Count ? days[i + 1] : purchase;
            if (end > inputs.Today)
            {
                var amount = open[i] + (used[i] ? 0m : extra);
                if (amount > 0m)
                {
                    // A deposit that is waiting is invested today.
                    slots.Add(new Slot(goal, days[i] < inputs.Today ? inputs.Today : days[i], amount, Past: false));
                }
            }
            else if (open[i] > 0m)
            {
                // A past deposit that had no time for a GIC is in the notice account. For another one, a GIC is missing.
                if (LongestTerm(days[i], deadline) is null)
                {
                    slots.Add(new Slot(goal, days[i], open[i], Past: true));
                }
                else
                {
                    draft.Unrecorded += open[i];
                }
            }
        }
        return slots;
    }

    private static GoalPlanStep Planned(PlannerInputs inputs, Slot slot, decimal amount, RegisteredPlan plan, PlanAccount? account,
        DateOnly purchase, Draft draft)
    {
        var term = LongestTerm(slot.Date, Deadline(purchase, slot.Goal.BufferDays));
        var rate = Rate(inputs, slot.Goal, term ?? GoalLimits.Notice, draft);
        var matures = term is { } months ? slot.Date.AddMonths(months) : slot.Date;
        var value = term is { } length ? MaturityValue(amount, rate, length) : amount;
        var atPurchase = Cents(WithNotice(inputs, slot.Goal, value, matures, purchase, draft));
        return new GoalPlanStep
        {
            Date = slot.Date,
            Plan = plan,
            AccountId = account?.Id,
            AccountName = account?.Name,
            Issuer = slot.Goal.Issuer,
            Amount = amount,
            TermMonths = term ?? GoalLimits.Notice,
            Rate = rate,
            MaturityDate = term is null ? null : matures,
            MaturityValue = value,
            ValueAtPurchase = atPurchase,
            Interest = atPurchase - amount
        };
    }

    /// <summary>The amount with the simple interest of the notice account up to the purchase.</summary>
    private static decimal WithNotice(PlannerInputs inputs, SavingsGoal goal, decimal amount, DateOnly from, DateOnly purchase, Draft draft)
    {
        var months = Months(from, purchase);
        return amount == 0m || months == 0m
            ? amount
            : amount * (1m + (Rate(inputs, goal, GoalLimits.Notice, draft) / 100m * months / 12m));
    }

    /// <summary>The rate of a term, or 0 with the missing value noted: then the plan stops.</summary>
    private static decimal Rate(PlannerInputs inputs, SavingsGoal goal, int term, Draft draft)
    {
        if (inputs.Rates.TryGetValue((IssuerKey(goal.Issuer), term), out var rate))
        {
            draft.Rates.TryAdd(term, rate);
            return rate.Rate;
        }
        draft.Need($"rate.{term}", $"What is the {goal.Issuer} rate for {TermName(term)}?");
        return 0m;
    }

    private static string TermName(int months) => months switch
    {
        GoalLimits.Notice => "the notice account",
        < 12 => $"a GIC of {months} months",
        12 => "a GIC of 1 year",
        _ => $"a GIC of {months / 12} years"
    };

    private static void Total(PlannerInputs inputs, Draft draft)
    {
        draft.Steps = draft.Steps.OrderBy(s => s.Date).ThenBy(s => s.GicId is null).ThenBy(s => s.Plan == RegisteredPlan.None).ThenByDescending(s => s.Plan).ToList();
        draft.BeforeTax = draft.Steps.Sum(s => s.ValueAtPurchase);
        draft.Interest = draft.Steps.Sum(s => s.Interest);
        draft.Taxable = draft.Steps.Where(s => s.Plan == RegisteredPlan.None).Sum(s => s.Interest);
        draft.Tax = draft.Taxable == 0m ? 0m : inputs.TaxRate is { } rate ? Cents(draft.Taxable * rate / 100m) : null;
        if (draft.Tax is null)
        {
            draft.Need("marginalTaxRate", "What is your marginal tax rate? Without it, there is no total after tax.", stops: false);
        }
    }

    private static decimal? ExtraDeposit(PlannerInputs inputs, SavingsGoal goal, decimal gap)
    {
        bool Reaches(decimal amount) =>
            Simulate(inputs, extra: (goal.Id, amount))[goal.Id] is { Stopped: false, AfterTax: { } after } && after >= goal.TargetAmount;

        // Interest is never negative, so one deposit of the whole gap is always sufficient.
        var (low, high) = (0m, decimal.Ceiling(gap));
        if (!Reaches(high))
        {
            return null;
        }
        while (high - low > 1m)
        {
            var middle = decimal.Floor((low + high) / 2m);
            (low, high) = Reaches(middle) ? (low, middle) : (middle, high);
        }
        return high;
    }

    private static DateOnly? LaterDate(PlannerInputs inputs, SavingsGoal goal)
    {
        for (var months = 1; months <= MaxDelayMonths; months++)
        {
            var date = goal.PurchaseDate.AddMonths(months);
            var draft = Simulate(inputs, changed: (goal.Id, date))[goal.Id];
            if (draft.Stopped)
            {
                return null;
            }
            if (draft.AfterTax >= goal.TargetAmount)
            {
                return date;
            }
        }
        return null;
    }

    private static List<GoalInsuranceGroup> Insurance(PlannerInputs inputs, SavingsGoal goal)
    {
        var drafts = Simulate(inputs);
        var limit = LimitsOf(inputs.Limits, inputs.Today.Year).Limits.DepositInsurance;
        var bonds = inputs.Goals.SelectMany(g => inputs.Held[g.Id]).Where(g => g.Kind == GicKind.Bond).Select(g => g.Id).ToHashSet();
        // A bond is not a deposit: the CDIC does not insure it.
        bool IsDeposit(GoalPlanStep step) => step.GicId is not { } id || !bonds.Contains(id);

        return drafts[goal.Id].Steps.Where(IsDeposit)
            .GroupBy(step => (Key: IssuerKey(step.Issuer), step.Plan))
            .Select(group =>
            {
                var amount = inputs.Others.Where(o => o.GoalId != goal.Id && o.IssuerKey == group.Key.Key && o.Plan == group.Key.Plan).Sum(o => o.MaturityValue);
                DateOnly? near = amount >= limit * NearLimit ? inputs.Today : null;
                foreach (var step in drafts.Values.SelectMany(draft => draft.Steps).Where(IsDeposit)
                             .Where(s => IssuerKey(s.Issuer) == group.Key.Key && s.Plan == group.Key.Plan && s.Date < goal.PurchaseDate)
                             .OrderBy(s => s.Date))
                {
                    amount += step.ValueAtPurchase;
                    near ??= amount >= limit * NearLimit ? step.Date : null;
                }
                return new GoalInsuranceGroup
                {
                    Issuer = Spaced(group.First().Issuer),
                    Plan = group.Key.Plan,
                    Amount = amount,
                    Limit = limit,
                    OverLimit = Math.Max(0m, amount - limit),
                    NearLimitOn = near
                };
            })
            .OrderByDescending(group => group.Amount).ToList();
    }

    private static List<GoalWarning> Warnings(PlannerInputs inputs, SavingsGoal goal, Draft draft, GoalPlan plan)
    {
        var warnings = new List<GoalWarning>();
        void Warn(string code, string message) => warnings.Add(new GoalWarning { Code = code, Message = message });

        if (plan.Rates.Where(r => r.Stale).MinBy(r => r.EffectiveDate) is { } oldest)
        {
            Warn("staleRates", $"The {goal.Issuer} rates are from {oldest.EffectiveDate:yyyy-MM-dd}, more than {GoalLimits.FreshDays} days ago. Check them before you buy a GIC.");
        }
        if (draft.Unrecorded > 0m)
        {
            Warn("unrecordedDeposits", $"Past deposits of {Money(draft.Unrecorded)} have no GIC, so the plan does not count them. Record the GICs that you bought.");
        }
        foreach (var group in plan.Insurance.Where(g => g.NearLimitOn is not null))
        {
            var category = group.Plan == RegisteredPlan.None ? "deposits outside a registered plan" : $"{group.Plan.ToString().ToUpperInvariant()} deposits";
            Warn("insurance", $"Your {category} at {group.Issuer} reach {Money(group.Amount)}. The insurance limit is {Money(group.Limit)}. " +
                              $"From {group.NearLimitOn:yyyy-MM-dd}, use another bank to stay below it.");
        }
        if (goal.FirstHome && inputs.Fhsa is null)
        {
            Warn("noAccount", "Hestia has no FHSA account, so the plan does not use an FHSA.");
        }
        if (inputs.Tfsa is null)
        {
            Warn("noAccount", "Hestia has no TFSA account, so the plan does not use a TFSA.");
        }
        if (inputs.Held[goal.Id].Any(g => g.Terms.MaturityDate > Deadline(goal.PurchaseDate, goal.BufferDays)))
        {
            Warn("buffer", $"A GIC of this goal matures less than {goal.BufferDays} business days before the purchase.");
        }
        return warnings;
    }

    private static List<string> Assumptions(PlannerInputs inputs, Draft draft)
    {
        var assumptions = new List<string> { "New GICs and the notice account keep the rates of today." };
        if (draft.Taxable > 0m)
        {
            assumptions.Add("The tax is an estimate at the end. The real tax is due each year.");
        }
        if (draft.AssumedYears.Count > 0 && (inputs.Tfsa is not null || inputs.Fhsa is not null))
        {
            var (limits, _) = LimitsOf(inputs.Limits, draft.AssumedYears.Min());
            assumptions.Add($"The limits from {draft.AssumedYears.Min()} on are not known. The plan uses the limits of {limits.Year}: " +
                            $"{Money(limits.Tfsa)} for the TFSA and {Money(limits.Fhsa)} for the FHSA.");
        }
        return assumptions;
    }

    public static GoalOutputDto ToOutput(SavingsGoal goal) => new()
    {
        Id = goal.Id,
        Name = goal.Name,
        TargetAmount = goal.TargetAmount,
        PurchaseDate = goal.PurchaseDate,
        MonthlyDeposit = goal.MonthlyDeposit,
        FirstDepositDate = goal.FirstDepositDate,
        StartAmount = goal.StartAmount,
        Issuer = goal.Issuer,
        BufferDays = goal.BufferDays,
        FirstHome = goal.FirstHome,
        Archived = goal.Archived
    };

    public static SavingsRateOutputDto ToOutput(SavingsRate rate, DateOnly today) => new()
    {
        Id = rate.Id,
        Issuer = rate.Issuer,
        TermMonths = rate.TermMonths,
        Rate = rate.Rate,
        EffectiveDate = rate.EffectiveDate,
        Source = rate.Source,
        Stale = today.DayNumber - rate.EffectiveDate.DayNumber > GoalLimits.FreshDays
    };

    private static string Money(decimal amount) => amount.ToString("$#,##0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static decimal Cents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
