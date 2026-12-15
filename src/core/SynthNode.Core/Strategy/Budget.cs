namespace SynthNode.Core.Strategy;

public enum BudgetRejection
{
    None,
    NoTelemetry,
    StaleTelemetry,
    SpendingDisabled,
    ModuleNotPermitted,
    InvalidAmount,
    ExceedsModuleLimit,
    ExceedsModuleOutstanding,
    InsufficientFunds,
    UnknownCommitment,
}

/// <summary>
/// Money promised to a pending operation. A settled commitment (the operation ran) stays counted until
/// money telemetry newer than <see cref="SettledAt"/> arrives, because only that telemetry reflects the spend.
/// </summary>
public sealed record FinancialCommitment(string Id, string ModuleId, string Purpose, double Amount, string? ObjectiveId, DateTimeOffset CreatedAt, double? SettledAt = null);

/// <summary>The money picture: game-reported money, what is reserved or committed, and what is left.</summary>
public sealed record BudgetView(
    double? Actual,
    double MinimumReserve,
    double ObjectiveReserves,
    double PendingCommitments,
    double Discretionary,
    bool Fresh,
    int OpenCommitments)
{
    public double Reserved => MinimumReserve + ObjectiveReserves;
}

public sealed record BudgetDecision(bool Approved, BudgetRejection Rejection, string Reason, string? CommitmentId, BudgetView View);

/// <summary>
/// Coordinates money across modules so that no module treats all player money as its own. Bitburner's
/// reported money stays authoritative: every view starts from the latest observation, and a spending
/// operation must call <see cref="Revalidate"/> immediately before it executes. No module in this version
/// spends money; the manager is exercised with non-mutating requests.
/// </summary>
public sealed class BudgetManager
{
    private readonly Dictionary<string, FinancialCommitment> _commitments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _objectiveReserves = new(StringComparer.Ordinal);
    private double? _money;
    private double _observedAt;
    private bool _fresh;
    private long _next;

    public BudgetPolicy Policy { get; set; } = new();

    public IReadOnlyCollection<FinancialCommitment> Commitments => _commitments.Values.ToList();

    /// <summary>Record game-reported money. Settled commitments older than this observation are already reflected in it.</summary>
    public void Observe(double money, double observedAtGameMs, bool fresh)
    {
        _money = money;
        _observedAt = observedAtGameMs;
        _fresh = fresh;
        foreach (var c in _commitments.Values.Where(c => c.SettledAt is { } s && s < observedAtGameMs).ToList()) _commitments.Remove(c.Id);
    }

    public void MarkStale() => _fresh = false;

    public void SetObjectiveReserves(IEnumerable<(string ObjectiveId, double Amount)> reserves)
    {
        _objectiveReserves.Clear();
        foreach (var (id, amount) in reserves)
            if (amount > 0) _objectiveReserves[id] = _objectiveReserves.GetValueOrDefault(id) + amount;
    }

    public BudgetView View() => Compute(null);

    private BudgetView Compute(string? excludeCommitment)
    {
        var objectiveReserves = _objectiveReserves.Values.Sum();
        var pending = _commitments.Values.Where(c => c.Id != excludeCommitment).Sum(c => c.Amount);
        var outside = OutsideReserves(excludeCommitment);
        var discretionary = _money is { } m ? Math.Max(0, m - Policy.MinimumReserve - objectiveReserves - outside) : 0;
        return new BudgetView(_money, Policy.MinimumReserve, objectiveReserves, pending, discretionary, _fresh && _money is not null, _commitments.Count);
    }

    /// <summary>Commitments not covered by their objective's reserve. A commitment made for an objective draws
    /// from that reserve first, so it is not counted twice.</summary>
    private double OutsideReserves(string? excludeCommitment)
    {
        var remaining = new Dictionary<string, double>(_objectiveReserves, StringComparer.Ordinal);
        double outside = 0;
        foreach (var c in _commitments.Values.Where(c => c.Id != excludeCommitment).OrderBy(c => c.CreatedAt))
        {
            var drawn = c.ObjectiveId is not null && remaining.TryGetValue(c.ObjectiveId, out var r) ? Math.Min(r, c.Amount) : 0;
            if (drawn > 0) remaining[c.ObjectiveId!] = remaining[c.ObjectiveId!] - drawn;
            outside += c.Amount - drawn;
        }
        return outside;
    }

    private double ObjectiveRemaining(string? objectiveId, string? excludeCommitment)
    {
        if (objectiveId is null || !_objectiveReserves.TryGetValue(objectiveId, out var reserve)) return 0;
        var used = _commitments.Values.Where(c => c.Id != excludeCommitment && c.ObjectiveId == objectiveId).Sum(c => c.Amount);
        return Math.Max(0, reserve - used);
    }

    /// <summary>
    /// Ask to commit <paramref name="amount"/> for a module's operation. Approval creates a pending commitment;
    /// it does not move money in the game.
    /// </summary>
    public BudgetDecision Authorize(string moduleId, double amount, string purpose, DateTimeOffset now, string? objectiveId = null)
    {
        var check = Check(moduleId, amount, objectiveId, null);
        if (check is not null) return check;
        var c = new FinancialCommitment($"c{++_next}", moduleId, purpose, amount, objectiveId, now);
        _commitments[c.Id] = c;
        return new BudgetDecision(true, BudgetRejection.None, $"{Fmt.Money(amount)} committed for {purpose}.", c.Id, View());
    }

    /// <summary>Check a commitment again with the latest telemetry, immediately before the operation executes.</summary>
    public BudgetDecision Revalidate(string commitmentId)
    {
        if (!_commitments.TryGetValue(commitmentId, out var c))
            return new BudgetDecision(false, BudgetRejection.UnknownCommitment, "The commitment no longer exists (released or expired).", null, View());
        var check = Check(c.ModuleId, c.Amount, c.ObjectiveId, c.Id);
        if (check is not null)
        {
            _commitments.Remove(c.Id);
            return check with { CommitmentId = c.Id };
        }
        return new BudgetDecision(true, BudgetRejection.None, "Still affordable.", c.Id, View());
    }

    /// <summary>The operation executed at game time <paramref name="gameMs"/>.</summary>
    public void Settle(string commitmentId, double gameMs)
    {
        if (_commitments.TryGetValue(commitmentId, out var c)) _commitments[commitmentId] = c with { SettledAt = gameMs };
    }

    public void Release(string commitmentId) => _commitments.Remove(commitmentId);

    /// <summary>Pending commitments are invalid once the runtime connection is lost.</summary>
    public void ReleaseAll() => _commitments.Clear();

    private BudgetDecision? Check(string moduleId, double amount, string? objectiveId, string? excludeCommitment)
    {
        BudgetDecision Reject(BudgetRejection r, string why) => new(false, r, why, null, Compute(excludeCommitment));
        if (!(amount > 0) || double.IsInfinity(amount)) return Reject(BudgetRejection.InvalidAmount, "The amount must be above 0.");
        if (!Policy.AllowAutomatedSpending) return Reject(BudgetRejection.SpendingDisabled, "Automated spending is switched off in the financial settings.");
        var mp = Policy.For(moduleId);
        if (!mp.AllowSpending) return Reject(BudgetRejection.ModuleNotPermitted, $"Module '{moduleId}' is not permitted to spend money.");
        if (mp.MaxPerRequest is { } max && amount > max) return Reject(BudgetRejection.ExceedsModuleLimit, $"{Fmt.Money(amount)} exceeds the module's limit of {Fmt.Money(max)} per operation.");
        var outstanding = _commitments.Values.Where(c => c.Id != excludeCommitment && c.ModuleId == moduleId).Sum(c => c.Amount);
        if (mp.MaxOutstanding is { } maxOut && outstanding + amount > maxOut)
            return Reject(BudgetRejection.ExceedsModuleOutstanding, $"The module already has {Fmt.Money(outstanding)} committed; its limit is {Fmt.Money(maxOut)}.");
        if (_money is null) return Reject(BudgetRejection.NoTelemetry, "No money telemetry yet.");
        if (!_fresh) return Reject(BudgetRejection.StaleTelemetry, "Money telemetry is stale; the game's current money is unknown.");
        var view = Compute(excludeCommitment);
        // An objective's reserve earmarks money the player already has; it never adds purchasing power. So the
        // unclamped headroom (money − minimum reserve − all objective reserves − commitments outside reserves)
        // is credited with this objective's unused reserve, and the result can never exceed actual cash minus
        // the minimum reserve, other objectives' reserves and other commitments.
        var headroom = view.Actual!.Value - Policy.MinimumReserve - view.ObjectiveReserves - OutsideReserves(excludeCommitment);
        var available = Math.Max(0, headroom + ObjectiveRemaining(objectiveId, excludeCommitment));
        if (amount > available)
            return Reject(BudgetRejection.InsufficientFunds,
                $"{Fmt.Money(amount)} exceeds the available {Fmt.Money(available)} (money {Fmt.Money(view.Actual)}, reserved {Fmt.Money(view.Reserved)}, committed {Fmt.Money(view.PendingCommitments)}).");
        return null;
    }
}
