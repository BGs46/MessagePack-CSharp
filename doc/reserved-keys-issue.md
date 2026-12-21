<!--
Draft for a GitHub issue on Cysharp/MessagePack-CSharp, following its Feature_request template.
Title:
  Proposal: reserve removed member and union keys to prevent unsafe key reuse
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

Today the only protection is convention, or keeping a dummy member around so the key stays taken.

#### Describe the solution you'd like

Protobuf-style key reservations, checked at compile time by the analyzer and at runtime by the dynamic resolvers:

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
```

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
```

Behavior:

- **No change to the wire format or to serialization.** Reservations only add validation. Reserved int-key positions are written as `nil`, exactly as unused positions are today.
- **Compile time:**
  - `MsgPack019` (error): a member key or union key reuses a reserved key, including one reserved on a base class.
  - `MsgPack020` (warning): the reservation probably doesn't do what was intended. This covers a key reserved twice, a key type that doesn't match the type's mode, `[ReservedUnionKey]` without any `[Union]`, and `[ReservedKey]` on a union base that declares no keyed members of its own. That last case comes with a code fix to `[ReservedUnionKey]`.
- **Runtime:** `DynamicObjectResolver` and `DynamicUnionResolver` throw when they build a formatter that reuses a reserved key. This covers projects where the analyzer doesn't run (VB, F#, suppressed warnings) and every key path: `[Key]`, `keyAsPropertyName`, `[DataMember]`, and contractless names.
- **Messages name the key space** ("member key 3", "union key 1"). An abstract union base class can have both kinds of key, so this matters.
- **Classes and structs only for `[ReservedKey]`.** Member keys never belong to interfaces. Also, at runtime, attributes on an interface aren't visible on implementing classes, so the analyzer and the runtime check would disagree.

Out of scope: detecting at runtime that stored data still contains values under reserved keys, and changing the current behavior where an unknown union key deserializes as `null`.

#### Describe alternatives you've considered

- **Keeping a dummy member** such as `[Key(3)] [Obsolete] public int LoyaltyPoints_Removed { get; set; }`. This works today, because duplicate keys are already an error. But the old value keeps being read and written, the type must stay compatible, it clutters the API, and nothing explains why it must stay, so it tends to get deleted during cleanup.
- **A runtime hook for deprecated members**, a project-level callback that runs when stored data still contains a removed member. It gives visibility, but needs new options API and changes to generated code, and it isn't needed to prevent the conflict. It could be added on top of `[ReservedKey]` later.
- **A checked-in contract baseline**, similar to `PublicAPI.Shipped.txt`, so the analyzer can catch members deleted without a reservation and keys whose type changed. That's more complete but much bigger; it could be a follow-up.

#### Additional context

Questions:

1. Are `ReservedKey` and `ReservedUnionKey` acceptable names?
2. Should reuse get new IDs (`MsgPack019`/`MsgPack020`), or be another descriptor under `MsgPack005` like `KeysMustBeUnique`? Separate IDs would get their own docs page and could be suppressed separately.
3. Which version should this target, given that 4.0 is in release candidate?
4. Should contractless types honor `[ReservedKey]`? It comes for free on the runtime path, because every key path goes through the same check.

I'd like to implement this: attributes, runtime checks, analyzer and code fix, tests, and docs. A detailed implementation plan that points at the code that changes is here: https://github.com/BGs46/MessagePack-CSharp/blob/claude/custom-callbacks-understanding-by11id/doc/reserved-keys-plan.md
