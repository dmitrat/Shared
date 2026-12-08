namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// Whether and which tool a model may or must call.
    /// </summary>
    public enum IntelligenceToolChoiceKind
    {
        /// <summary>
        /// It decides.
        /// </summary>
        Auto,

        /// <summary>
        /// It calls no tool.
        /// </summary>
        None,

        /// <summary>
        /// It calls at least one tool.
        /// </summary>
        Required,

        /// <summary>
        /// It calls the named tool.
        /// </summary>
        Specific
    }
}
