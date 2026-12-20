using System.Collections.Generic;

namespace VContainer
{
    public interface IInjector
    {
        void Inject(object instance, IObjectResolver resolver, IReadOnlyList<IInjectParameter> parameters);
        object CreateInstance(IObjectResolver resolver, IReadOnlyList<IInjectParameter> parameters);
    }

    /// <summary>Generated constructor injection that returns the value without boxing it.</summary>
    public interface IInjector<T> : IInjector
    {
        T CreateInstanceTyped(IObjectResolver resolver, IReadOnlyList<IInjectParameter> parameters);
    }
}
