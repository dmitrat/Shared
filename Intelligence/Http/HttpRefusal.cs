namespace OutWit.Shared.Intelligence.Http
{
    /// <summary>
    /// What a service's refusal of a request says beyond its status.
    /// </summary>
    internal enum HttpRefusal
    {
        /// <summary>
        /// Nothing more.
        /// </summary>
        Other,

        /// <summary>
        /// The request is longer than the model's context.
        /// </summary>
        ContextFull,

        /// <summary>
        /// The service does not have the model.
        /// </summary>
        ModelMissing
    }
}
