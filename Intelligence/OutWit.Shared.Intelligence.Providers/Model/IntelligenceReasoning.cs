namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// How much a model may think before it answers, as a request asks for it. A provider maps it to its service's
    /// own control; <see cref="Default"/> leaves the provider's own choice.
    /// </summary>
    public enum IntelligenceReasoning
    {
        /// <summary>The provider's own choice for the model (the service's default, or the provider's policy).</summary>
        Default = 0,

        /// <summary>No thinking where the service can turn it off: the answer comes at once.</summary>
        None = 1,

        /// <summary>A little thinking.</summary>
        Low = 2,

        /// <summary>A middling amount of thinking.</summary>
        Medium = 3,

        /// <summary>As much thinking as the service's control allows short of its extremes.</summary>
        High = 4
    }
}
