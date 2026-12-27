namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What a host's review does with the model's answer.
    /// </summary>
    public enum IntelligenceAnswerVerdictKind
    {
        /// <summary>
        /// The turn ends as the model ended it.
        /// </summary>
        Accept,

        /// <summary>
        /// The answer goes back to the model with a remark; once in a turn.
        /// </summary>
        AskAgain,

        /// <summary>
        /// The host's words take the answer's place.
        /// </summary>
        Replace
    }
}
