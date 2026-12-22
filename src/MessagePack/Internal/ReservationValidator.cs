// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace MessagePack.Internal
{
    /// <summary>
    /// Rejects types that reuse a key, enum value or enum name that is reserved by
    /// <see cref="ReservedKeyAttribute"/>, <see cref="ReservedUnionKeyAttribute"/> or <see cref="ReservedEnumValueAttribute"/>.
    /// </summary>
    /// <remarks>
    /// The analyzer reports the same mistakes at compile time (MsgPack019).
    /// This covers projects where the analyzer does not run, such as those written in VB or F#.
    /// It should be called only while creating a formatter, so that it adds no cost to serialization.
    /// </remarks>
    internal static class ReservationValidator
    {
        /// <summary>
        /// Verifies that no serialized member of an object uses a reserved key.
        /// </summary>
        /// <param name="type">The type to be formatted.</param>
        /// <param name="isIntKey"><see langword="true" /> if the members are identified by <see cref="ObjectSerializationInfo.EmittableMember.IntKey"/>; <see langword="false" /> if by <see cref="ObjectSerializationInfo.EmittableMember.StringKey"/>.</param>
        /// <param name="members">The members that will be serialized or deserialized.</param>
        /// <exception cref="MessagePackDynamicObjectResolverException">Thrown if a member uses a reserved key.</exception>
        internal static void ValidateMemberKeys(Type type, bool isIntKey, ObjectSerializationInfo.EmittableMember[] members)
        {
            // Reservations on base types also apply. Enumerate them one type at a time so we can tell which type declares each one.
            for (Type? declaringType = type; declaringType is not null; declaringType = declaringType.BaseType)
            {
                foreach (ReservedKeyAttribute reservation in declaringType.GetCustomAttributes<ReservedKeyAttribute>(inherit: false))
                {
                    foreach (ObjectSerializationInfo.EmittableMember member in members)
                    {
                        if (isIntKey ? reservation.IntKey == member.IntKey : (reservation.StringKey is not null && reservation.StringKey == member.StringKey))
                        {
                            string key = isIntKey ? member.IntKey.ToString() : Quote(member.StringKey!);
                            throw new MessagePackDynamicObjectResolverException(
                                $"Member key {key} used by '{member.MemberInfo.DeclaringType}.{member.Name}' is reserved by [ReservedKey({key})] on '{declaringType}'{FormatReason(reservation.Reason)}.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Verifies that no subtype of a union uses a reserved key.
        /// </summary>
        /// <param name="type">The union type.</param>
        /// <param name="unionAttributes">The attributes that define the subtypes of the union.</param>
        /// <exception cref="Resolvers.MessagePackDynamicUnionResolverException">Thrown if a subtype uses a reserved key.</exception>
        internal static void ValidateUnionKeys(Type type, UnionAttribute[] unionAttributes)
        {
            foreach (ReservedUnionKeyAttribute reservation in type.GetCustomAttributes<ReservedUnionKeyAttribute>(inherit: false))
            {
                foreach (UnionAttribute union in unionAttributes)
                {
                    if (union.Key == reservation.Key)
                    {
                        throw new Resolvers.MessagePackDynamicUnionResolverException(
                            $"Union key {union.Key} used by [Union({union.Key}, typeof({union.SubType}))] is reserved by [ReservedUnionKey({reservation.Key})] on '{type}'{FormatReason(reservation.Reason)}.");
                    }
                }
            }
        }

        /// <summary>
        /// Verifies that no member of an enum uses a reserved value or name.
        /// </summary>
        /// <param name="enumType">The enum type.</param>
        /// <param name="ignoreCase"><see langword="true" /> if the formatter ignores case when it deserializes names, so that names that differ only by case are in conflict too.</param>
        /// <exception cref="MessagePackSerializationException">Thrown if a member uses a reserved value or name.</exception>
        internal static void ValidateEnum(Type enumType, bool ignoreCase)
        {
            ReservedEnumValueAttribute[] reservations = enumType.GetCustomAttributes<ReservedEnumValueAttribute>(inherit: false).ToArray();
            if (reservations.Length == 0)
            {
                return;
            }

            TypeCode underlyingType = Type.GetTypeCode(Enum.GetUnderlyingType(enumType));
            bool isUnsigned = underlyingType is TypeCode.Byte or TypeCode.UInt16 or TypeCode.UInt32 or TypeCode.UInt64;
            bool isFlags = enumType.IsDefined(typeof(FlagsAttribute), inherit: false);
            StringComparison nameComparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            foreach (FieldInfo member in enumType.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Static))
            {
                object constantValue = member.GetRawConstantValue()!;
                ulong memberBits = isUnsigned ? Convert.ToUInt64(constantValue) : unchecked((ulong)Convert.ToInt64(constantValue));

                // EnumAsStringFormatter<T> serializes this name instead of the member's own name.
                string? serializedName = member.GetCustomAttribute<EnumMemberAttribute>() is { IsValueSetExplicitly: true, Value: string value } ? value : null;

                foreach (ReservedEnumValueAttribute reservation in reservations)
                {
                    string? conflict = null;
                    if (reservation.Value is long reservedValue && IsInRange(reservedValue, underlyingType) && UsesReservedBits(memberBits, unchecked((ulong)reservedValue), isFlags))
                    {
                        // Print the value as the enum declares it, which for a ulong may differ from how the attribute has to express it.
                        conflict = $"value {(isUnsigned ? unchecked((ulong)reservedValue).ToString() : reservedValue.ToString())}";
                    }
                    else if (reservation.Name is not null && (reservation.Name.Equals(member.Name, nameComparison) || reservation.Name.Equals(serializedName, nameComparison)))
                    {
                        conflict = $"name '{reservation.Name}'";
                    }

                    if (conflict is not null)
                    {
                        string[] arguments = new[] { reservation.Value?.ToString(), reservation.Name is null ? null : Quote(reservation.Name) }.Where(a => a is not null).ToArray()!;
                        throw new MessagePackSerializationException(
                            $"Enum {conflict} used by '{enumType}.{member.Name}' is reserved by [ReservedEnumValue({string.Join(", ", arguments)})] on '{enumType}'{FormatReason(reservation.Reason)}.");
                    }
                }
            }
        }

        /// <devremarks>
        /// Keep this in sync with ReservationAnalysis.UsesReservedBits in the analyzer.
        /// </devremarks>
        private static bool UsesReservedBits(ulong memberBits, ulong reservedBits, bool isFlags)
            => memberBits == reservedBits || (isFlags && reservedBits != 0 && (memberBits & reservedBits) == reservedBits);

        /// <summary>
        /// Checks whether a reserved value can be represented by the enum's underlying type.
        /// </summary>
        /// <devremarks>
        /// Keep this in sync with ReservationAnalysis.IsInRange in the analyzer, which warns about values that are out of range.
        /// </devremarks>
        private static bool IsInRange(long value, TypeCode underlyingType) => underlyingType switch
        {
            TypeCode.SByte => value is >= sbyte.MinValue and <= sbyte.MaxValue,
            TypeCode.Byte => value is >= byte.MinValue and <= byte.MaxValue,
            TypeCode.Int16 => value is >= short.MinValue and <= short.MaxValue,
            TypeCode.UInt16 => value is >= ushort.MinValue and <= ushort.MaxValue,
            TypeCode.Int32 => value is >= int.MinValue and <= int.MaxValue,
            TypeCode.UInt32 => value is >= uint.MinValue and <= uint.MaxValue,

            // Every value is valid for a long, and a ulong is reserved by its bit pattern.
            _ => true,
        };

        private static string Quote(string value) => $"\"{value}\"";

        private static string FormatReason(string? reason) => string.IsNullOrEmpty(reason) ? string.Empty : $" ({reason})";
    }
}
