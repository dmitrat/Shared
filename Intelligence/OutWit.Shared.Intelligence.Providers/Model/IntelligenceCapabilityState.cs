namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Whether an endpoint can do something.
    /// </summary>
    public enum IntelligenceCapabilityState
    {
        /// <summary>
        /// Not known: a restricted use takes it as unsupported.
        /// </summary>
        Unknown,

        /// <summary>
        /// It can.
        /// </summary>
        Supported,

        /// <summary>
        /// It cannot.
        /// </summary>
        Unsupported
    }
}
