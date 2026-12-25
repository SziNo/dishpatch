namespace Dishpatch.Data.Model;

public enum SettlementAction
{
    /// <summary>The restaurant took the order: the reserved money is taken.</summary>
    Capture,

    /// <summary>The restaurant said no: the money is given back.</summary>
    Refund,
}

/// <summary>What is still to be done with a payment. Its own table, so the order does not wait for the provider.</summary>
public sealed class PaymentSettlement
{
    public Guid OrderId { get; set; }

    public SettlementAction Action { get; set; }

    /// <summary>Null when it is done.</summary>
    public DateTimeOffset? NextTryAt { get; set; }

    public int Attempts { get; set; }

    public string? TraceParent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
