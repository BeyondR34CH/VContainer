namespace VContainer.Internal
{
    internal static class InjectorName
    {
        // Escape underscores before replacing CLR nesting separators so A_B+C and A+B_C stay distinct.
        public static string ForNestedType(string metadataName)
            => metadataName.Replace("_", "_0").Replace("+", "_1") + "NestedInjector";
    }
}
