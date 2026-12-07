namespace VContainer
{
    /// <summary>Determines who disposes an explicitly registered instance.</summary>
    public enum InstanceOwnership
    {
        /// <summary>The caller retains ownership. Disposing the container does not dispose the instance.</summary>
        External,

        /// <summary>
        /// The build takes ownership, including when construction fails. The instance is disposed
        /// even if it is never resolved. An owning registration can be consumed by only one build.
        /// </summary>
        Container,
    }
}
