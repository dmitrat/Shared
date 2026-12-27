namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Where a capability's state comes from.
    /// </summary>
    public enum IntelligenceCapabilitySource
    {
        /// <summary>
        /// The provider knows it of its vendor's protocol.
        /// </summary>
        AdapterKnown,

        /// <summary>
        /// The host's configuration says so.
        /// </summary>
        Configured,

        /// <summary>
        /// An explicit probe found it.
        /// </summary>
        Probed,

        /// <summary>
        /// A recorded validation showed it.
        /// </summary>
        Validated,

        /// <summary>
        /// The service itself says so of the model.
        /// </summary>
        EndpointReported
    }
}
