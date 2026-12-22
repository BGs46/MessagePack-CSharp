// Copyright (c) All contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using MessagePack.Formatters;

namespace MessagePack.Internal
{
    internal static class ResolverUtilities
    {
        internal static IMessagePackFormatter ActivateFormatter(Type formatterType, object?[]? args = null)
        {
            if (args == null || args.Length == 0)
            {
                if (formatterType.GetConstructor(Type.EmptyTypes) is ConstructorInfo ctor)
                {
                    return (IMessagePackFormatter)ctor.Invoke(Array.Empty<object>());
                }
                else if (FetchSingletonField(formatterType) is FieldInfo instance)
                {
                    return (IMessagePackFormatter)(instance.GetValue(null) ?? throw new InvalidOperationException($"{instance.ReflectedType?.FullName}.{instance.Name} return null."));
                }
                else
                {
                    throw new MessagePackSerializationException($"The {formatterType.FullName} formatter has no default constructor nor implements the singleton pattern.");
                }
            }
            else
            {
                return (IMessagePackFormatter)Activator.CreateInstance(formatterType, args)!;
            }
        }

        /// <summary>
        /// Creates a generic formatter for an enum type.
        /// </summary>
        /// <param name="genericFormatterType">The generic type definition of the formatter.</param>
        /// <param name="enumType">The enum to be formatted.</param>
        /// <param name="args">The arguments to pass to the formatter's constructor.</param>
        /// <returns>The formatter.</returns>
        /// <remarks>
        /// The constructors of these formatters throw when the enum reuses a reserved value or name.
        /// This method lets that exception through without wrapping it in a <see cref="TargetInvocationException"/>, so users see the relevant message.
        /// </remarks>
        internal static IMessagePackFormatter ActivateEnumFormatter(Type genericFormatterType, Type enumType, params object?[] args)
        {
            try
            {
                // Without arguments, the overload that takes only a type is cheaper because it does not have to search for a matching constructor.
                Type formatterType = genericFormatterType.MakeGenericType(enumType);
                return (IMessagePackFormatter)(args.Length == 0 ? Activator.CreateInstance(formatterType) : Activator.CreateInstance(formatterType, args))!;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw; // unreachable
            }
        }

        internal static FieldInfo? FetchSingletonField(Type formatterType)
        {
            if (formatterType.GetField("Instance", BindingFlags.Static | BindingFlags.Public) is FieldInfo fieldInfo && fieldInfo.IsInitOnly)
            {
                return fieldInfo;
            }

            return null;
        }
    }
}
