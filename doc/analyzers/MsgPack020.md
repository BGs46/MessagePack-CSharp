# MsgPack020 Ineffective reservation

This diagnostic is reported when a `[ReservedKey]`, `[ReservedUnionKey]` or `[ReservedEnumValue]` attribute probably does not do what was intended.

[Learn more about reserved keys](../../README.md#reserved-keys-safe-member-removal).

## Examples of patterns that are flagged by this analyzer

### `[ReservedKey]` on the base type of a union

```cs
[Union(0, typeof(Circle))]
[Union(2, typeof(Square))]
[ReservedKey(1)] // Diagnostic reported here
public abstract class ShapeBase { }
```

`[ReservedKey(1)]` prevents all subtypes from using `[Key(1)]`, but not the addition of `[Union(1, ...)]`.
This is reported only when the base type has no members with integer keys, and only for a union key that is neither in use nor reserved.

An automated code fix is offered to change the attribute to `[ReservedUnionKey(1)]`.
If you did mean to reserve a member key for all subtypes, suppress the diagnostic.

### Duplicate reservations

```cs
[MessagePackObject]
[ReservedKey(1)]
[ReservedKey(1)] // Diagnostic reported here
public class A { }
```

Remove one of the attributes, or correct the key.

### Wrong type of key

```cs
[MessagePackObject]
[ReservedKey("Phone")] // Diagnostic reported here
public class Contact
{
    [Key(0)]
    public string Name { get; set; }
}
```

This type uses integer keys, so reserving a string key has no effect. Reserve the integer key of the removed member instead.

### `[ReservedUnionKey]` without `[Union]`

```cs
[ReservedUnionKey(1)] // Diagnostic reported here
[MessagePackObject]
public class Contact
{
    [Key(0)]
    public string Name { get; set; }
}
```

The type is not a union. Use `[ReservedKey]` to reserve the key of a member.

### Enum value outside of the range of the enum

```cs
[ReservedEnumValue(300)] // Diagnostic reported here
public enum Color : byte { Red, Green }
```

No member can have this value. Correct the value.

### Enum name with different casing

```cs
[ReservedEnumValue("CANCELLED")] // Diagnostic reported here
public enum OrderStatus
{
    Cancelled = 7,
}
```

`DynamicEnumAsStringIgnoreCaseResolver` does not distinguish these names, and throws an exception for this enum.
Rename the member. If you never use that resolver, you may suppress the diagnostic.
