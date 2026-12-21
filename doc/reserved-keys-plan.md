# Reserved keys: proposal and implementation plan

- **Status:** Draft, not yet proposed upstream
- **Branch:** `claude/custom-callbacks-understanding-by11id`
- **Code references:** line numbers are as of commit `c633b45` and will drift

## Problem

Teams use MessagePack for durable storage. When a member is removed from a `[MessagePackObject]`, records that are already stored still contain its value. Nothing stops a later change from giving the same key to a new, unrelated member. Old records are then read into the new member.

We checked what happens today when key 1 is reused for `int NewCounter` and older records are read. The runtime IL path (`DynamicObjectResolver`) and the source generator behaved the same:

| Old record at key 1 | On the wire | Result |
|---|---|---|
| Key 1 was never used (an empty position) | `[1,null,3]` | Throws: `Unexpected msgpack code 192 (nil) encountered` |
| `string? Old = null` | `[1,null,3]` | Throws: same error |
| `string? Old = "x"` | `[1,"x",3]` | Throws: `Unexpected msgpack code 161 (fixstr)` |
| `int Old = 5` | `[1,5,3]` | **No error: `NewCounter = 5`, read from unrelated old data** |

The last row is the worst outcome: wrong data with no error.

## Decision

Implement **key reservation only**. A removed member's key is reserved permanently, and reusing it is a compile-time error, with a runtime check as a fallback. Protobuf's `reserved` works the same way.

Keeping a reservation costs nothing, so a key never needs to be freed. Teams never need to find out whether a key is still used in stored data before reusing it, because the answer is always "don't reuse it".

### What reservation does not cover (out of scope for v1)

- **Seeing leftover data.** This means detecting at runtime that stored records still contain a value under a reserved key. It's only needed for recovering values before a re-save drops them (the library keeps no unknown data), proving a purge, or finding services that still write the old contract. If needed later, it can be added on top of `[ReservedKey]` without changing the API.
- **Forgetting to reserve.** The protection only exists if someone adds the attribute when deleting a member. Closing this needs a checked-in contract baseline file, similar to `PublicAPI.Shipped.txt`.
- **Changing an existing key's type, or adding a non-nullable member at a position that used to be empty.** A contract baseline would also catch these.

## Proposed API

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

- **Two attributes:** an abstract union base class can also declare keyed members that its subtypes share. On such a class, `[ReservedKey(0)]` would be ambiguous: it could mean member key 0 or union key 0.
- **`Inherited = true` on `ReservedKeyAttribute`:** all types in a class hierarchy share one key space, so a reservation on a base class applies to every derived type. The base class doesn't need `[MessagePackObject]`: a plain abstract base already contributes its keyed members to derived types (verified on both code paths), so it's a natural place for shared reservations.
- **No interfaces for `ReservedKeyAttribute`:** member keys belong to classes and structs, never to interfaces. Allowing interfaces would also make the two code paths disagree: at runtime, attributes on an interface aren't visible on implementing classes even with `inherit: true` (verified), while the analyzer can see them easily. Limiting the targets to `Class | Struct` turns a misplaced reservation into a compile error (`CS0592`) instead of one that silently does nothing. Allowing more targets later is non-breaking, so starting narrow is the safe direction. To share reservations across types, use a common base class.
- **`Inherited = false` on `ReservedUnionKeyAttribute`:** this matches `UnionAttribute`.
- **`Reason` convention:** record the old type and name, where the data went, and the date. Once the member is deleted, this is the only record of it.

## Examples

### Int-key contract

v1:

```csharp
[MessagePackObject]
public class CustomerProfile
{
    [Key(0)] public Guid Id { get; set; }
    [Key(1)] public string Name { get; set; }
    [Key(2)] public string? Phone { get; set; }
    [Key(3)] public int LoyaltyPoints { get; set; }
    [Key(4)] public DateTime CreatedAt { get; set; }
}
```

v2: delete the members and reserve their keys in the same change.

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
}
```

On the wire nothing changes compared with today. Output from the current library:

```
v1 writes : ["1111…","Ann","555-0100",120,"2025-01-02T00:00:00Z"]
v2 reads  : Name=Ann, Contacts=0          (keys 2 and 3 are skipped)
v2 writes : ["1111…","Ann",null,null,"2025-01-02T00:00:00Z",[]]
```

v3, the mistake reservation catches:

```csharp
[Key(3)] public int ReferralCount { get; set; }
// error MsgPack019: Member key 3 is reserved on 'CustomerProfile'
//   (int LoyaltyPoints - moved to Loyalty service, 2026-12).
```

The same error fires if `[ReservedKey(3)]` is added but `LoyaltyPoints` isn't deleted. The rule is simply that no member may use a reserved key.

### String keys

```csharp
[MessagePackObject]
[ReservedKey("email", Reason = "replaced by 'contacts'")]
public class UserSettings
{
    [Key("theme")] public string Theme { get; set; }
    [Key("email")] public string Email { get; set; }   // error MsgPack019
}

[MessagePackObject(keyAsPropertyName: true)]
[ReservedKey("Phone")]
public class Contact
{
    public string Phone { get; set; }   // error MsgPack019: the property name is the key
}
```

### Contractless types

Types without `[MessagePackObject]` that are serialized by `ContractlessStandardResolver` are supported. The contractless resolvers use member names as string keys, so a reservation is a member name:

```csharp
[ReservedKey("Fax", Reason = "string Fax - removed, 2026-12")]
public class LegacyContact
{
    public string Name { get; set; }
    public string Fax { get; set; }   // error MsgPack019: member key "Fax" is reserved on 'LegacyContact'
}
```

- The analyzer checks public member names, because it can't know which resolver will be used.
- The runtime check also covers private members when `DynamicContractlessObjectResolverAllowPrivate` is used.
- A member that hides another with `new` is serialized under a qualified key (`Declaring.Type.Name`). A reservation matches the exact key string.

### Inheritance

```csharp
[MessagePackObject]
[ReservedKey(1, Reason = "Guid TenantId - removed, 2026-06")]
public abstract class EntityBase
{
    [Key(0)] public Guid Id { get; set; }
}

[MessagePackObject]
public class Invoice : EntityBase
{
    [Key(1)] public decimal Total { get; set; }   // error MsgPack019: member key 1 is reserved on 'EntityBase'
}
```

### Unions

```csharp
[Union(0, typeof(OrderPlaced))]
[ReservedUnionKey(1, Reason = "OrderCancelled - replaced by OrderClosed, 2026-12")]
[Union(2, typeof(OrderClosed))]
public interface IOrderEvent { }

// Later:
[Union(1, typeof(OrderRefunded))]   // error MsgPack019: union key 1 is reserved on 'IOrderEvent'
```

Today, an old `OrderCancelled` event (`[1,[7]]`) read with the v2 types comes back as `null`, with no error. Reserving the key prevents old cancellations from loading as refunds, but it doesn't change the `null`. The docs must call this out.

### Abstract union base classes: two key spaces on one type

A union base that's an abstract class can have two separate key spaces: union keys, which choose the subtype, and member keys, which its subtypes share. Both work today on both code paths:

```csharp
[Union(0, typeof(Circle))]
[MessagePackObject]
public abstract class ShapeBase { [Key(0)] public int Id { get; set; } }

[MessagePackObject]
public class Circle : ShapeBase { [Key(1)] public int Radius { get; set; } }

// On the wire: [0,[7,2]]  (outer 0 = union key, inner [7,2] = member keys 0 and 1)
```

Both attributes are legal on this class, and they mean different things. This is the easiest mistake to make with the feature:

```csharp
[Union(0, typeof(Circle))]
[Union(2, typeof(Square))]
[ReservedKey(1)]   // Meant: union key 1 (a removed subtype).
                   // Actually: member key 1 is now reserved for every subtype,
                   // and union key 1 is still unprotected.
public abstract class ShapeBase { }
// warning MsgPack020: [ReservedKey] on union base 'ShapeBase' reserves member key 1 for its
//   subtypes, not union key 1. Did you mean [ReservedUnionKey(1)]?
```

On an interface this mix-up can't happen, because `[ReservedKey]` is a compile error there. On abstract classes it's handled in three ways:

- Every message names the key space: "member key 1" or "union key 1".
- `MsgPack020` warns when `[ReservedKey]` is on a union base that declares no keyed members of its own. In that case a member-key reservation is almost certainly a mistake. When the base does declare keyed members, as in the first snippet, a member-key reservation is plausible, so there's no warning.
- A code fix changes `[ReservedKey(n)]` to `[ReservedUnionKey(n)]`, keeping `Reason`.

### Runtime check for projects without the analyzer

The analyzers only run on C# (`[DiagnosticAnalyzer(LanguageNames.CSharp)]`), and their warnings can be suppressed. For VB, F# or suppressed projects, `DynamicObjectResolver` rejects a reused key when it builds the formatter:

```
MessagePackDynamicObjectResolverException: Member key 3 used by 'CustomerProfile.ReferralCount'
is reserved by [ReservedKey(3)] on 'CustomerProfile' (int LoyaltyPoints - moved to Loyalty service, 2026-12).

MessagePackDynamicUnionResolverException: Union key 1 used by [Union(1, typeof(OrderRefunded))]
is reserved by [ReservedUnionKey(1)] on 'IOrderEvent' (OrderCancelled - replaced by OrderClosed, 2026-12).
```

## Diagnostics

| ID | Severity | Meaning |
|---|---|---|
| `MsgPack019` | Error | A member key or union key reuses a reserved key, including one reserved on a base type. The message names the key space ("member key 3" or "union key 1"). |
| `MsgPack020` | Warning | The reservation probably doesn't do what was intended. See the list below. |

`MsgPack020` covers these cases:

- The same key is reserved twice on one type.
- The key type doesn't match the type's mode, such as an int reservation on a string-key type.
- `[ReservedUnionKey]` is on a type without any `[Union]` attributes.
- `[ReservedKey]` is on a union base that declares no keyed members of its own. This one comes with a code fix to `[ReservedUnionKey]`.

`MsgPack020` deliberately does **not** warn about `[ReservedKey]` on a class without `[MessagePackObject]` or `[DataContract]`. A plain abstract base class contributes its keys to derived types, so a reservation there is meaningful.

## Implementation plan

### Step 0: Upstream proposal

Open an issue on `Cysharp/MessagePack-CSharp`, the repository this fork was created from, with this document's API and examples. A draft that follows the repo's feature-request template is in `doc/reserved-keys-issue.md`. Confirm:

- the attribute names,
- that `MsgPack019` and `MsgPack020` aren't already claimed by work in progress,
- the target version. v4.0 is in release candidate, so this probably lands in 4.x.

Coding can start in parallel, but open the PR only after the proposal is agreed.

### Step 1: Attributes

**File:** `src/MessagePack.Annotations/Attributes.cs`

- Add `ReservedKeyAttribute` and `ReservedUnionKeyAttribute` as specified above.
- Reflection honors `Inherited = true` automatically. Roslyn doesn't, so the analyzer has to walk base types itself (Step 3).

### Step 2: Runtime checks

**`src/MessagePack/Resolvers/DynamicObjectResolver.cs`**

- In `ObjectSerializationInfo.CreateOrNull` (line 1452), read `type.GetCustomAttributes<ReservedKeyAttribute>(inherit: true)` into an int set and a string set, keeping each reason.
- Check inside `AddEmittableMemberOrIgnore` (line 1470). Every key path goes through it:
  - explicit `[Key]`,
  - `keyAsPropertyName` and forced map mode,
  - contractless member names (the contractless resolvers pass `forceStringKey: true`, so the key is the member name, or `Declaring.Type.Name` for a member hidden with `new`),
  - `[DataMember]` Order and Name.
- On reuse, throw `MessagePackDynamicObjectResolverException` naming the key space ("member key 3"), the member, the key and the reason. This goes next to the existing "key is duplicated" exception (line 1491).
- Run the check after the existing rule that quietly skips override properties, so an override doesn't cause a false error.

**`src/MessagePack/Resolvers/DynamicUnionResolver.cs`**

- In the duplicate-key loop (about line 112), also reject any `[Union]` key that appears in a `ReservedUnionKeyAttribute`, by throwing `MessagePackDynamicUnionResolverException` naming the key space ("union key 1").

These checks run once, when a type's formatter is built, so serialization itself has no extra cost.

### Step 3: Analyzer

**Reference symbols (`src/MessagePack.SourceGenerator/CodeAnalysis/ReferenceSymbols.cs`)**

- Add `ReservedKeyAttribute` and `ReservedUnionKeyAttribute` as optional (nullable) symbols. If a project references an older Annotations package, the feature switches off instead of breaking the build.

**Diagnostics (`src/MessagePack.SourceGenerator/Analyzers/MsgPack00xMessagePackAnalyzer.cs`)**

- Add ID constants and descriptors for `MsgPack019` and `MsgPack020`, and register both in `SupportedDiagnostics`. Every message names the key space.

**Code fix (new provider in `src/MessagePack.Analyzers.CodeFixes/CodeFixes/`)**

- For the union-base case of `MsgPack020`, offer "Change to `[ReservedUnionKey]`", which rewrites `[ReservedKey(n, Reason = …)]` as `[ReservedUnionKey(n, Reason = …)]`. Existing providers such as `MsgPack015CodeFixProvider.cs` show the pattern.

**Checks (`src/MessagePack.SourceGenerator/CodeAnalysis/TypeCollector.cs`)**

- Add a helper, `CollectReservations(INamedTypeSymbol)`, that walks the `BaseType` chain and collects reserved keys, reasons and attribute locations.
- Check member keys at each place they're assigned:
  - the map-mode branch that uses member names (about lines 822–900),
  - explicit `[Key]` on properties (about lines 1035–1059, next to the `KeysMustBeUnique` check),
  - explicit `[Key]` on fields (about lines 1168–1192).
- Report `MsgPack019` on the member's identifier, following the existing diagnostics.
- **Contractless types.** Today the analyzer never looks at types without `[MessagePackObject]` or `[DataContract]`. Add a check for such types when they carry `[ReservedKey]`:
  - compare string reservations with the names contractless serialization would use (public instance properties and fields, including inherited ones, minus `[IgnoreMember]`, `[IgnoreDataMember]` and `[NonSerialized]`),
  - compare int reservations with any `[Key]` values on the type, because a plain base class may contribute keyed members to derived types.
  - Don't report `MsgPack020` for these types. A plain base class may hold reservations only for its derived types.
- Check union keys in `CollectUnion` (line 394) and `CollectGenericUnion` (line 433), reporting on the offending `[Union]` attribute. These would be the first union-key diagnostics; today even duplicate union keys are only caught at runtime.
- Diagnostics are reported only when the analyzer runs. The source generator passes `null` for `reportDiagnostic` on purpose (line 226), so the analyzer error is what fails the build. `KeysMustBeUnique` already works this way.

**Release notes and docs**

- Add both rules to `src/MessagePack.SourceGenerator/AnalyzerReleases.Unshipped.md`.
- Add `doc/analyzers/MsgPack019.md` and `doc/analyzers/MsgPack020.md`, plus rows in `doc/analyzers/index.md`.

### Step 4: Tests

**Analyzer tests** (new `tests/MessagePack.SourceGenerator.Tests/MsgPack019ReservedKeyTests.cs`), using the existing markup style such as `{|MsgPack019:Member|}`.

Expect `MsgPack019` for:

- reuse of an int key, on a property and on a field,
- reuse of a string key,
- a member name reused in `keyAsPropertyName` mode,
- a key reserved on a base class and used in a derived class,
- a reservation added while the old member is still present,
- a record primary constructor using `[property: Key(n)]`,
- a reserved name used by a public member of a contractless type (no `[MessagePackObject]`), including an inherited member,
- reuse of a union key and of a generic union key.

Expect `MsgPack020` for:

- a key reserved twice,
- a key type that doesn't match the type's mode,
- `[ReservedUnionKey]` on a type without `[Union]`,
- `[ReservedKey]` on a union base with no keyed members of its own, plus a test that the code fix produces `[ReservedUnionKey]` with `Reason` kept.

Expect **no** diagnostic for:

- a valid reservation,
- `[ReservedKey]` on a plain abstract base class without `[MessagePackObject]`,
- `[ReservedKey]` on a union base that declares its own keyed members,
- a reserved name on a contractless type whose matching member has `[IgnoreMember]`, or is private.

Also check:

- messages say "member key" or "union key" as appropriate,
- a project referencing Annotations without the new attributes doesn't crash,
- `[ReservedKey]` on an interface fails to compile (`CS0592`).

**Runtime tests** (new `tests/MessagePack.Tests/ReservedKeyTests.cs`)

- Force `DynamicObjectResolver.Instance`, `DynamicContractlessObjectResolver.Instance` and `DynamicUnionResolver.Instance` explicitly. `StandardResolver` tries source-generated formatters first, which would hide the runtime path.
- Reuse must throw for: int keys, string keys, `[DataMember(Order)]`, contractless names, inherited reservations and unions.
- Contractless: a private member with a reserved name must throw with `DynamicContractlessObjectResolverAllowPrivate`, and must not throw with `DynamicContractlessObjectResolver`, which ignores private members.
- Types with valid reservations must produce exactly the same bytes as today, with old records still readable and `nil` at reserved positions.
- If analyzers run in that project, wrap the deliberately invalid types in `#pragma warning disable MsgPack019`. There's precedent at `tests/MessagePack.SourceGenerator.ExecutionTests/InaccessibleFormatter.cs:12`.

**Source generator**

- Add one generation test showing that the output for a type with reservations matches the output for the same type without them.

### Step 5: Docs

Add a README section, "Reserved keys (safe member removal)", covering:

- the `CustomerProfile` and union examples,
- the `Reason` convention,
- the caveat that old union records read as `null`,
- that the analyzer is C#-only and the runtime check covers everything else.

### Step 6: Verify and submit

Run the CI commands in the MessagePack-CSharp cloud environment:

```
dotnet build -c Release -t:build,pack -warnaserror -warnnotaserror:NU1903
dotnet test -c Release --no-build
```

`-warnnotaserror:NU1903` is needed only because of an existing advisory on `Microsoft.DotNet.ILCompiler` 9.0.16, which the SDK chooses implicitly for the Native AOT test project. It's unrelated to this feature.

Use one PR with separate commits for attributes, runtime checks, analyzer, tests and docs.

## Risks

- **Names and diagnostic IDs may change in upstream review.** Keep them in constants so renaming is a single edit.
- **Two packages.** The attributes ship in MessagePack.Annotations, so users need matching package versions. The optional reference symbols handle older versions without errors.
- **Inheritance differs between reflection and Roslyn.** Test base-class reservations on both the runtime path and the analyzer.
- **Interfaces.** `[ReservedKey]` is limited to classes and structs (see "Proposed API"). If maintainers ask for interface support, it needs a defined meaning (implementers in other assemblies, implementation through a base class) and identical handling on both code paths. Otherwise the analyzer and the runtime check will disagree, as with the callback bugs found earlier. Widening the targets later is non-breaking, so this can wait.
- **Mixing up the two key spaces on abstract union bases.** Both attributes are legal on these classes and mean different things, so `[ReservedKey(1)]` written to reserve union key 1 compiles but protects nothing. Messages that name the key space, the `MsgPack020` warning and its code fix reduce this, but don't remove it when the base declares its own keyed members. The README must explain the two key spaces with the `ShapeBase` example.

## Questions for maintainers

1. Are `ReservedKey` and `ReservedUnionKey` acceptable names?
2. Should reuse be a new ID (`MsgPack019`), or another descriptor under `MsgPack005` like `KeysMustBeUnique`? A new ID gives it its own docs page and suppression.
3. Which version should it target: 4.x, or a later major?

Contractless support is decided, not an open question. See "Contractless types" under Examples.
