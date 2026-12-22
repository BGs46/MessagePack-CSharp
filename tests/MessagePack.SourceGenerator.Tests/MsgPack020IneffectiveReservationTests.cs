// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using MessagePack.SourceGenerator.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using VerifyCS = CSharpCodeFixVerifier<MessagePack.SourceGenerator.Analyzers.MsgPack00xMessagePackAnalyzer, MessagePack.Analyzers.CodeFixes.MsgPack020CodeFixProvider>;

/// <summary>
/// Tests for MsgPack020, which reports reservations that probably do not do what was intended.
/// </summary>
public class MsgPack020IneffectiveReservationTests
{
    [Fact]
    public async Task Duplicates()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [MessagePackObject]
            [ReservedKey(1)]
            [{|#0:ReservedKey(1, Reason = "again")|}]
            public class A { }

            [ReservedKey("a")]
            [{|#1:ReservedKey("a")|}]
            public class B { }

            [Union(0, typeof(A2))]
            [ReservedUnionKey(1)]
            [{|#2:ReservedUnionKey(1)|}]
            public interface IA { }

            [MessagePackObject]
            public class A2 : IA { }

            [ReservedEnumValue(1, "X")]
            [{|#3:ReservedEnumValue(1)|}]
            [{|#4:ReservedEnumValue("X")|}]
            [ReservedEnumValue(2, "Y")]
            public enum E { }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.DuplicateReservation, 0, "Member key 1", "A"),
            Expect(MsgPack00xMessagePackAnalyzer.DuplicateReservation, 1, "Member key \"a\"", "B"),
            Expect(MsgPack00xMessagePackAnalyzer.DuplicateReservation, 2, "Union key 1", "IA"),
            Expect(MsgPack00xMessagePackAnalyzer.DuplicateReservation, 3, "Enum value 1", "E"),
            Expect(MsgPack00xMessagePackAnalyzer.DuplicateReservation, 4, "Enum name 'X'", "E"));
    }

    [Fact]
    public async Task KeyTypeMismatch()
    {
        await VerifyAsync(
            """
            using System.Runtime.Serialization;
            using MessagePack;

            [MessagePackObject]
            [{|#0:ReservedKey(1)|}]
            [ReservedKey("b")]
            public class StringKeys
            {
                [Key("a")] public int A { get; set; }
            }

            [MessagePackObject]
            [{|#1:ReservedKey("b")|}]
            [ReservedKey(1)]
            public class IntKeys
            {
                [Key(0)] public int A { get; set; }
            }

            [MessagePackObject(true)]
            [{|#2:ReservedKey(1)|}]
            public class MemberNames
            {
                public int A { get; set; }
            }

            [DataContract]
            [{|#3:ReservedKey("B")|}]
            public class DataContract
            {
                [DataMember(Order = 0)] public int A { get; set; }
            }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch, 0, "Member key 1", "StringKeys", "string"),
            Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch, 1, "Member key \"b\"", "IntKeys", "integer"),
            Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch, 2, "Member key 1", "MemberNames", "string"),
            Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch, 3, "Member key \"B\"", "DataContract", "integer"));
    }

    [Fact]
    public async Task KeyTypeUnknown()
    {
        // We cannot tell how these types will be serialized, so any reservation may be effective.
        await VerifyAsync(
            """
            using MessagePack;

            [ReservedKey(1)]
            [ReservedKey("A")]
            public abstract class PlainBase { }

            [ReservedKey(1)]
            public class PlainBaseWithMembers
            {
                public int A { get; set; }
            }

            [MessagePackObject]
            [ReservedKey(1)]
            [ReservedKey("A")]
            public class BaseWithoutMembers { }
            """);
    }

    [Fact]
    public async Task KeyTypeInMapMode()
    {
        // Names and integer keys are both used for the first type, depending on which formatter is used.
        await VerifyAsync(
            """
            using MessagePack;

            [GeneratedMessagePackResolver(UseMapMode = true)]
            internal partial class MyResolver { }

            [MessagePackObject]
            [ReservedKey(1)]
            [ReservedKey("Phone")]
            public class IntKeys
            {
                [Key(0)] public int A { get; set; }
            }

            [MessagePackObject(true)]
            [{|#0:ReservedKey(1)|}]
            [ReservedKey("Phone")]
            public class MemberNames
            {
                public int A { get; set; }
            }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch, 0, "Member key 1", "MemberNames", "string"));
    }

    [Fact]
    public async Task ReservedUnionKeyWithoutUnion()
    {
        await VerifyAsync(
            """
            using MessagePack;

            [{|#0:ReservedUnionKey(1)|}]
            public interface IA { }

            [{|#1:ReservedUnionKey(1)|}]
            [MessagePackObject]
            public class A
            {
                [Key(1)] public int B { get; set; }
            }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.ReservedUnionKeyWithoutUnion, 0, "IA"),
            Expect(MsgPack00xMessagePackAnalyzer.ReservedUnionKeyWithoutUnion, 1, "A"));
    }

    [Fact]
    public async Task ReservedKeyOnUnionBase()
    {
        string source =
            """
            using MessagePack;

            [Union(0, typeof(Circle))]
            [Union(2, typeof(Square))]
            [{|#0:ReservedKey(1, Reason = "Triangle - removed, 2026-12")|}]
            [{|#1:MessagePack.ReservedKeyAttribute(3)|}]
            public abstract class ShapeBase { }

            [MessagePackObject]
            public class Circle : ShapeBase { }

            [MessagePackObject]
            public class Square : ShapeBase { }
            """;

        string fixedSource =
            """
            using MessagePack;

            [Union(0, typeof(Circle))]
            [Union(2, typeof(Square))]
            [ReservedUnionKey(1, Reason = "Triangle - removed, 2026-12")]
            [MessagePack.ReservedUnionKeyAttribute(3)]
            public abstract class ShapeBase { }

            [MessagePackObject]
            public class Circle : ShapeBase { }

            [MessagePackObject]
            public class Square : ShapeBase { }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            source,
            new[]
            {
                Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyOnUnionBase, 0, 1, "ShapeBase"),
                Expect(MsgPack00xMessagePackAnalyzer.ReservedKeyOnUnionBase, 1, 3, "ShapeBase"),
            },
            fixedSource);
    }

    [Fact]
    public async Task ReservedKeyOnUnionBase_MemberKeyIsPlausible()
    {
        await VerifyAsync(
            """
            using MessagePack;

            // Declares a member key.
            [Union(0, typeof(A1))]
            [ReservedKey(1)]
            [MessagePackObject]
            public abstract class A
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject]
            public class A1 : A { }

            // Inherits a member key.
            [Union(0, typeof(B1))]
            [ReservedKey(1)]
            public abstract class B : BBase { }

            public abstract class BBase
            {
                [Key(0)] public int Id { get; set; }
            }

            [MessagePackObject]
            public class B1 : B { }

            // The union key is in use or already reserved, so it cannot be the one that was meant.
            [Union(0, typeof(C1))]
            [ReservedKey(0)]
            [ReservedKey(1)]
            [ReservedUnionKey(1)]
            public abstract class C { }

            [MessagePackObject]
            public class C1 : C { }

            // There are no string union keys.
            [Union(0, typeof(D1))]
            [ReservedKey("Id")]
            public abstract class D { }

            [MessagePackObject]
            public class D1 : D { }
            """);
    }

    [Theory]
    [InlineData("byte", "300")]
    [InlineData("byte", "-1")]
    [InlineData("sbyte", "128")]
    [InlineData("short", "32768")]
    [InlineData("ushort", "-1")]
    [InlineData("int", "2147483648")]
    [InlineData("uint", "-1")]
    public async Task EnumValueOutOfRange(string underlyingType, string value)
    {
        // Out of range values must not be truncated when they are compared with a member, so there is no MsgPack019.
        await VerifyAsync(
            $$"""
            using System;
            using MessagePack;

            [Flags]
            [{|#0:ReservedEnumValue({{value}})|}]
            public enum E : {{underlyingType}} { All = unchecked(({{underlyingType}})~0) }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.ReservedEnumValueOutOfRange, 0, long.Parse(value), "E", underlyingType));
    }

    [Fact]
    public async Task EnumNameDiffersByCase()
    {
        await VerifyAsync(
            """
            using System.Runtime.Serialization;
            using MessagePack;

            [{|#0:ReservedEnumValue("CANCELLED")|}]
            [{|#1:ReservedEnumValue("ON_HOLD")|}]
            [ReservedEnumValue("returned")]
            public enum OrderStatus
            {
                Cancelled = 7,
                [EnumMember(Value = "on_hold")] Paused = 8,

                // Already reported as an error, so do not report it again because of the difference in case with the name in C#.
                [EnumMember(Value = "returned")] {|MsgPack019:Returned|} = 9,
            }
            """,
            Expect(MsgPack00xMessagePackAnalyzer.ReservedEnumNameDiffersByCase, 0, "CANCELLED", "OrderStatus", "Cancelled"),
            Expect(MsgPack00xMessagePackAnalyzer.ReservedEnumNameDiffersByCase, 1, "ON_HOLD", "OrderStatus", "Paused"));
    }

    private static DiagnosticResult Expect(DiagnosticDescriptor descriptor, int location, params object[] arguments)
        => VerifyCS.Diagnostic(descriptor).WithLocation(location).WithArguments(arguments);

    private static Task VerifyAsync(string source, params DiagnosticResult[] expected) => VerifyCS.VerifyAnalyzerAsync(source, expected);
}
