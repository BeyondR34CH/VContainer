using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace VContainer
{
    public static class IObjectResolverExtensions
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T Resolve<T>(this IObjectResolver resolver, object key = null) => (T)resolver.Resolve(typeof(T), key);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T CreateInstance<T>(this IObjectResolver resolver, Ownership ownership = Ownership.External)
        {
            if (typeof(T).IsValueType)
            {
                if (resolver is Container root)
                {
                    return root.CreateValue<T>(ownership);
                }
                if (resolver is ScopedContainer scope)
                {
                    return scope.CreateInstanceCore<T>(typeof(T), ownership, scope);
                }
            }
            return (T)resolver.CreateInstance(typeof(T), ownership);
        }

        public static bool TryCreateInstance(this IObjectResolver resolver, Type type, out object instance, Ownership ownership = Ownership.External)
        {
            try
            {
                instance = resolver.CreateInstance(type, ownership);
                return true;
            }
            catch (VContainerException)
            {
                instance = default;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryCreateInstance<T>(this IObjectResolver resolver, out T instance, Ownership ownership = Ownership.External)
        {
            try
            {
                instance = resolver.CreateInstance<T>(ownership);
                return true;
            }
            catch (VContainerException)
            {
                instance = default;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T CreateInstanceOrDefault<T>(this IObjectResolver resolver, T defaultValue = default, Ownership ownership = Ownership.External)
            => resolver.TryCreateInstance(out T instance, ownership) ? instance : defaultValue;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryResolve<T>(this IObjectResolver resolver, out T resolved, object key = null)
        {
            if (resolver.TryResolve(typeof(T), out var r, key))
            {
                resolved = (T)r;
                return true;
            }

            resolved = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T ResolveOrDefault<T>(this IObjectResolver resolver, T defaultValue = default, object key = null)
        {
            if (resolver.TryResolve(typeof(T), out var value, key))
            {
                return (T)value;
            }

            return defaultValue;
        }

        // Using from CodeGen
        [Preserve]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object ResolveNonGeneric(this IObjectResolver resolve, Type type, object key = null) => resolve.Resolve(type, key);

        public static object ResolveOrParameter(
            this IObjectResolver resolver,
            Type parameterType,
            string parameterName,
            IReadOnlyList<IInjectParameter> parameters,
            object key = null)
        {
            if (parameters == null)
            {
                return resolver.Resolve(parameterType, key);
            }
            
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (parameter.Match(parameterType, parameterName))
                {
                    return parameter.GetValue(resolver);
                }
            }

            return key != null ?
                resolver.Resolve(parameterType, key) :
                resolver.Resolve(parameterType);
        }
    }
}
