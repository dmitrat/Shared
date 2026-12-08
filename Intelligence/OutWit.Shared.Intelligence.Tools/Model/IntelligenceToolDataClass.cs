namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// How sensitive the data a call returns may be: the host decides from it where a result may travel.
    /// </summary>
    public enum IntelligenceToolDataClass
    {
        /// <summary>
        /// Nothing a reader of the result must not see.
        /// </summary>
        Public,

        /// <summary>
        /// The application's own working data.
        /// </summary>
        Internal,

        /// <summary>
        /// Data of a person or an organization that is not to leave approved places.
        /// </summary>
        Confidential,

        /// <summary>
        /// Data that leaves the application only under an explicit, audited policy.
        /// </summary>
        Restricted
    }
}
