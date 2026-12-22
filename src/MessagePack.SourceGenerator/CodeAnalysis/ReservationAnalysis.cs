// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace MessagePack.SourceGenerator.CodeAnalysis;

/// <summary>
/// Reports the reuse of keys, enum values and enum names that are reserved by
/// <c>ReservedKeyAttribute</c>, <c>ReservedUnionKeyAttribute</c> or <c>ReservedEnumValueAttribute</c>.
/// </summary>
/// <remarks>
/// <para>
/// This is separate from <see cref="TypeCollector"/> because reservations matter for more types than those we generate source for,
/// such as contractless types, types that suppress source generation and enums that no other type refers to.
/// </para>
/// <para>
/// ReservationValidator in the MessagePack library implements the same rules for the formatters that are created at runtime.
/// </para>
/// </remarks>
internal sealed class ReservationAnalysis
{
    private readonly INamedTypeSymbol type;
    private readonly ReferenceSymbols typeReferences;
    private readonly Lazy<bool> generatesMapModeFormatters;
    private readonly Action<Diagnostic> reportDiagnostic;
    private readonly CancellationToken cancellationToken;

    private ReservationAnalysis(INamedTypeSymbol type, ReferenceSymbols typeReferences, Lazy<bool> generatesMapModeFormatters, Action<Diagnostic> reportDiagnostic, CancellationToken cancellationToken)
    {
        this.type = type;
        this.typeReferences = typeReferences;
        this.generatesMapModeFormatters = generatesMapModeFormatters;
        this.reportDiagnostic = reportDiagnostic;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>
    /// Analyzes the reservations that apply to a type.
    /// </summary>
    /// <param name="type">The type definition to analyze.</param>
    /// <param name="typeReferences">The well-known symbols. The attributes that are missing from the referenced version of MessagePack.Annotations are skipped.</param>
    /// <param name="generatesMapModeFormatters">Whether the project has a source generated resolver with <c>UseMapMode = true</c>. It is evaluated only for types with reservations.</param>
    /// <param name="reportDiagnostic">Receives the diagnostics.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    internal static void Analyze(INamedTypeSymbol type, ReferenceSymbols typeReferences, Lazy<bool> generatesMapModeFormatters, Action<Diagnostic> reportDiagnostic, CancellationToken cancellationToken)
    {
        ReservationAnalysis analysis = new(type, typeReferences, generatesMapModeFormatters, reportDiagnostic, cancellationToken);
        switch (type.TypeKind)
        {
            case TypeKind.Class:
                analysis.AnalyzeMemberKeys();
                analysis.AnalyzeUnionKeys();
                break;
            case TypeKind.Struct:
                analysis.AnalyzeMemberKeys();
                break;
            case TypeKind.Interface:
                analysis.AnalyzeUnionKeys();
                break;
            case TypeKind.Enum:
                analysis.AnalyzeEnum();
                break;
        }
    }

    private static bool HasAttribute(ISymbol symbol, INamedTypeSymbol? attributeType) => GetAttributes(symbol, attributeType).Any();

    private static IEnumerable<AttributeData> GetAttributes(ISymbol symbol, INamedTypeSymbol? attributeType)
        => attributeType is null ? Array.Empty<AttributeData>() : symbol.GetAttributes().Where(a => a.AttributeClass.ApproximatelyEqual(attributeType));

    private static object? GetFirstArgument(AttributeData attribute)
        => attribute.ConstructorArguments is [{ Kind: not TypedConstantKind.Array, Value: object value }, ..] ? value : null;

    private static IEnumerable<INamedTypeSymbol> EnumerateSelfAndBaseTypes(INamedTypeSymbol type) => type.EnumerateBaseType().Prepend(type);

    private static Location? GetSourceLocation(ISymbol symbol) => symbol.Locations.FirstOrDefault(l => l.IsInSource);

    private static string DescribeMemberKey(int? intKey, string? stringKey) => intKey is not null ? $"Member key {intKey}" : $"Member key \"{stringKey}\"";

    private static string FormatReason(AttributeData reservation)
        => reservation.GetSingleNamedArgumentValue(Constants.ReservationReasonPropertyName) is string { Length: > 0 } reason ? $" ({reason})" : string.Empty;

    /// <summary>
    /// Checks whether a value can be represented by an enum's underlying type.
    /// </summary>
    /// <devremarks>
    /// Keep this in sync with ReservationValidator.IsInRange in the MessagePack library.
    /// </devremarks>
    private static bool IsInRange(long value, SpecialType underlyingType) => underlyingType switch
    {
        SpecialType.System_SByte => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        SpecialType.System_Byte => value is >= byte.MinValue and <= byte.MaxValue,
        SpecialType.System_Int16 => value is >= short.MinValue and <= short.MaxValue,
        SpecialType.System_UInt16 => value is >= ushort.MinValue and <= ushort.MaxValue,
        SpecialType.System_Int32 => value is >= int.MinValue and <= int.MaxValue,
        SpecialType.System_UInt32 => value is >= uint.MinValue and <= uint.MaxValue,

        // Every value is valid for a long, and a ulong is reserved by its bit pattern.
        _ => true,
    };

    /// <devremarks>
    /// Keep this in sync with ReservationValidator.UsesReservedBits in the MessagePack library.
    /// </devremarks>
    private static bool UsesReservedBits(ulong memberBits, ulong reservedBits, bool isFlags)
        => memberBits == reservedBits || (isFlags && reservedBits != 0 && (memberBits & reservedBits) == reservedBits);

    private void AnalyzeMemberKeys()
    {
        foreach (MemberKeyConflict conflict in this.FindMemberKeyConflicts(this.type))
        {
            // Report each conflict only once, on the type that introduces it by declaring the member or the reservation.
            Location? location;
            if (SymbolEqualityComparer.Default.Equals(conflict.Member.ContainingType, this.type))
            {
                location = GetSourceLocation(conflict.Member);
            }
            else if (SymbolEqualityComparer.Default.Equals(conflict.Reservation.DeclaringType, this.type))
            {
                location = this.GetLocation(conflict.Reservation.Attribute);
            }
            else if (this.type.BaseType is { } baseType
                && SymbolEqualityComparer.Default.Equals(baseType.ContainingAssembly, this.type.ContainingAssembly)
                && this.FindMemberKeyConflicts(baseType).Any(conflict.IsSameAs))
            {
                continue;
            }
            else
            {
                // The base types declare both, but it takes the serialization mode of this type to bring them into conflict,
                // or the base type is in another assembly.
                location = GetSourceLocation(this.type);
            }

            this.Report(
                MsgPack00xMessagePackAnalyzer.ReservedKeyReused,
                location,
                DescribeMemberKey(conflict.Reservation.IntKey, conflict.Reservation.StringKey),
                conflict.Reservation.DeclaringType.ToDisplayString(),
                FormatReason(conflict.Reservation.Attribute));
        }

        this.AnalyzeMemberKeyReservations();
    }

    /// <summary>
    /// Reports reservations on this type that are unlikely to do what was intended.
    /// </summary>
    private void AnalyzeMemberKeyReservations()
    {
        KeyReservation[] reservations = this.GetMemberKeyReservations(this.type).ToArray();
        if (reservations.Length == 0)
        {
            return;
        }

        MemberKey[] memberKeys = this.GetMemberKeys(this.type).ToArray();

        // When neither attribute is present, the type may be serialized in a mode we cannot know,
        // or it may be the base of types that define their own mode.
        // In map mode, a type with integer keys is serialized with either those or the names of its members.
        bool mayUseBothKeyTypes = this.GetContractKind(this.type, out _) switch
        {
            ContractKind.None => true,
            ContractKind.KeyAttributes => this.HasMapModeFormatter(this.type),
            _ => false,
        };
        bool? usesIntKeys = mayUseBothKeyTypes || memberKeys.Length == 0 ? null : memberKeys[0].IntKey is not null;

        bool isUnion = HasAttribute(this.type, this.typeReferences.UnionAttribute);
        HashSet<int> knownUnionKeys = new(
            GetAttributes(this.type, this.typeReferences.UnionAttribute)
            .Concat(GetAttributes(this.type, this.typeReferences.ReservedUnionKeyAttribute))
            .Select(GetFirstArgument)
            .OfType<int>());

        HashSet<object> observedKeys = new();
        foreach (KeyReservation reservation in reservations)
        {
            if (!observedKeys.Add((object?)reservation.IntKey ?? reservation.StringKey!))
            {
                this.Report(
                    MsgPack00xMessagePackAnalyzer.DuplicateReservation,
                    this.GetLocation(reservation.Attribute),
                    DescribeMemberKey(reservation.IntKey, reservation.StringKey),
                    this.type.ToDisplayString());
            }
            else if (isUnion && reservation.IntKey is int intKey && !knownUnionKeys.Contains(intKey) && !memberKeys.Any(m => m.IntKey is not null))
            {
                // Reserving a member key on a type without any is suspicious when it also has union keys.
                // We do not suggest reserving a union key that is still in use, because that cannot have been the intent.
                this.reportDiagnostic(Diagnostic.Create(
                    MsgPack00xMessagePackAnalyzer.ReservedKeyOnUnionBase,
                    this.GetLocation(reservation.Attribute),
                    ImmutableDictionary<string, string?>.Empty.Add(MsgPack00xMessagePackAnalyzer.ChangeToReservedUnionKeyPropertyName, null),
                    intKey,
                    this.type.ToDisplayString()));
            }
            else if (usesIntKeys is not null && usesIntKeys != (reservation.IntKey is not null))
            {
                this.Report(
                    MsgPack00xMessagePackAnalyzer.ReservedKeyTypeMismatch,
                    this.GetLocation(reservation.Attribute),
                    DescribeMemberKey(reservation.IntKey, reservation.StringKey),
                    this.type.ToDisplayString(),
                    usesIntKeys.Value ? "integer" : "string");
            }
        }
    }

    private void AnalyzeUnionKeys()
    {
        AttributeData[] reservations = GetAttributes(this.type, this.typeReferences.ReservedUnionKeyAttribute).ToArray();
        if (reservations.Length == 0)
        {
            return;
        }

        AttributeData[] unions = GetAttributes(this.type, this.typeReferences.UnionAttribute).ToArray();
        Dictionary<int, AttributeData> reservationsByKey = new();
        foreach (AttributeData reservation in reservations)
        {
            if (GetFirstArgument(reservation) is not int key)
            {
                continue;
            }

            if (reservationsByKey.ContainsKey(key))
            {
                this.Report(MsgPack00xMessagePackAnalyzer.DuplicateReservation, this.GetLocation(reservation), $"Union key {key}", this.type.ToDisplayString());
                continue;
            }

            reservationsByKey.Add(key, reservation);
            if (unions.Length == 0)
            {
                this.Report(MsgPack00xMessagePackAnalyzer.ReservedUnionKeyWithoutUnion, this.GetLocation(reservation), this.type.ToDisplayString());
            }
        }

        foreach (AttributeData union in unions)
        {
            if (GetFirstArgument(union) is int key && reservationsByKey.TryGetValue(key, out AttributeData? reservation))
            {
                this.Report(MsgPack00xMessagePackAnalyzer.ReservedKeyReused, this.GetLocation(union), $"Union key {key}", this.type.ToDisplayString(), FormatReason(reservation));
            }
        }
    }

    private void AnalyzeEnum()
    {
        EnumReservation[] reservations = GetAttributes(this.type, this.typeReferences.ReservedEnumValueAttribute).Select(EnumReservation.Create).ToArray();
        if (reservations.Length == 0 || this.type.EnumUnderlyingType is not { } underlyingType)
        {
            return;
        }

        string typeName = this.type.ToDisplayString();
        bool isUnsigned = underlyingType.SpecialType is SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64;
        bool isFlags = this.type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");

        // Print values as the enum declares them, which for a ulong may differ from how the attribute has to express them.
        string DescribeValue(long value) => $"Enum value {(isUnsigned && IsInRange(value, underlyingType.SpecialType) ? unchecked((ulong)value).ToString() : value.ToString())}";
        static string DescribeName(string name) => $"Enum name '{name}'";

        foreach (IFieldSymbol member in this.type.GetMembers().OfType<IFieldSymbol>())
        {
            this.cancellationToken.ThrowIfCancellationRequested();
            if (!member.HasConstantValue || member.ConstantValue is null)
            {
                continue;
            }

            ulong memberBits = isUnsigned ? Convert.ToUInt64(member.ConstantValue) : unchecked((ulong)Convert.ToInt64(member.ConstantValue));
            string? serializedName = GetAttributes(member, this.typeReferences.EnumMemberAttribute).FirstOrDefault()?.GetSingleNamedArgumentValue("Value") as string;

            EnumReservation? valueConflict = reservations.FirstOrDefault(r => r.Value is long value && IsInRange(value, underlyingType.SpecialType) && UsesReservedBits(memberBits, unchecked((ulong)value), isFlags));
            if (valueConflict is not null)
            {
                this.Report(MsgPack00xMessagePackAnalyzer.ReservedKeyReused, GetSourceLocation(member), DescribeValue(valueConflict.Value!.Value), typeName, FormatReason(valueConflict.Attribute));
            }

            // One diagnostic is enough if the same reservation covers both the value and the name of this member.
            EnumReservation? nameConflict = reservations.FirstOrDefault(r => r.Name is not null && (r.Name == member.Name || r.Name == serializedName));
            if (nameConflict is not null && nameConflict != valueConflict)
            {
                this.Report(MsgPack00xMessagePackAnalyzer.ReservedKeyReused, GetSourceLocation(member), DescribeName(nameConflict.Name!), typeName, FormatReason(nameConflict.Attribute));
            }

            if (nameConflict is null)
            {
                foreach (EnumReservation reservation in reservations)
                {
                    if (reservation.Name is not null && (reservation.Name.Equals(member.Name, StringComparison.OrdinalIgnoreCase) || reservation.Name.Equals(serializedName, StringComparison.OrdinalIgnoreCase)))
                    {
                        this.Report(MsgPack00xMessagePackAnalyzer.ReservedEnumNameDiffersByCase, this.GetLocation(reservation.Attribute), reservation.Name, typeName, member.Name);
                    }
                }
            }
        }

        HashSet<long> observedValues = new();
        HashSet<string> observedNames = new(StringComparer.Ordinal);
        foreach (EnumReservation reservation in reservations)
        {
            Location? location = this.GetLocation(reservation.Attribute);
            if (reservation.Value is long value)
            {
                if (!observedValues.Add(value))
                {
                    this.Report(MsgPack00xMessagePackAnalyzer.DuplicateReservation, location, DescribeValue(value), typeName);
                }
                else if (!IsInRange(value, underlyingType.SpecialType))
                {
                    this.Report(MsgPack00xMessagePackAnalyzer.ReservedEnumValueOutOfRange, location, value, typeName, underlyingType.ToDisplayString());
                }
            }

            if (reservation.Name is not null && !observedNames.Add(reservation.Name))
            {
                this.Report(MsgPack00xMessagePackAnalyzer.DuplicateReservation, location, DescribeName(reservation.Name), typeName);
            }
        }
    }

    private Location? GetLocation(AttributeData attribute) => attribute.ApplicationSyntaxReference?.GetSyntax(this.cancellationToken).GetLocation();

    private void Report(DiagnosticDescriptor descriptor, Location? location, params object[] messageArgs) => this.reportDiagnostic(Diagnostic.Create(descriptor, location, messageArgs));

    /// <summary>
    /// Gets the reservations that a type declares, not including those it inherits.
    /// </summary>
    private IEnumerable<KeyReservation> GetMemberKeyReservations(INamedTypeSymbol declaringType)
    {
        foreach (AttributeData attribute in GetAttributes(declaringType, this.typeReferences.ReservedKeyAttribute))
        {
            switch (GetFirstArgument(attribute))
            {
                case int intKey:
                    yield return new KeyReservation(declaringType, attribute, intKey, null);
                    break;
                case string stringKey:
                    yield return new KeyReservation(declaringType, attribute, null, stringKey);
                    break;
            }
        }
    }

    private IEnumerable<MemberKeyConflict> FindMemberKeyConflicts(INamedTypeSymbol serializedType)
    {
        this.cancellationToken.ThrowIfCancellationRequested();

        // Roslyn does not include inherited attributes, so we have to look at each base type.
        KeyReservation[] reservations = EnumerateSelfAndBaseTypes(serializedType).SelectMany(this.GetMemberKeyReservations).ToArray();
        if (reservations.Length == 0)
        {
            yield break;
        }

        foreach (MemberKey memberKey in this.GetMemberKeys(serializedType))
        {
            KeyReservation? reservation = reservations.FirstOrDefault(r => r.IntKey is not null ? r.IntKey == memberKey.IntKey : r.StringKey == memberKey.StringKey);
            if (reservation is not null)
            {
                yield return new MemberKeyConflict(memberKey.Member, reservation);
            }
        }
    }

    private ContractKind GetContractKind(INamedTypeSymbol serializedType, out AttributeData? contractAttribute)
    {
        // MessagePackObjectAttribute is inherited.
        contractAttribute = EnumerateSelfAndBaseTypes(serializedType).SelectMany(t => GetAttributes(t, this.typeReferences.MessagePackObjectAttribute)).FirstOrDefault();
        if (contractAttribute is not null)
        {
            return GetFirstArgument(contractAttribute) is true ? ContractKind.MemberNames : ContractKind.KeyAttributes;
        }

        return HasAttribute(serializedType, this.typeReferences.DataContractAttribute) ? ContractKind.DataContract : ContractKind.None;
    }

    /// <summary>
    /// Checks whether a type has a source generated formatter that uses map mode because of the options of the resolver.
    /// </summary>
    private bool HasMapModeFormatter(INamedTypeSymbol serializedType)
        => GetAttributes(serializedType, this.typeReferences.MessagePackObjectAttribute).FirstOrDefault() is { } contractAttribute // must not be inherited
        && contractAttribute.GetSingleNamedArgumentValue(Constants.SuppressSourceGenerationPropertyName) is not true
        && this.generatesMapModeFormatters.Value;

    /// <summary>
    /// Gets the keys that the members of a type are serialized with.
    /// </summary>
    /// <param name="serializedType">The type to be serialized.</param>
    /// <returns>The members and their keys. Inherited members are included.</returns>
    /// <remarks>
    /// This does not include members with an attribute that derives from <c>KeyAttribute</c>,
    /// nor the qualified keys that contractless serialization uses for members that are hidden with the <see langword="new" /> keyword.
    /// Those are only checked at runtime.
    /// </remarks>
    private IEnumerable<MemberKey> GetMemberKeys(INamedTypeSymbol serializedType)
    {
        ContractKind contractKind = this.GetContractKind(serializedType, out AttributeData? contractAttribute);
        bool allowPrivate = contractAttribute?.GetSingleNamedArgumentValue(Constants.AllowPrivatePropertyName) is true;
        bool hasMapModeFormatter = this.HasMapModeFormatter(serializedType);

        foreach (ISymbol member in serializedType.GetAllMembers())
        {
            if (member is not (IFieldSymbol or IPropertySymbol { IsIndexer: false })
                || member.IsStatic || member.IsOverride || member.IsImplicitlyDeclared
                || HasAttribute(member, this.typeReferences.IgnoreAttribute) || HasAttribute(member, this.typeReferences.IgnoreDataMemberAttribute))
            {
                continue;
            }

            object? key = GetAttributes(member, this.typeReferences.KeyAttribute).Select(GetFirstArgument).FirstOrDefault();
            switch (contractKind)
            {
                case ContractKind.KeyAttributes:
                    // In map mode, source generated formatters use the names of members that have no string key.
                    // Formatters that are created at runtime do not know about this setting and use the integer keys, so either may be in use.
                    string? name = hasMapModeFormatter && (allowPrivate || member.DeclaredAccessibility == Accessibility.Public) ? member.Name : null;
                    if (key is not null || name is not null)
                    {
                        yield return new MemberKey(member, key as int?, key as string ?? name);
                    }

                    break;

                case ContractKind.MemberNames:
                    if (allowPrivate || member.DeclaredAccessibility == Accessibility.Public)
                    {
                        yield return new MemberKey(member, null, key as string ?? member.Name);
                    }

                    break;

                case ContractKind.DataContract:
                    if (GetAttributes(member, this.typeReferences.DataMemberAttribute).FirstOrDefault() is { } dataMember)
                    {
                        yield return dataMember.GetSingleNamedArgumentValue("Order") is int order
                            ? new MemberKey(member, order, null)
                            : new MemberKey(member, null, dataMember.GetSingleNamedArgumentValue("Name") as string ?? member.Name);
                    }

                    break;

                case ContractKind.None:
                    // The type may be serialized by a contractless resolver, which uses the names of its members.
                    // But it may also be the base of a type with a contract, to which it contributes the keys of its members.
                    // A string key takes precedence over the name because reservations could apply to either and we want no false positives.
                    string? stringKey = key as string ?? (this.IsSerializedWithoutContract(serializedType, member) ? member.Name : null);
                    if (key is int || stringKey is not null)
                    {
                        yield return new MemberKey(member, key as int?, stringKey);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Checks whether a member is serialized by the contractless resolver.
    /// </summary>
    /// <remarks>
    /// Members that cannot be deserialized are not serialized either.
    /// </remarks>
    private bool IsSerializedWithoutContract(INamedTypeSymbol serializedType, ISymbol member)
    {
        return member switch
        {
            IPropertySymbol property => property.SetMethod?.DeclaredAccessibility == Accessibility.Public || (property.GetMethod?.DeclaredAccessibility == Accessibility.Public && IsConstructorParameter()),
            IFieldSymbol { DeclaredAccessibility: Accessibility.Public } field => (!field.IsReadOnly || IsConstructorParameter()) && !field.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.NonSerializedAttribute"),
            _ => false,
        };

        bool IsConstructorParameter() => serializedType.InstanceConstructors.Any(ctor =>
            (ctor.DeclaredAccessibility == Accessibility.Public || HasAttribute(ctor, this.typeReferences.SerializationConstructorAttribute))
            && ctor.Parameters.Any(p => p.Name.Equals(member.Name, StringComparison.OrdinalIgnoreCase)));
    }

    private enum ContractKind
    {
        /// <summary>
        /// No attribute defines how the type is serialized.
        /// </summary>
        None,

        /// <summary>
        /// The type has <c>[MessagePackObject]</c> and its members have <c>[Key]</c> attributes.
        /// </summary>
        KeyAttributes,

        /// <summary>
        /// The type has <c>[MessagePackObject(keyAsPropertyName: true)]</c>.
        /// </summary>
        MemberNames,

        /// <summary>
        /// The type has <c>[DataContract]</c> and its members have <c>[DataMember]</c> attributes.
        /// </summary>
        DataContract,
    }

    private record KeyReservation(INamedTypeSymbol DeclaringType, AttributeData Attribute, int? IntKey, string? StringKey);

    private record MemberKey(ISymbol Member, int? IntKey, string? StringKey);

    private record MemberKeyConflict(ISymbol Member, KeyReservation Reservation)
    {
        internal bool IsSameAs(MemberKeyConflict other)
            => SymbolEqualityComparer.Default.Equals(this.Member, other.Member)
            && this.Reservation.IntKey == other.Reservation.IntKey
            && this.Reservation.StringKey == other.Reservation.StringKey;
    }

    private record EnumReservation(AttributeData Attribute, long? Value, string? Name)
    {
        internal static EnumReservation Create(AttributeData attribute) => new(
            attribute,
            attribute.ConstructorArguments.Select(a => a.Value).OfType<long>().Cast<long?>().FirstOrDefault(),
            attribute.ConstructorArguments.Select(a => a.Value).OfType<string>().FirstOrDefault());
    }
}
