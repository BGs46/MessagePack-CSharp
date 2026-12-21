<!--
Draft for a GitHub issue on Cysharp/MessagePack-CSharp, following its Feature_request template.
Title:
  Proposal: reserve removed member keys, union keys and enum values to prevent unsafe reuse
Paste everything below the line as the issue body.
-->

---

#### Is your feature request related to a problem? Please describe.

When MessagePack is used for durable storage, removing a member from a `[MessagePackObject]` leaves its value in every record that's already stored. Nothing prevents a later change from giving the same key to a new, unrelated member, and old records are then read into it.

Here's what happens today when key 1 is reused for `int NewCounter` and older records are read. The results are the same with `DynamicObjectResolver` and with the source generator (tested at commit `c633b45`):

| Old record at key 1 | On the wire | Result |
|---|---|---|
| Key 1 was never used | `[1,null,3]` | Throws `Unexpected msgpack code 192 (nil) encountered` |
| `string? Old = null` | `[1,null,3]` | Throws, same error |
| `string? Old = "x"` | `[1,"x",3]` | Throws `Unexpected msgpack code 161 (fixstr)` |
| `int Old = 5` | `[1,5,3]` | **No error: `NewCounter = 5`, read from unrelated old data** |

Unions have the same problem. If `[Union(1, typeof(OrderCancelled))]` is removed and key 1 is later reused for `OrderRefunded`, an old cancellation (`[1,[7]]`) deserializes as `OrderRefunded { OrderId = 7 }` on both code paths.

Enums are affected too. By default an enum is written as its number. If `OrderStatus.Cancelled = 3` is removed and 3 is later reused for `Refunded`, old cancellations read as `Refunded` with the standard resolver, `DynamicEnumResolver` and the source generator alike. With `DynamicEnumAsStringResolver` the name is written instead, so a new member that reuses the name `Cancelled` picks up the old values.

Today the only protection is convention, or keeping a dummy member around so the key stays taken.

#### Describe the solution you'd like

Protobuf-style reservations, checked at compile time by the analyzer and at runtime by the dynamic resolvers and enum formatters:

```csharp
// MessagePack.Annotations
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = true)]
public sealed class ReservedKeyAttribute : Attribute
{
    public ReservedKeyAttribute(int key) { }
    public ReservedKeyAttribute(string key) { }
    public int? IntKey { get; }
    public string? StringKey { get; }
    public string? Reason { get; set; }
}

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ReservedUnionKeyAttribute : Attribute
{
    public ReservedUnionKeyAttribute(int key) { }
    public int Key { get; }
    public string? Reason { get; set; }
}

[AttributeUsage(AttributeTargets.Enum, AllowMultiple = true, Inherited = false)]
public sealed class ReservedEnumValueAttribute : Attribute
{
    public ReservedEnumValueAttribute(long value) { }
    public ReservedEnumValueAttribute(string name) { }
    public ReservedEnumValueAttribute(long value, string name) { }
    public long? Value { get; }
    public string? Name { get; }
    public string? Reason { get; set; }
}
```

This mirrors protobuf, where removed fields are reserved by number or by name and the compiler rejects any later use of them:

```proto
message CustomerProfile {
  reserved 2, 3;
  reserved "phone", "loyalty_points";
}
```

Int keys correspond to protobuf field numbers and string keys to field names, which is why `ReservedKeyAttribute` accepts both. Protobuf enums support the same `reserved` statement for values and names, which `ReservedEnumValueAttribute` mirrors.

Usage:

```csharp
[MessagePackObject]
[ReservedKey(2, Reason = "string? Phone - moved to Contacts (key 5), 2026-12")]
[ReservedKey(3, Reason = "int LoyaltyPoints - moved to Loyalty service, 2026-12")]
public class CustomerProfile
{
    [Key(0)] public Guid Id { get; set; }
    [Key(1)] public string Name { get; set; }
    [Key(4)] public DateTime CreatedAt { get; set; }
    [Key(5)] public List<ContactInfo> Contacts { get; set; } = new();

    [Key(3)] public int ReferralCount { get; set; }
    // error MsgPack019: Member key 3 is reserved on 'CustomerProfile'
    //   (int LoyaltyPoints - moved to Loyalty service, 2026-12).
}

[Union(0, typeof(OrderPlaced))]
[ReservedUnionKey(1, Reason = "OrderCancelled - replaced by OrderClosed, 2026-12")]
[Union(2, typeof(OrderClosed))]
public interface IOrderEvent { }

[ReservedEnumValue(3, "Cancelled", Reason = "Cancelled - replaced by OrderClosed, 2026-12")]
public enum OrderStatus
{
    Placed = 0,
    Shipped = 1,
    Delivered = 2,

    Refunded = 3,
    // error MsgPack019: Enum value 3 is reserved on 'OrderStatus'
    //   (Cancelled - replaced by OrderClosed, 2026-12).
}
```

Behavior:

- **No change to the wire format or to serialization.** Reservations only add validation. Reserved int-key positions are written as `nil`, exactly as unused positions are today.
- **Compile time:**
  - `MsgPack019` (error): a member key, union key, enum value or enum name reuses a reservation, including a key reserved on a base class.
  - `MsgPack020` (warning): the reservation probably doesn't do what was intended. This covers:
    - something reserved twice,
    - a key type that doesn't match the type's mode,
    - `[ReservedUnionKey]` without any `[Union]`,
    - `[ReservedKey]` on a union base that declares no keyed members of its own, with a code fix to `[ReservedUnionKey]`,
    - an enum value outside the underlying type's range,
    - an enum name that matches a member only when case is ignored.
- **Runtime:** `DynamicObjectResolver` and `DynamicUnionResolver` throw when they build a formatter that reuses a reserved key. The runtime enum formatters (`GenericEnumFormatter`, `DynamicEnumResolver` and the enum-as-string formatter) do the same for enum values and names. This covers projects where the analyzer doesn't run (VB, F#, suppressed warnings) and every key path: `[Key]`, `keyAsPropertyName`, `[DataMember]`, and contractless names.
- **Enum values and names are both checked, whichever mode is used.** Reusing a name is harmless in number mode, and reusing a number is harmless in name mode. But the analyzer can't know which resolver the stored data was written with, so the recommended form reserves both: `[ReservedEnumValue(3, "Cancelled")]`. A reserved name also matches `[EnumMember(Value = …)]` text. In a `[Flags]` enum, a member also conflicts when it contains all the bits of a reserved value.
- **Contractless types are supported.** On a type without `[MessagePackObject]` that's serialized by `ContractlessStandardResolver`, keys are member names, so `[ReservedKey("Fax")]` reserves the name `Fax`. The analyzer checks public member names. The runtime check also covers private members when the `AllowPrivate` contractless resolver is used.
- **Messages name the key space** ("member key 3", "union key 1", "enum value 3"). An abstract union base class can have both member keys and union keys, so this matters.
- **Classes and structs only for `[ReservedKey]`.** Member keys never belong to interfaces. Also, at runtime, attributes on an interface aren't visible on implementing classes, so the analyzer and the runtime check would disagree.

Out of scope: detecting at runtime that stored data still contains reserved values, and changing how removed entries are read today (an unknown union key deserializes as `null`, and an unknown enum name throws in name mode).

#### Additional context

Questions:

1. Are `ReservedKey`, `ReservedUnionKey` and `ReservedEnumValue` acceptable names?
2. Should reuse get new IDs (`MsgPack019`/`MsgPack020`), or be another descriptor under `MsgPack005` like `KeysMustBeUnique`? Separate IDs would get their own docs page and could be suppressed separately.
3. Which version should this target, given that 4.0 is in release candidate?

I'd like to implement this.
