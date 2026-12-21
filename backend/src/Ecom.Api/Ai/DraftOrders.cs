using System.Collections.Concurrent;

namespace Ecom.Api.Ai;

public sealed record DraftLine(Guid VariantId, int Quantity);
public sealed record DraftShipping(string Name, string Phone, string Address, string? Note);

/// <summary>
/// An order the assistant is putting together with the customer. It only ever lives in memory (a few minutes) and holds ids, not prices:
/// prices and stock are re-read from the catalogue every time it is shown or placed.
/// "Version" grows with every change; "ShownVersion" and "ShownTurn" say which version the customer was last shown and in which
/// message of the conversation, so an order can only be placed from a summary the customer has actually seen and answered.
/// </summary>
public sealed class DraftOrder
{
    private readonly object _gate = new();
    private List<DraftLine> _lines = new();
    private DraftShipping? _shipping;
    private int _placing;

    public Guid TenantId { get; }
    public Guid ConversationId { get; }
    public Guid UserId { get; }
    public DateTime UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }
    public int ShownVersion { get; private set; } = -1;
    public int ShownTurn { get; private set; } = -1;
    /// <summary>True when the items were taken from the customer's cart: once the order is placed they leave the cart (see CartService.RemoveOrderedAsync).</summary>
    public bool FromCart { get; private set; }

    public DraftOrder(Guid tenantId, Guid conversationId, Guid userId, DateTime nowUtc)
    {
        TenantId = tenantId;
        ConversationId = conversationId;
        UserId = userId;
        UpdatedAtUtc = nowUtc;
    }

    public sealed record Snapshot(IReadOnlyList<DraftLine> Lines, DraftShipping? Shipping, int Version, int ShownVersion, int ShownTurn);

    public Snapshot Take()
    {
        lock (_gate) return new Snapshot(_lines.ToList(), _shipping, Version, ShownVersion, ShownTurn);
    }

    /// <param name="fromCart">true when the lines are the customer's cart, false when they came from somewhere else (an earlier order); null keeps the flag, for a plain change.</param>
    public void SetLines(IEnumerable<DraftLine> lines, DateTime nowUtc, bool? fromCart = null)
    {
        lock (_gate)
        {
            _lines = lines.Where(l => l.Quantity > 0).ToList();
            if (fromCart is { } source) FromCart = source;
            Version++;
            UpdatedAtUtc = nowUtc;
        }
    }

    public void SetShipping(DraftShipping shipping, DateTime nowUtc)
    {
        lock (_gate)
        {
            _shipping = shipping;
            Version++;
            UpdatedAtUtc = nowUtc;
        }
    }

    /// <summary>Remembers that the customer was shown the given version in the given message of the conversation.</summary>
    public void MarkShown(int version, int turn, DateTime nowUtc)
    {
        lock (_gate)
        {
            ShownVersion = version;
            ShownTurn = turn;
            UpdatedAtUtc = nowUtc;
        }
    }

    /// <summary>True for exactly one caller until <see cref="EndPlacing"/>; stops two parallel requests from placing the same draft twice.</summary>
    public bool TryBeginPlacing() => Interlocked.CompareExchange(ref _placing, 1, 0) == 0;
    public void EndPlacing() => Interlocked.Exchange(ref _placing, 0);
}

/// <summary>One draft per conversation, kept in memory for a short time. Losing a draft (restart, another server) is harmless: the customer just re-states the order.</summary>
public sealed class DraftOrderStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private const int MaxDrafts = 5000;

    private readonly ConcurrentDictionary<(Guid Tenant, Guid Conversation), DraftOrder> _drafts = new();
    private readonly Func<DateTime> _clock;

    public DraftOrderStore() : this(() => DateTime.UtcNow) { }
    public DraftOrderStore(Func<DateTime> clock) => _clock = clock;

    public DraftOrder? Get(Guid tenantId, Guid conversationId, Guid userId)
    {
        if (!_drafts.TryGetValue((tenantId, conversationId), out var d)) return null;
        if (_clock() - d.UpdatedAtUtc > Lifetime) { _drafts.TryRemove((tenantId, conversationId), out _); return null; }
        return d.UserId == userId ? d : null;       // somebody else's conversation id never yields a draft
    }

    public DraftOrder GetOrCreate(Guid tenantId, Guid conversationId, Guid userId)
    {
        var existing = Get(tenantId, conversationId, userId);
        if (existing is not null) return existing;
        if (_drafts.Count >= MaxDrafts) Sweep();
        var fresh = new DraftOrder(tenantId, conversationId, userId, _clock());
        _drafts[(tenantId, conversationId)] = fresh;
        return fresh;
    }

    public void Remove(Guid tenantId, Guid conversationId) => _drafts.TryRemove((tenantId, conversationId), out _);

    public int Count => _drafts.Count;

    private void Sweep()
    {
        var now = _clock();
        foreach (var (key, draft) in _drafts)
            if (now - draft.UpdatedAtUtc > Lifetime) _drafts.TryRemove(key, out _);
        // Still full (a burst of conversations): drop the oldest quarter rather than refuse customers.
        if (_drafts.Count >= MaxDrafts)
            foreach (var (key, _) in _drafts.OrderBy(d => d.Value.UpdatedAtUtc).Take(MaxDrafts / 4))
                _drafts.TryRemove(key, out _);
    }
}
