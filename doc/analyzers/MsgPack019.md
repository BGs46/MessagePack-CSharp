# MsgPack019 Reserved keys must not be reused

When a member, a union subtype or an enum member is removed, data that was serialized earlier may still contain it.
The `[ReservedKey]`, `[ReservedUnionKey]` and `[ReservedEnumValue]` attributes reserve what identified it, so that old data is never deserialized as something unrelated.
This diagnostic is reported when a reservation is violated.

[Learn more about reserved keys](../../README.md#reserved-keys-safe-member-removal).

## Examples of patterns that are flagged by this analyzer

A member uses a reserved key:

```cs
[MessagePackObject]
[ReservedKey(3, Reason = "int LoyaltyPoints - moved to Loyalty service, 2026-12")]
public class CustomerProfile
{
    [Key(0)]
    public string Name { get; set; }

    [Key(3)]
    public int ReferralCount { get; set; } // Diagnostic reported here
}
```

A reservation also applies to derived types:

```cs
[MessagePackObject]
[ReservedKey(1)]
public class EntityBase
{
    [Key(0)]
    public Guid Id { get; set; }
}

[MessagePackObject]
public class Invoice : EntityBase
{
    [Key(1)]
    public decimal Total { get; set; } // Diagnostic reported here
}
```

When names of members are used as keys, the name of a member may be reserved. This includes types without any attribute, because they can be serialized by a contractless resolver:

```cs
[MessagePackObject(keyAsPropertyName: true)]
[ReservedKey("Phone")]
public class Contact
{
    public string Phone { get; set; } // Diagnostic reported here
}

[ReservedKey("Fax")]
public class LegacyContact
{
    public string Fax { get; set; } // Diagnostic reported here
}
```

A union subtype uses a reserved key:

```cs
[Union(0, typeof(OrderPlaced))]
[Union(1, typeof(OrderRefunded))] // Diagnostic reported here
[ReservedUnionKey(1, Reason = "OrderCancelled - replaced by OrderClosed, 2026-12")]
public interface IOrderEvent { }
```

An enum member uses a reserved value or a reserved name:

```cs
[ReservedEnumValue(3, "Cancelled")]
public enum OrderStatus
{
    Placed = 0,
    Refunded = 3, // Diagnostic reported here
    Cancelled = 7, // Diagnostic reported here
}

[Flags]
[ReservedEnumValue(4)]
public enum Permissions
{
    Read = 1,
    Write = 2,
    All = 7, // Diagnostic reported here, because it contains the reserved bit
}
```

## Typical fix

Use a key, value or name that was never used before:

```cs
[MessagePackObject]
[ReservedKey(3, Reason = "int LoyaltyPoints - moved to Loyalty service, 2026-12")]
public class CustomerProfile
{
    [Key(0)]
    public string Name { get; set; }

    [Key(4)]
    public int ReferralCount { get; set; }
}
```

If the diagnostic is reported on a member that you intended to remove, remove it.

Do not remove the reservation, unless you are certain that no data exists that was serialized with the original member.
