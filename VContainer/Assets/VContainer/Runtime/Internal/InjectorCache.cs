using System;
using System.Collections.Concurrent;
using System.Reflection;

namespace VContainer.Internal
{
    public static class InjectorCache
    {
        static readonly ConcurrentDictionary<Type, IInjector> Injectors = new ConcurrentDictionary<Type, IInjector>();

        public static IInjector GetOrBuild(Type type)
        {
            return Injectors.GetOrAdd(type, key =>
            {
                // SourceGenerator
                var name = key.FullName;
                if (key.IsNested && !key.IsGenericType && name != null)
                {
                    var start = name.LastIndexOf('.') + 1;
                    name = name.Substring(0, start) + InjectorName.ForNestedType(name.Substring(start));
                }
                else
                {
                    name += "GeneratedInjector";
                }
                var generatedType = key.Assembly.GetType(name, false);
                if (generatedType != null)
                {
                    return (IInjector)Activator.CreateInstance(generatedType);
                }

                // IL weaving (Deprecated)
                var getter = key.GetMethod("__GetGeneratedInjector", BindingFlags.Static | BindingFlags.Public);
                if (getter != null)
                {
                    return (IInjector)getter.Invoke(null, null);
                }
                return ReflectionInjector.Build(key);
            });
        }
    }
}
