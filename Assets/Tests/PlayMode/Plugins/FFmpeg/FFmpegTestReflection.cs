using System;
using System.Reflection;

#nullable enable
namespace MajdataPlay.Tests.Plugins.FFmpeg
{
    /// <summary>
    /// Reads and writes non-public fields and invokes non-public methods of the FFmpeg plugin's components, searching the type
    /// hierarchy from the most derived type.
    /// </summary>
    /// <remarks>
    /// Internal members are reached directly through <c>InternalsVisibleTo</c>; this helper is only for private members such as
    /// serialized fields and Unity messages. The plugin's tests keep their own helper so that they need only the plugin, Unity
    /// and NUnit.
    /// </remarks>
    public static class FFmpegTestReflection
    {
        /// <summary>The binding flags for instance members declared on one type.</summary>
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        /// <summary>The binding flags for static members declared on one type.</summary>
        private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>Reads an instance field.</summary>
        /// <typeparam name="T">The field type.</typeparam>
        /// <param name="target">The object that owns the field.</param>
        /// <param name="name">The field name.</param>
        /// <returns>The field value.</returns>
        /// <exception cref="MissingFieldException">No field of that name exists in the type hierarchy.</exception>
        public static T GetField<T>(object target, string name)
        {
            return (T)FindField(target.GetType(), name, InstanceFlags).GetValue(target)!;
        }

        /// <summary>Writes an instance field.</summary>
        /// <param name="target">The object that owns the field.</param>
        /// <param name="name">The field name.</param>
        /// <param name="value">The new value.</param>
        /// <exception cref="MissingFieldException">No field of that name exists in the type hierarchy.</exception>
        public static void SetField(object target, string name, object? value)
        {
            FindField(target.GetType(), name, InstanceFlags).SetValue(target, value);
        }

        /// <summary>Reads a static field.</summary>
        /// <typeparam name="T">The field type.</typeparam>
        /// <param name="type">The type that declares the field or derives from its declaring type.</param>
        /// <param name="name">The field name.</param>
        /// <returns>The field value.</returns>
        /// <exception cref="MissingFieldException">No field of that name exists in the type hierarchy.</exception>
        public static T GetStaticField<T>(Type type, string name)
        {
            return (T)FindField(type, name, StaticFlags).GetValue(null)!;
        }

        /// <summary>Writes a static field.</summary>
        /// <param name="type">The type that declares the field or derives from its declaring type.</param>
        /// <param name="name">The field name.</param>
        /// <param name="value">The new value.</param>
        /// <exception cref="MissingFieldException">No field of that name exists in the type hierarchy.</exception>
        public static void SetStaticField(Type type, string name, object? value)
        {
            FindField(type, name, StaticFlags).SetValue(null, value);
        }

        /// <summary>Invokes an instance method whose parameters accept the arguments.</summary>
        /// <param name="target">The object to invoke the method on.</param>
        /// <param name="name">The method name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The return value, or null for a void method.</returns>
        /// <exception cref="MissingMethodException">No matching method exists in the type hierarchy.</exception>
        /// <exception cref="TargetInvocationException">The method threw.</exception>
        public static object? Invoke(object target, string name, params object?[] arguments)
        {
            return FindMethod(target.GetType(), name, InstanceFlags, arguments).Invoke(target, arguments);
        }

        /// <summary>Invokes a static method whose parameters accept the arguments.</summary>
        /// <param name="type">The type that declares the method or derives from its declaring type.</param>
        /// <param name="name">The method name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The return value, or null for a void method.</returns>
        /// <exception cref="MissingMethodException">No matching method exists in the type hierarchy.</exception>
        /// <exception cref="TargetInvocationException">The method threw.</exception>
        public static object? InvokeStatic(Type type, string name, params object?[] arguments)
        {
            return FindMethod(type, name, StaticFlags, arguments).Invoke(null, arguments);
        }

        /// <summary>Invokes a static method whose parameters accept the arguments and returns its result.</summary>
        /// <typeparam name="T">The return type.</typeparam>
        /// <param name="type">The type that declares the method or derives from its declaring type.</param>
        /// <param name="name">The method name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>The return value.</returns>
        /// <exception cref="MissingMethodException">No matching method exists in the type hierarchy.</exception>
        /// <exception cref="TargetInvocationException">The method threw.</exception>
        public static T InvokeStatic<T>(Type type, string name, params object?[] arguments)
        {
            return (T)InvokeStatic(type, name, arguments)!;
        }

        /// <summary>Finds a field in a type or one of its base types.</summary>
        /// <param name="type">The most derived type to search.</param>
        /// <param name="name">The field name.</param>
        /// <param name="flags">The binding flags of one type level.</param>
        /// <returns>The field.</returns>
        /// <exception cref="MissingFieldException">No field of that name exists in the type hierarchy.</exception>
        private static FieldInfo FindField(Type type, string name, BindingFlags flags)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                var field = current.GetField(name, flags);
                if (field is not null)
                {
                    return field;
                }
            }

            throw new MissingFieldException(type.FullName, name);
        }

        /// <summary>Finds a non-generic method whose parameters accept the arguments in a type or one of its base types.</summary>
        /// <param name="type">The most derived type to search.</param>
        /// <param name="name">The method name.</param>
        /// <param name="flags">The binding flags of one type level.</param>
        /// <param name="arguments">The arguments the method must accept.</param>
        /// <returns>The method.</returns>
        /// <exception cref="MissingMethodException">No matching method exists in the type hierarchy.</exception>
        private static MethodInfo FindMethod(Type type, string name, BindingFlags flags, object?[] arguments)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                foreach (var candidate in current.GetMethods(flags))
                {
                    if (candidate.Name == name && !candidate.IsGenericMethodDefinition && Accepts(candidate.GetParameters(), arguments))
                    {
                        return candidate;
                    }
                }
            }

            throw new MissingMethodException(type.FullName, name);
        }

        /// <summary>Checks whether a parameter list accepts the arguments.</summary>
        /// <param name="parameters">The parameters of a candidate method.</param>
        /// <param name="arguments">The arguments.</param>
        /// <returns>True when the counts match and every argument is assignable to its parameter.</returns>
        private static bool Accepts(ParameterInfo[] parameters, object?[] arguments)
        {
            if (parameters.Length != arguments.Length)
            {
                return false;
            }

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameterType = parameters[i].ParameterType;
                if (parameterType.IsByRef)
                {
                    parameterType = parameterType.GetElementType()!;
                }

                var argument = arguments[i];
                if (argument is null)
                {
                    if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                    {
                        return false;
                    }

                    continue;
                }

                if (!parameterType.IsInstanceOfType(argument))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
