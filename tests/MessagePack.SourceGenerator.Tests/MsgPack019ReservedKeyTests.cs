// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using MessagePack.SourceGenerator.Analyzers;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = CSharpCodeFixVerifier<MessagePack.SourceGenerator.Analyzers.MsgPack00xMessagePackAnalyzer, MessagePack.Analyzers.CodeFixes.MsgPack020CodeFixProvider>;

/// <summary>
/// Tests for MsgPack019, which reports the reuse of a reservation.
/// </summary>
public class MsgPack019ReservedKeyTests
{
    [Fact]
    public async Task IntKey_Property()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(2, Reason = "string? Phone - moved to Contacts (key 5), 2026-12")]
            [ReservedKey(3, Reason = "int LoyaltyPoints - moved to Loyalty service, 2026-12")]
            public class CustomerProfile
            {
                [Key(0)] public string Name { get; set; }
                [Key(3)] public int {|#0:ReferralCount|} { get; set; }
                [Key(4)] public int Age { get; set; }
            }
            """,
            Reused("Member key 3", "CustomerProfile", " (int LoyaltyPoints - moved to Loyalty service, 2026-12)"));
    }

    [Fact]
    public async Task IntKey_Field()
    {
        await VerifyAsync(
            """
            using MessagePack;

            namespace Contracts
            {
                [MessagePackObject]
                [ReservedKey(1)]
                public struct Point
                {
                    [Key(0)] public int X;
                    [Key(1)] public int {|#0:Y|};
                }
            }
            """,
            Reused("Member key 1", "Contracts.Point"));
    }

    [Fact]
    public async Task StringKey()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey("email", Reason = "replaced by 'contacts'")]
            public class UserSettings
            {
                [Key("theme")] public string Theme { get; set; }
                [Key("email")] public string {|#0:Address|} { get; set; }
                [Key("Email")] public string DifferentCase { get; set; }
            }
            """,
            Reused("Member key \"email\"", "UserSettings", " (replaced by 'contacts')"));
    }

    [Fact]
    public async Task KeyAsPropertyName()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject(keyAsPropertyName: true)]
            [ReservedKey("Phone")]
            [ReservedKey("Fax")]
            [ReservedKey("mail")]
            public class Contact
            {
                public string {|MsgPack019:Phone|} { get; set; }
                public string {|MsgPack019:Fax|};
                [Key("mail")] public string {|MsgPack019:Address|} { get; set; }
            }
            """);
    }

    [Fact]
    public async Task KeyAsPropertyName_NonPublicMembers()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject(true)]
            [ReservedKey("Phone")]
            public class IgnoresPrivate
            {
                private string Phone { get; set; }
            }

            [MessagePackObject(true, AllowPrivate = true)]
            [ReservedKey("Phone")]
            public partial class IncludesPrivate
            {
                private string {|MsgPack019:Phone|} { get; set; }
            }
            """);
    }

    [Fact]
    public async Task MapModeResolver()
    {
        // Source generated formatters use the names of members, and formatters that are created at runtime use the integer keys.
        await VerifyAsync(
            """
            using MessagePack;

            namespace Resolvers
            {
                internal class Outer
                {
                    [GeneratedMessagePackResolver(UseMapMode = true)]
                    internal partial class MyResolver { }
                }
            }

            [MessagePackObject]
            [ReservedKey("Phone", Reason = "removed")]
            [ReservedKey(1)]
            public class Contact
            {
                [Key(0)] public string {|#0:Phone|} { get; set; }
                [Key(1)] public string {|#1:Fax|};
            }

            [MessagePackObject]
            [ReservedKey("mail")]
            [ReservedKey("Phone")]
            public class StringKeys
            {
                [Key("mail")] public string {|#2:Address|} { get; set; }
                [Key("tel")] public string Phone { get; set; } // The key replaces the name.
            }
            """,
            Reused("Member key \"Phone\"", "Contact", " (removed)"),
            Reused("Member key 1", "Contact", location: 1),
            Reused("Member key \"mail\"", "StringKeys", location: 2));
    }

    [Fact]
    public async Task MapModeResolver_NonPublicMembers()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [GeneratedMessagePackResolver(UseMapMode = true)]
            internal partial class MyResolver { }

            [{|MsgPack015:MessagePackObject|}]
            [ReservedKey("Phone")]
            public class IgnoresInternal
            {
                [Key(0)] internal string Phone { get; set; }
            }

            [MessagePackObject(AllowPrivate = true)]
            [ReservedKey("Phone")]
            public class IncludesInternal
            {
                [Key(0)] internal string {|MsgPack019:Phone|} { get; set; }
            }
            """);
    }

    [Fact]
    public async Task MapModeResolver_TypesWithoutGeneratedFormatter()
    {
        // These are only serialized by formatters that are created at runtime, which use the integer keys.
        await VerifyAsync(
            """
            using MessagePack;

            [GeneratedMessagePackResolver(UseMapMode = true)]
            internal partial class MyResolver { }

            [MessagePackObject(SuppressSourceGeneration = true)]
            [{|#0:ReservedKey("Phone")|}]
            [ReservedKey(1)]
            public class Suppressed
            {
                [Key(0)] public string Phone { get; set; }
                [Key(1)] public string {|#1:Fax|} { get; set; }
            }

            [MessagePackObject]
            [ReservedKey("Phone")]
            public class Base { }

            public class InheritsAttribute : Base
            {
                [Key(0)] public string Phone { get; set; }
            }
            """,
            VerifyCS.Diagnostic(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch).WithLocation(0).WithArguments("Member key \"Phone\"", "Suppressed", "integer"),
            Reused("Member key 1", "Suppressed", location: 1));
    }

    [Theory]
    [InlineData("[GeneratedMessagePackResolver]")]
    [InlineData("[GeneratedMessagePackResolver(UseMapMode = false)]")]
    public async Task ResolverWithoutMapMode(string resolverAttribute)
    {
        await VerifyAsync(
            $$"""
            using MessagePack;

            {{resolverAttribute}}
            internal partial class MyResolver { }

            [MessagePackObject]
            [{|#0:ReservedKey("Phone")|}]
            public class Contact
            {
                [Key(0)] public string Phone { get; set; }
            }
            """,
            VerifyCS.Diagnostic(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch).WithLocation(0).WithArguments("Member key \"Phone\"", "Contact", "integer"));
    }

    [Fact]
    public async Task OldMemberStillPresent()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(0)]
            public class A
            {
                [Key(0)] public int {|MsgPack019:Removed|} { get; set; }
            }
            """);
    }

    [Fact]
    public async Task PrimaryConstructorOfRecord()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(1)]
            public record Person([property: Key(0)] string Name, [property: Key(1)] int {|MsgPack019:Age|});

            namespace System.Runtime.CompilerServices
            {
                internal static class IsExternalInit { }
            }
            """);
    }

    [Fact]
    public async Task InheritedReservation()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(1, Reason = "Guid TenantId - removed, 2026-06")]
            public class EntityBase
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject]
            public class Invoice : EntityBase
            {
                [Key(1)] public decimal {|#0:Total|} { get; set; }
            }

            // The conflict is reported only once, although it applies to this type as well.
            [MessagePackObject]
            public class SpecialInvoice : Invoice
            {
                [Key(2)] public int Other { get; set; }
            }
            """,
            Reused("Member key 1", "EntityBase", " (Guid TenantId - removed, 2026-06)"));
    }

    [Fact]
    public async Task InheritedReservation_PlainBaseType()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedKey(1)]
            public abstract class PlainBase<T>
            {
                [Key(0)] public T Id { get; set; }
            }

            [MessagePackObject]
            public class Derived : PlainBase<int>
            {
                [Key(1)] public int {|MsgPack019:Total|} { get; set; }
            }
            """);
    }

    [Fact]
    public async Task InheritedMember()
    {
        // The base type is not to blame, so the diagnostic is on the attribute.
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            public class Base
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject]
            [{|#0:ReservedKey(0)|}]
            public class Derived : Base
            {
            }
            """,
            Reused("Member key 0", "Derived"));
    }

    [Fact]
    public async Task InheritedMemberAndReservation_ConflictOnlyInModeOfDerivedType()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [{|#1:ReservedKey("Id")|}]
            public class Base
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject(true)]
            public class {|#0:Derived|} : Base
            {
            }
            """,
            Reused("Member key \"Id\"", "Base"),
            VerifyCS.Diagnostic(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch).WithLocation(1).WithArguments("Member key \"Id\"", "Base", "integer"));
    }

    [Fact]
    public async Task OverriddenMember_ReportedOnce()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(0)]
            public class Base
            {
                [Key(0)] public virtual int {|MsgPack019:Id|} { get; set; }
            }

            [MessagePackObject]
            public class Derived : Base
            {
                [Key(0)] public override int Id { get; set; }
            }
            """);
    }

    [Fact]
    public async Task TypesWithoutSourceGeneratedFormatters()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject(SuppressSourceGeneration = true)]
            [ReservedKey(0)]
            public class Suppressed
            {
                [Key(0)] public int {|MsgPack019:Id|} { get; set; }
            }

            public class Outer
            {
                [ReservedKey("Id")]
                private class Nested
                {
                    public int {|MsgPack019:Id|} { get; set; }
                }
            }
            """);
    }

    [Fact]
    public async Task Contractless()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedKey("Fax", Reason = "string Fax - removed, 2026-12")]
            public class LegacyContact
            {
                public string Name { get; set; }
                public string {|#0:Fax|} { get; set; }
            }
            """,
            Reused("Member key \"Fax\"", "LegacyContact", " (string Fax - removed, 2026-12)"));
    }

    [Fact]
    public async Task Contractless_Inheritance()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedKey("Fax")]
            public class Base
            {
                public string Name { get; set; }
            }

            public class InheritsReservation : Base
            {
                public string {|MsgPack019:Fax|} { get; set; }
            }

            [{|MsgPack019:ReservedKey("Name")|}]
            public class InheritsMember : Base
            {
            }
            """);
    }

    [Fact]
    public async Task Contractless_MembersThatAreNotSerialized()
    {
        await VerifyAsync(
            """
            using System;
            using System.Runtime.Serialization;
            using MessagePack;

            [ReservedKey("Ignored")]
            [ReservedKey("IgnoredDataMember")]
            [ReservedKey("nonSerialized")]
            [ReservedKey("Private")]
            [ReservedKey("PrivateSetter")]
            [ReservedKey("ReadOnlyProperty")]
            [ReservedKey("readOnlyField")]
            [ReservedKey("Static")]
            [ReservedKey("Item")]
            public class LegacyContact
            {
                [IgnoreMember] public string Ignored { get; set; }
                [IgnoreDataMember] public string IgnoredDataMember { get; set; }
                [NonSerialized] public string nonSerialized;
                private string Private { get; set; }
                public string PrivateSetter { get; private set; }
                public string ReadOnlyProperty => this.Ignored;
                public readonly string readOnlyField;
                public static string Static { get; set; }
                public string this[int index] { get => null; set { } }
            }
            """);
    }

    [Fact]
    public async Task Contractless_ReadOnlyMembersSetByConstructor()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedKey("Name")]
            [ReservedKey("age")]
            public class Person
            {
                public readonly int {|MsgPack019:age|};

                public Person(string name, int age)
                {
                    this.Name = name;
                    this.age = age;
                }

                public string {|MsgPack019:Name|} { get; }
            }
            """);
    }

    [Fact]
    public async Task DataContract()
    {
        await VerifyAsync(
            """
            using System.Runtime.Serialization;
            using MessagePack;

            [DataContract]
            [ReservedKey(1)]
            public class IntKeys
            {
                [DataMember(Order = 0)] public int A { get; set; }
                [DataMember(Order = 1)] public int {|MsgPack019:B|} { get; set; }
            }

            [DataContract]
            [ReservedKey("a")]
            [ReservedKey("B")]
            [ReservedKey("C")]
            public class StringKeys
            {
                [DataMember(Name = "a")] public int {|MsgPack019:A|} { get; set; }
                [DataMember] public int {|MsgPack019:B|} { get; set; }
                public int C { get; set; } // not serialized
            }
            """);
    }

    [Fact]
    public async Task UnionKey()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [Union(0, typeof(OrderPlaced))]
            [{|#0:Union(1, typeof(OrderRefunded))|}]
            [ReservedUnionKey(1, Reason = "OrderCancelled - replaced by OrderClosed, 2026-12")]
            public interface IOrderEvent { }

            [MessagePackObject]
            public class OrderPlaced : IOrderEvent { }

            [MessagePackObject]
            public class OrderRefunded : IOrderEvent { }
            """,
            Reused("Union key 1", "IOrderEvent", " (OrderCancelled - replaced by OrderClosed, 2026-12)"));
    }

    [Fact]
    public async Task UnionKey_Generic()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [Union(0, typeof(Wrapper<string>))]
            [{|#0:Union(1, typeof(Wrapper<int>))|}]
            [ReservedUnionKey(1)]
            public class Wrapper<T>
            {
                [Key(0)] public T Content { get; set; }
            }
            """,
            Reused("Union key 1", "Wrapper<T>"));
    }

    [Fact]
    public async Task UnionKey_AbstractClass_KeySpacesAreSeparate()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [Union(0, typeof(Circle))]
            [{|MsgPack019:Union(1, typeof(Square))|}]
            [ReservedUnionKey(1)]
            [ReservedKey(2)]
            [Union(2, typeof(Triangle))]
            [MessagePackObject]
            public abstract class ShapeBase
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject]
            public class Circle : ShapeBase
            {
                [Key(1)] public int Radius { get; set; }
            }

            [MessagePackObject]
            public class Square : ShapeBase
            {
                [Key(2)] public int {|MsgPack019:Length|} { get; set; }
            }

            [MessagePackObject]
            public class Triangle : ShapeBase { }
            """);
    }

    [Fact]
    public async Task EnumValueAndName()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedEnumValue(3, "Cancelled", Reason = "Cancelled - replaced by OrderClosed, 2026-12")]
            public enum OrderStatus
            {
                Placed = 0,
                Shipped = 1,
                Delivered = 2,
                {|#0:Refunded|} = 3,
                {|#1:Cancelled|} = 7,
            }
            """,
            Reused("Enum value 3", "OrderStatus", " (Cancelled - replaced by OrderClosed, 2026-12)"),
            Reused("Enum name 'Cancelled'", "OrderStatus", " (Cancelled - replaced by OrderClosed, 2026-12)", location: 1));
    }

    [Fact]
    public async Task EnumValueAndName_OldMemberStillPresent()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedEnumValue(3, "Cancelled")]
            public enum OrderStatus
            {
                {|MsgPack019:Cancelled|} = 3,
            }
            """);
    }

    [Fact]
    public async Task EnumValueOrName()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedEnumValue(3)]
            [ReservedEnumValue("Cancelled")]
            public enum OrderStatus
            {
                {|MsgPack019:Refunded|} = 3,
                {|MsgPack019:Cancelled|} = 7,
            }
            """);
    }

    [Fact]
    public async Task EnumMemberName()
    {
        await VerifyAsync(
            """
            using System.Runtime.Serialization;
            using MessagePack;

            [ReservedEnumValue("cancelled")]
            public enum OrderStatus
            {
                [EnumMember(Value = "cancelled")] {|#0:Voided|} = 8,
                [EnumMember] Placed = 9,
            }
            """,
            Reused("Enum name 'cancelled'", "OrderStatus"));
    }

    [Fact]
    public async Task EnumFlags()
    {
        await VerifyAsync(
            """
            using System;
            using MessagePack;

            [Flags]
            [ReservedEnumValue(4, "Archived")]
            public enum Permissions
            {
                None = 0,
                Read = 1,
                Write = 2,
                {|MsgPack019:Pinned|} = 4,
                {|MsgPack019:All|} = 7,
                {|MsgPack019:Everything|} = ~0,
            }

            // Members that share only some bits with a reserved value are fine.
            [Flags]
            [ReservedEnumValue(6)]
            public enum ReservedComposite
            {
                Read = 1,
                Write = 2,
                Delete = 4,
                {|MsgPack019:All|} = 7,
            }

            // All values contain the bits of 0, so it requires an exact match.
            [Flags]
            [ReservedEnumValue(0)]
            public enum ReservedZero
            {
                {|MsgPack019:None|} = 0,
                Read = 1,
            }

            // Values are compared exactly without [Flags].
            [ReservedEnumValue(4)]
            public enum NotFlags
            {
                Five = 5,
            }
            """);
    }

    [Theory]
    [InlineData("byte", "255", "255", "255")]
    [InlineData("sbyte", "-1", "-1", "-1")]
    [InlineData("short", "-32768", "-32768", "-32768")]
    [InlineData("ushort", "65535", "65535", "65535")]
    [InlineData("uint", "4294967295", "4294967295", "4294967295")]
    [InlineData("long", "long.MinValue", "long.MinValue", "-9223372036854775808")]
    [InlineData("ulong", "5", "5", "5")]
    [InlineData("ulong", "unchecked((long)0xFFFF_FFFF_FFFF_FFFFUL)", "ulong.MaxValue", "18446744073709551615")]
    public async Task EnumUnderlyingTypes(string underlyingType, string reservedValue, string memberValue, string displayedValue)
    {
        await VerifyAsync(
            $$"""
            using MessagePack;

            [ReservedEnumValue({{reservedValue}})]
            public enum E : {{underlyingType}}
            {
                Other = 1,
                {|#0:Reused|} = {{memberValue}},
            }
            """,
            Reused($"Enum value {displayedValue}", "E"));
    }

    [Fact]
    public async Task ValidReservations()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(1, Reason = "removed")]
            [ReservedKey(3)]
            public class IntKeys
            {
                [Key(0)] public int A { get; set; }
                [Key(2)] public int B { get; set; }
            }

            [MessagePackObject]
            [ReservedKey("b")]
            public class StringKeys
            {
                [Key("a")] public int b { get; set; }
            }

            [Union(0, typeof(IntKeys2))]
            [ReservedUnionKey(1)]
            public interface IUnion { }

            [MessagePackObject]
            public class IntKeys2 : IUnion { }

            [ReservedEnumValue(1, "B")]
            public enum E { A = 0, C = 2 }

            public abstract class PlainBase
            {
                [Key(0)] public int A { get; set; }
            }

            [ReservedKey(1)]
            [ReservedKey("other")]
            public abstract class PlainBaseWithReservations
            {
                [Key(0)] public int A { get; set; }
            }
            """);
    }

    [Fact]
    public async Task ReservedKeyOnInterface()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [{|CS0592:ReservedKey|}(1)]
            [Union(0, typeof(A))]
            public interface IA { }

            [MessagePackObject]
            public class A : IA { }
            """);
    }

    [Fact]
    public async Task AnnotationsWithoutReservedAttributes()
    {
        // Emulate an old version of MessagePack.Annotations.
        await VerifyCS.VerifyAnalyzerWithoutMessagePackReferenceAsync(
            """
            using System;
            using MessagePack;

            [MessagePackObject]
            public class A
            {
                [Key(0)] public int B { get; set; }
            }

            public enum E { F }

            namespace MessagePack
            {
                public class MessagePackObjectAttribute : Attribute { public MessagePackObjectAttribute(bool keyAsPropertyName = false) { } }
                public class KeyAttribute : Attribute { public KeyAttribute(int x) { } }
                public class UnionAttribute : Attribute { }
                public class SerializationConstructorAttribute : Attribute { }
                public class IgnoreMemberAttribute : Attribute { }
                public class MessagePackFormatterAttribute : Attribute { }
                public interface IMessagePackSerializationCallbackReceiver { }
            }
            """);
    }

    private static DiagnosticResult Reused(string key, string typeName, string reason = "", int location = 0)
        => VerifyCS.Diagnostic(MsgPack00xMessagePackAnalyzer.ReservedKeyReused).WithLocation(location).WithArguments(key, typeName, reason);

    private static Task VerifyAsync(string source, params DiagnosticResult[] expected) => VerifyCS.VerifyAnalyzerAsync(source, expected);
}
