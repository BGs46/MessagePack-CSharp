// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;

#pragma warning disable SA1402 // File may only contain a single type
#pragma warning disable SA1649 // File name should match first type name

namespace MessagePack
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = true)]
    public class MessagePackObjectAttribute : Attribute
    {
        /// <summary>
        /// Gets a value indicating whether to automatically serialize all internal and public fields and properties using their property name as the key in a map.
        /// </summary>
        public bool KeyAsPropertyName { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="MessagePackObjectAttribute"/> class.
        /// </summary>
        /// <param name="keyAsPropertyName">
        /// <see langword="true" /> to automatically serialize all internal and public fields and properties using their property name as the key in a map;
        /// or <see langword="false" /> to use the <see cref="KeyAttribute"/> attribute to specify the key for each field or property.
        /// </param>
        public MessagePackObjectAttribute(bool keyAsPropertyName = false)
        {
            this.KeyAsPropertyName = keyAsPropertyName;
        }

        /// <summary>
        /// Gets or sets a value indicating whether the source generator should <em>not</em>
        /// generate a formatter for this type at compile-time.
        /// </summary>
        /// <remarks>
        /// By default, source generators will generate a formatter for every type that is annotated with
        /// this attribute to improve startup performance.
        /// However if this leads to malfunctions during code generation or at runtime,
        /// it can be disabled by setting this property to <see langword="true"/>.
        /// When no precompiled formatter is found at runtime, the <c>DynamicObjectResolver</c>
        /// will generate a formatter at runtime instead.
        /// </remarks>
        public bool SuppressSourceGeneration { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether generated formatters should allow non-public members to be serialized and deserialized.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is particularly important to set when <see cref="KeyAsPropertyName"/> is set to <see langword="true" /> if non-public members should be included.
        /// </para>
        /// <para>
        /// This property can also ensure non-public members are serialized by the <c>DynamicObjectResolver</c> so that the application doesn't have to use
        /// <c>DynamicObjectResolverAllowPrivate</c> explicitly for an object to be properly serialized.
        /// </para>
        /// </remarks>
        public bool AllowPrivate { get; set; }
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public class KeyAttribute : Attribute
    {
        public int? IntKey { get; }

        public string? StringKey { get; }

        public KeyAttribute(int x)
        {
            this.IntKey = x;
        }

        public KeyAttribute(string x)
        {
            this.StringKey = x ?? throw new ArgumentNullException(nameof(x));
        }
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public class IgnoreMemberAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Interface | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public class UnionAttribute : Attribute
    {
        /// <summary>
        /// Gets the distinguishing value that identifies a particular subtype.
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// Gets the derived or implementing type.
        /// </summary>
        public Type SubType { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="UnionAttribute"/> class.
        /// </summary>
        /// <param name="key">The distinguishing value that identifies a particular subtype.</param>
        /// <param name="subType">The derived or implementing type.</param>
        public UnionAttribute(int key, Type subType)
        {
            this.Key = key;
            this.SubType = subType ?? throw new ArgumentNullException(nameof(subType));
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="UnionAttribute"/> class.
        /// </summary>
        /// <param name="key">The distinguishing value that identifies a particular subtype.</param>
        /// <param name="subType">The full name (should be assembly qualified) of the derived or implementing type.</param>
        public UnionAttribute(int key, string subType)
        {
            this.Key = key;
            this.SubType = Type.GetType(subType, throwOnError: true);
        }
    }

    /// <summary>
    /// Reserves the key of a member that was removed, so that no other member can use it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Data that was serialized before the member was removed still contains its value.
    /// If the key were assigned to a new, unrelated member, that old value would be deserialized into it.
    /// Reusing a reserved key is a compile-time error (MsgPack019) and is also rejected by the resolvers that build formatters at runtime.
    /// </para>
    /// <para>
    /// A reservation applies to the type that carries this attribute and to all types that derive from it.
    /// It never changes the serialized form.
    /// </para>
    /// <para>
    /// This attribute reserves <em>member</em> keys. Use <see cref="ReservedUnionKeyAttribute"/> to reserve the key of a removed <see cref="UnionAttribute"/>.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = true)]
    public sealed class ReservedKeyAttribute : Attribute
    {
        /// <summary>
        /// Gets the reserved key, if it is an integer.
        /// </summary>
        public int? IntKey { get; }

        /// <summary>
        /// Gets the reserved key, if it is a string.
        /// </summary>
        public string? StringKey { get; }

        /// <summary>
        /// Gets or sets a description of what the key was used for, which is included in the error that is reported when the key is reused.
        /// </summary>
        /// <remarks>
        /// Consider recording the type and name of the removed member, where its data went, and when it was removed.
        /// </remarks>
        public string? Reason { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedKeyAttribute"/> class
        /// that reserves an integer key.
        /// </summary>
        /// <param name="key">The key of the removed member.</param>
        public ReservedKeyAttribute(int key)
        {
            this.IntKey = key;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedKeyAttribute"/> class
        /// that reserves a string key.
        /// </summary>
        /// <param name="key">
        /// The key of the removed member.
        /// When member names are used as keys (<see cref="MessagePackObjectAttribute.KeyAsPropertyName"/> or a contractless resolver), this is the name of the removed member.
        /// </param>
        public ReservedKeyAttribute(string key)
        {
            this.StringKey = key ?? throw new ArgumentNullException(nameof(key));
        }
    }

    /// <summary>
    /// Reserves the key of a <see cref="UnionAttribute"/> that was removed, so that no other subtype can use it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Data that was serialized before the subtype was removed still contains its key.
    /// If the key were assigned to another subtype, the old data would be deserialized as that subtype.
    /// Reusing a reserved key is a compile-time error (MsgPack019) and is also rejected by <c>DynamicUnionResolver</c>.
    /// </para>
    /// <para>
    /// A reservation does not change how existing data is read: a union key without a matching <see cref="UnionAttribute"/> is still deserialized as <see langword="null"/>.
    /// </para>
    /// <para>
    /// This attribute reserves <em>union</em> keys. Use <see cref="ReservedKeyAttribute"/> to reserve the key of a removed member.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Interface | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class ReservedUnionKeyAttribute : Attribute
    {
        /// <summary>
        /// Gets the reserved union key.
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// Gets or sets a description of what the key was used for, which is included in the error that is reported when the key is reused.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedUnionKeyAttribute"/> class.
        /// </summary>
        /// <param name="key">The key of the removed <see cref="UnionAttribute"/>.</param>
        public ReservedUnionKeyAttribute(int key)
        {
            this.Key = key;
        }
    }

    /// <summary>
    /// Reserves the value and/or the name of an enum member that was removed, so that no other member can use it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Enums are serialized as numbers by default and as names by <c>DynamicEnumAsStringResolver</c>.
    /// Old data would be deserialized as an unrelated member if that member reused the number or the name, respectively.
    /// Reserving both with <see cref="ReservedEnumValueAttribute(long, string)"/> is recommended.
    /// Reusing either one is a compile-time error (MsgPack019) and is also rejected by the enum formatters that are created at runtime.
    /// </para>
    /// <para>
    /// In an enum with <see cref="FlagsAttribute"/>, a member that contains all the bits of a (non-zero) reserved value is also considered to reuse it.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Enum, AllowMultiple = true, Inherited = false)]
    public sealed class ReservedEnumValueAttribute : Attribute
    {
        /// <summary>
        /// Gets the reserved value, if any.
        /// </summary>
        public long? Value { get; }

        /// <summary>
        /// Gets the reserved name, if any.
        /// </summary>
        public string? Name { get; }

        /// <summary>
        /// Gets or sets a description of what the enum member was used for, which is included in the error that is reported when its value or name is reused.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedEnumValueAttribute"/> class
        /// that reserves only a value.
        /// </summary>
        /// <param name="value"><inheritdoc cref="ReservedEnumValueAttribute(long, string)" path="/param[@name='value']"/></param>
        public ReservedEnumValueAttribute(long value)
        {
            this.Value = value;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedEnumValueAttribute"/> class
        /// that reserves only a name.
        /// </summary>
        /// <param name="name"><inheritdoc cref="ReservedEnumValueAttribute(long, string)" path="/param[@name='name']"/></param>
        public ReservedEnumValueAttribute(string name)
        {
            this.Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ReservedEnumValueAttribute"/> class
        /// that reserves both a value and a name.
        /// </summary>
        /// <param name="value">
        /// The value of the removed enum member.
        /// For an enum based on <see cref="ulong"/>, cast values above <see cref="long.MaxValue"/> with <c>unchecked((long)value)</c>.
        /// </param>
        /// <param name="name">
        /// The name of the removed enum member.
        /// If the member had an <c>[EnumMember(Value = "...")]</c> attribute, reserve that value because it is the name that was serialized.
        /// </param>
        public ReservedEnumValueAttribute(long value, string name)
        {
            this.Value = value;
            this.Name = name ?? throw new ArgumentNullException(nameof(name));
        }
    }

    [AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false, Inherited = true)]
    public class SerializationConstructorAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum | AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.ReturnValue, AllowMultiple = false, Inherited = true)]
    public class MessagePackFormatterAttribute : Attribute
    {
        public Type FormatterType { get; }

        public object?[]? Arguments { get; }

        public MessagePackFormatterAttribute(Type formatterType)
        {
            this.FormatterType = formatterType ?? throw new ArgumentNullException(nameof(formatterType));
        }

        public MessagePackFormatterAttribute(Type formatterType, params object?[]? arguments)
        {
            this.FormatterType = formatterType ?? throw new ArgumentNullException(nameof(formatterType));
            this.Arguments = arguments;
        }
    }
}
