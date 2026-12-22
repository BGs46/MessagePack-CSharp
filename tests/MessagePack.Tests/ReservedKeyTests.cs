// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#nullable enable

using System;
using System.Runtime.Serialization;
using MessagePack.Formatters;
using MessagePack.Internal;
using MessagePack.Resolvers;

#pragma warning disable SA1300 // Element should begin with an uppercase letter

/// <summary>
/// Tests for the runtime enforcement of <see cref="ReservedKeyAttribute"/>, <see cref="ReservedUnionKeyAttribute"/> and <see cref="ReservedEnumValueAttribute"/>.
/// </summary>
/// <remarks>
/// These tests name the dynamic resolvers because <see cref="StandardResolver"/> prefers source generated formatters, which have no runtime checks.
/// </remarks>
public class ReservedKeyTests
{
    [Fact]
    public void Attributes_RejectNull()
    {
        Assert.Throws<ArgumentNullException>("key", () => new ReservedKeyAttribute(null!));
        Assert.Throws<ArgumentNullException>("name", () => new ReservedEnumValueAttribute(null!));
        Assert.Throws<ArgumentNullException>("name", () => new ReservedEnumValueAttribute(1, null!));
    }

    [Fact]
    public void IntKey()
    {
        AssertRejected<ReusedIntKey>(
            DynamicObjectResolver.Instance,
            "Member key 3 used by 'ReservedKeyTests+ReusedIntKey.ReferralCount' is reserved by [ReservedKey(3)] on 'ReservedKeyTests+ReusedIntKey' (int LoyaltyPoints - moved to Loyalty service, 2026-12).");
        AssertRejected<ReusedIntKey_Field>(DynamicObjectResolver.Instance, "Member key 0 used by 'ReservedKeyTests+ReusedIntKey_Field.A' is reserved by [ReservedKey(0)] on 'ReservedKeyTests+ReusedIntKey_Field'.");
    }

    [Fact]
    public void StringKey()
    {
        AssertRejected<ReusedStringKey>(DynamicObjectResolver.Instance, "Member key \"email\" used by 'ReservedKeyTests+ReusedStringKey.Address' is reserved by [ReservedKey(\"email\")] on 'ReservedKeyTests+ReusedStringKey'.");
        AssertRejected<ReusedMemberName>(DynamicObjectResolver.Instance, "Member key \"Phone\"");
    }

    [Fact]
    public void DataContractKeys()
    {
        AssertRejected<ReusedDataMemberOrder>(DynamicObjectResolver.Instance, "Member key 1 used by 'ReservedKeyTests+ReusedDataMemberOrder.B'");
        AssertRejected<ReusedDataMemberName>(DynamicObjectResolver.Instance, "Member key \"b\" used by 'ReservedKeyTests+ReusedDataMemberName.B'");
    }

    [Fact]
    public void Inheritance()
    {
        AssertRejected<InheritsReservation>(DynamicObjectResolver.Instance, "Member key 1 used by 'ReservedKeyTests+InheritsReservation.Total' is reserved by [ReservedKey(1)] on 'ReservedKeyTests+EntityBase' (Guid TenantId - removed, 2026-06).");
        AssertRejected<InheritsMember>(DynamicObjectResolver.Instance, "Member key 0 used by 'ReservedKeyTests+EntityBase.Id' is reserved by [ReservedKey(0)] on 'ReservedKeyTests+InheritsMember'.");
    }

    [Fact]
    public void Contractless()
    {
        AssertRejected<ReusedContractlessName>(DynamicContractlessObjectResolver.Instance, "Member key \"Fax\" used by 'ReservedKeyTests+ReusedContractlessName.Fax' is reserved by [ReservedKey(\"Fax\")]");
        AssertRejected<InheritsContractlessReservation>(DynamicContractlessObjectResolver.Instance, "Member key \"Fax\" used by 'ReservedKeyTests+InheritsContractlessReservation.Fax' is reserved by [ReservedKey(\"Fax\")] on 'ReservedKeyTests+ContractlessBase'.");
    }

    [Fact]
    public void Contractless_PrivateMember()
    {
        AssertRejected<ReusedPrivateName>(DynamicContractlessObjectResolverAllowPrivate.Instance, "Member key \"Fax\" used by 'ReservedKeyTests+ReusedPrivateName.Fax'");

        // This resolver ignores private members.
        Assert.NotNull(DynamicContractlessObjectResolver.Instance.GetFormatterWithVerify<ReusedPrivateName>());
    }

    [Fact]
    public void Contractless_HiddenMemberHasQualifiedKey()
    {
        AssertRejected<ReusedQualifiedKey>(DynamicContractlessObjectResolver.Instance, "Member key \"ReservedKeyTests+ReusedQualifiedKey.Name\" used by 'ReservedKeyTests+ReusedQualifiedKey.Name'");
    }

    [Fact]
    public void Contractless_MemberThatIsNotSerialized()
    {
        // The property is a read-only replacement for the member that used to be serialized.
        ReadOnlyReplacement value = new() { PhoneNumbers = new[] { "555-0100" } };
        byte[] msgpack = MessagePackSerializer.Serialize(value, OptionsFor(DynamicContractlessObjectResolver.Instance));
        Assert.Equal("""{"PhoneNumbers":["555-0100"]}""", MessagePackSerializer.ConvertToJson(msgpack));
    }

    [Fact]
    public void UnionKey()
    {
        AssertRejected<IReusedUnionKey>(
            DynamicUnionResolver.Instance,
            "Union key 1 used by [Union(1, typeof(ReservedKeyTests+OrderRefunded))] is reserved by [ReservedUnionKey(1)] on 'ReservedKeyTests+IReusedUnionKey' (OrderCancelled - replaced by OrderClosed, 2026-12).");
    }

    [Fact]
    public void UnionKey_IndependentOfMemberKeys()
    {
        MessagePackSerializerOptions options = OptionsFor(DynamicUnionResolver.Instance, DynamicObjectResolver.Instance);
        byte[] msgpack = MessagePackSerializer.Serialize<ShapeBase>(new Circle { Id = 7, Radius = 2 }, options);
        Assert.Equal("[0,[7,2]]", MessagePackSerializer.ConvertToJson(msgpack));
    }

    [Fact]
    public void ReservedUnionKey_OldDataIsNull()
    {
        MessagePackSerializerOptions options = OptionsFor(DynamicUnionResolver.Instance, DynamicObjectResolver.Instance);
        Assert.Null(MessagePackSerializer.Deserialize<IOrderEvent>(MessagePackSerializer.ConvertFromJson("[1,[7]]"), options));
        Assert.IsType<OrderPlaced>(MessagePackSerializer.Deserialize<IOrderEvent>(MessagePackSerializer.ConvertFromJson("[0,[7]]"), options));
    }

    [Fact]
    public void EnumValue()
    {
        const string Message = "Enum value 3 used by 'ReservedKeyTests+ReusedEnumValue.Refunded' is reserved by [ReservedEnumValue(3, \"Cancelled\")] on 'ReservedKeyTests+ReusedEnumValue' (Cancelled - replaced by OrderClosed, 2026-12).";
        AssertEnumRejected<ReusedEnumValue>(Message, Message);
    }

    [Fact]
    public void EnumName()
    {
        const string Message = "Enum name 'Cancelled' used by 'ReservedKeyTests+ReusedEnumName.Cancelled' is reserved by [ReservedEnumValue(3, \"Cancelled\")] on 'ReservedKeyTests+ReusedEnumName'.";
        AssertEnumRejected<ReusedEnumName>(Message, Message);
    }

    [Fact]
    public void EnumMemberName()
    {
        const string Message = "Enum name 'cancelled' used by 'ReservedKeyTests+ReusedEnumMemberName.Voided' is reserved by [ReservedEnumValue(\"cancelled\")]";
        AssertEnumRejected<ReusedEnumMemberName>(Message, Message);
    }

    [Fact]
    public void EnumName_DiffersByCase()
    {
        AssertEnumRejected<EnumNameDiffersByCase>(null, "Enum name 'CANCELLED' used by 'ReservedKeyTests+EnumNameDiffersByCase.Cancelled'");
        AssertEnumRejected<EnumMemberNameDiffersByCase>(null, "Enum name 'CANCELLED' used by 'ReservedKeyTests+EnumMemberNameDiffersByCase.Voided'");
    }

    [Fact]
    public void EnumFlags()
    {
        const string Message = "Enum value 4 used by 'ReservedKeyTests+ReusedFlag.All' is reserved by [ReservedEnumValue(4)]";
        AssertEnumRejected<ReusedFlag>(Message, Message);
        AssertEnumRejected<PartiallyReusedComposite>(null, null);
        AssertEnumRejected<ReservedZeroFlag>(null, null);
        AssertEnumRejected<NotFlags>(null, null);
    }

    [Fact]
    public void EnumUnderlyingTypes()
    {
        AssertEnumRejected<ReusedInByte>("Enum value 255 used", "Enum value 255 used");
        AssertEnumRejected<ReusedInSByte>("Enum value -1 used", "Enum value -1 used");
        AssertEnumRejected<ReusedInInt64>("Enum value -9223372036854775808 used", "Enum value -9223372036854775808 used");
        AssertEnumRejected<ReusedInUInt64>("Enum value 18446744073709551615 used", "Enum value 18446744073709551615 used");

        // Values that are out of range must not be truncated when they are compared.
        AssertEnumRejected<OutOfRangeByte>(null, null);
        AssertEnumRejected<OutOfRangeUInt32>(null, null);
    }

    [Fact]
    public void NullableEnum()
    {
        foreach (IFormatterResolver resolver in new IFormatterResolver[] { DynamicGenericResolver.Instance, DynamicEnumResolver.Instance, DynamicEnumAsStringResolver.Instance, DynamicEnumAsStringIgnoreCaseResolver.Instance })
        {
            Exception ex = Assert.ThrowsAny<Exception>(() => MessagePackSerializer.Serialize<ReusedEnumValue?>(ReusedEnumValue.Placed, OptionsFor(resolver)));
            Assert.Contains("Enum value 3 used by", ex.ToString());
        }
    }

    [Fact]
    public void ValidReservations_DoNotAffectObjects()
    {
        MessagePackSerializerOptions options = OptionsFor(DynamicObjectResolver.Instance);
        byte[] withReservations = MessagePackSerializer.Serialize(new CustomerProfile { Name = "Ann", Age = 5 }, options);
        byte[] withoutReservations = MessagePackSerializer.Serialize(new CustomerProfile_NoReservations { Name = "Ann", Age = 5 }, options);
        Assert.Equal(withoutReservations, withReservations);
        Assert.Equal("""["Ann",null,null,5]""", MessagePackSerializer.ConvertToJson(withReservations));

        // Old data that contains values at the reserved positions is still readable.
        CustomerProfile old = MessagePackSerializer.Deserialize<CustomerProfile>(MessagePackSerializer.ConvertFromJson("""["Ann","555-0100",120,5]"""), options);
        Assert.Equal("Ann", old.Name);
        Assert.Equal(5, old.Age);

        // The same goes for contractless types.
        options = OptionsFor(DynamicContractlessObjectResolver.Instance);
        ContractlessBase contact = MessagePackSerializer.Deserialize<ContractlessBase>(MessagePackSerializer.ConvertFromJson("""{"Fax":"555-0100","Name":"Ann"}"""), options);
        Assert.Equal("Ann", contact.Name);
        Assert.Equal("""{"Name":"Ann"}""", MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(contact, options)));
    }

    [Fact]
    public void ValidReservations_DoNotAffectEnums()
    {
        foreach (IFormatterResolver resolver in new IFormatterResolver[] { DynamicGenericResolver.Instance, DynamicEnumResolver.Instance })
        {
            MessagePackSerializerOptions options = OptionsFor(resolver);
            Assert.Equal("2", MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(OrderStatus.Delivered, options)));
            Assert.Equal((OrderStatus)3, MessagePackSerializer.Deserialize<OrderStatus>(MessagePackSerializer.ConvertFromJson("3"), options));
        }

        foreach (IFormatterResolver resolver in new IFormatterResolver[] { DynamicEnumAsStringResolver.Instance, DynamicEnumAsStringIgnoreCaseResolver.Instance })
        {
            MessagePackSerializerOptions options = OptionsFor(resolver);
            Assert.Equal("\"Delivered\"", MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(OrderStatus.Delivered, options)));
            Assert.Throws<MessagePackSerializationException>(() => MessagePackSerializer.Deserialize<OrderStatus>(MessagePackSerializer.ConvertFromJson("\"Cancelled\""), options));
        }
    }

    private static MessagePackSerializerOptions OptionsFor(params IFormatterResolver[] resolvers)
        => MessagePackSerializerOptions.Standard.WithResolver(CompositeResolver.Create([BuiltinResolver.Instance, .. resolvers]));

    private static void AssertRejected<T>(IFormatterResolver resolver, string message)
    {
        MessagePackSerializationException ex = Assert.ThrowsAny<MessagePackSerializationException>(() => resolver.GetFormatterWithVerify<T>());
        Assert.Contains(message, ex.Message);
    }

    /// <summary>
    /// Asserts that all runtime enum formatters accept or reject an enum.
    /// </summary>
    /// <typeparam name="T">The enum.</typeparam>
    /// <param name="message">The expected exception message, or <see langword="null" /> if the enum should be accepted.</param>
    /// <param name="ignoreCaseMessage">The expected exception message from the formatter that ignores case, or <see langword="null" /> if the enum should be accepted.</param>
    private static void AssertEnumRejected<T>(string? message, string? ignoreCaseMessage)
        where T : struct, Enum
    {
        AssertFormatter(() => new GenericEnumFormatter<T>(), message);
        AssertFormatter(() => new EnumAsStringFormatter<T>(), message);
        AssertFormatter(() => new EnumAsStringFormatter<T>(ignoreCase: true), ignoreCaseMessage);

        // The resolvers must not hide the message in the inner exception of a TargetInvocationException.
        AssertFormatter(() => DynamicGenericResolver.Instance.GetFormatterWithVerify<T>(), message);
        AssertFormatter(() => DynamicEnumResolver.Instance.GetFormatterWithVerify<T>(), message);
        AssertFormatter(() => DynamicEnumAsStringResolver.Instance.GetFormatterWithVerify<T>(), message);
        AssertFormatter(() => DynamicEnumAsStringIgnoreCaseResolver.Instance.GetFormatterWithVerify<T>(), ignoreCaseMessage);

        static void AssertFormatter(Func<IMessagePackFormatter<T>> create, string? message)
        {
            if (message is null)
            {
                Assert.NotNull(create());
            }
            else
            {
                Assert.Contains(message, Assert.Throws<MessagePackSerializationException>(create).Message);
            }
        }
    }

    [MessagePackObject]
    [ReservedKey(3, Reason = "int LoyaltyPoints - moved to Loyalty service, 2026-12")]
    public class ReusedIntKey
    {
        [Key(0)]
        public string? Name { get; set; }

        [Key(3)]
        public int ReferralCount { get; set; }
    }

    [MessagePackObject]
    [ReservedKey(0)]
    public struct ReusedIntKey_Field
    {
        [Key(0)]
        public int A;
    }

    [MessagePackObject]
    [ReservedKey("email")]
    public class ReusedStringKey
    {
        [Key("email")]
        public string? Address { get; set; }
    }

    [MessagePackObject(keyAsPropertyName: true)]
    [ReservedKey("Phone")]
    public class ReusedMemberName
    {
        public string? Phone { get; set; }
    }

    [DataContract]
    [ReservedKey(1)]
    public class ReusedDataMemberOrder
    {
        [DataMember(Order = 0)]
        public int A { get; set; }

        [DataMember(Order = 1)]
        public int B { get; set; }
    }

    [DataContract]
    [ReservedKey("b")]
    public class ReusedDataMemberName
    {
        [DataMember(Name = "b")]
        public int B { get; set; }
    }

    [ReservedKey(1, Reason = "Guid TenantId - removed, 2026-06")]
    public abstract class EntityBase
    {
        [Key(0)]
        public int Id { get; set; }
    }

    [MessagePackObject]
    public class InheritsReservation : EntityBase
    {
        [Key(1)]
        public decimal Total { get; set; }
    }

    [MessagePackObject]
    [ReservedKey(0)]
    public class InheritsMember : EntityBase
    {
    }

    [ReservedKey("Fax")]
    public class ReusedContractlessName
    {
        public string? Fax { get; set; }
    }

    [ReservedKey("Fax")]
    public class ContractlessBase
    {
        public string? Name { get; set; }
    }

    public class InheritsContractlessReservation : ContractlessBase
    {
        public string? Fax { get; set; }
    }

    [ReservedKey("Fax")]
    public class ReusedPrivateName
    {
        public string? Name { get; set; }

        private string? Fax { get; set; }
    }

    [ReservedKey("ReservedKeyTests+ReusedQualifiedKey.Name")]
    public class ReusedQualifiedKey : ContractlessBase
    {
        public new int Name { get; set; }
    }

    [ReservedKey("Phone")]
    public class ReadOnlyReplacement
    {
        public string[]? PhoneNumbers { get; set; }

        public string? Phone => this.PhoneNumbers?[0];
    }

    [Union(0, typeof(OrderPlaced))]
    [Union(1, typeof(OrderRefunded))]
    [ReservedUnionKey(1, Reason = "OrderCancelled - replaced by OrderClosed, 2026-12")]
    public interface IReusedUnionKey
    {
    }

    [Union(0, typeof(OrderPlaced))]
    [ReservedUnionKey(1)]
    public interface IOrderEvent
    {
    }

    [MessagePackObject]
    public class OrderPlaced : IReusedUnionKey, IOrderEvent
    {
        [Key(0)]
        public int OrderId { get; set; }
    }

    [MessagePackObject]
    public class OrderRefunded : IReusedUnionKey
    {
        [Key(0)]
        public int OrderId { get; set; }
    }

    [Union(0, typeof(Circle))]
    [ReservedUnionKey(1)]
    [MessagePackObject]
    public abstract class ShapeBase
    {
        [Key(0)]
        public int Id { get; set; }
    }

    [MessagePackObject]
    public class Circle : ShapeBase
    {
        [Key(1)]
        public int Radius { get; set; }
    }

    [ReservedEnumValue(3, "Cancelled", Reason = "Cancelled - replaced by OrderClosed, 2026-12")]
    public enum ReusedEnumValue
    {
        Placed = 0,
        Refunded = 3,
    }

    [ReservedEnumValue(3, "Cancelled")]
    public enum ReusedEnumName
    {
        Placed = 0,
        Cancelled = 7,
    }

    [ReservedEnumValue("cancelled")]
    public enum ReusedEnumMemberName
    {
        [EnumMember(Value = "cancelled")]
        Voided = 8,
    }

    [ReservedEnumValue("CANCELLED")]
    public enum EnumNameDiffersByCase
    {
        Cancelled = 7,
    }

    [ReservedEnumValue("CANCELLED")]
    public enum EnumMemberNameDiffersByCase
    {
        [EnumMember(Value = "cancelled")]
        Voided = 7,
    }

    [Flags]
    [ReservedEnumValue(4)]
    public enum ReusedFlag
    {
        None = 0,
        Read = 1,
        Write = 2,
        All = 7,
    }

    [Flags]
    [ReservedEnumValue(6)]
    public enum PartiallyReusedComposite
    {
        Write = 2,
        Delete = 4,
    }

    [Flags]
    [ReservedEnumValue(0)]
    public enum ReservedZeroFlag
    {
        Read = 1,
    }

    [ReservedEnumValue(4)]
    public enum NotFlags
    {
        Five = 5,
    }

    [ReservedEnumValue(255)]
    public enum ReusedInByte : byte
    {
        A = 255,
    }

    [ReservedEnumValue(-1)]
    public enum ReusedInSByte : sbyte
    {
        A = -1,
    }

    [ReservedEnumValue(long.MinValue)]
    public enum ReusedInInt64 : long
    {
        A = long.MinValue,
    }

    [ReservedEnumValue(unchecked((long)ulong.MaxValue))]
    public enum ReusedInUInt64 : ulong
    {
        A = ulong.MaxValue,
    }

    [Flags]
    [ReservedEnumValue(256)]
    [ReservedEnumValue(-1)]
    public enum OutOfRangeByte : byte
    {
        None = 0,
        All = 255,
    }

    [Flags]
    [ReservedEnumValue(-1)]
    public enum OutOfRangeUInt32 : uint
    {
        None = 0,
        All = uint.MaxValue,
    }

    [MessagePackObject]
    [ReservedKey(1, Reason = "string? Phone")]
    [ReservedKey(2, Reason = "int LoyaltyPoints")]
    public class CustomerProfile
    {
        [Key(0)]
        public string? Name { get; set; }

        [Key(3)]
        public int Age { get; set; }
    }

    [MessagePackObject]
    public class CustomerProfile_NoReservations
    {
        [Key(0)]
        public string? Name { get; set; }

        [Key(3)]
        public int Age { get; set; }
    }

    [ReservedEnumValue(3, "Cancelled")]
    public enum OrderStatus
    {
        Placed = 0,
        Shipped = 1,
        Delivered = 2,
    }
}
