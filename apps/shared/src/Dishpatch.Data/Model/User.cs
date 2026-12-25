namespace Dishpatch.Data.Model;

/// <summary>Someone who has signed in. The role is in the token, not here.</summary>
public sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The token's "sub".</summary>
    public required string Subject { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>The restaurant a member of staff works for.</summary>
    public Guid? RestaurantId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
