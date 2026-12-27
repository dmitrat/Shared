namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// What a question asks of the person.
    /// </summary>
    public enum IntelligenceQuestionKind
    {
        /// <summary>
        /// To choose one of the options.
        /// </summary>
        One,

        /// <summary>
        /// To choose any number of the options, none included.
        /// </summary>
        Many,

        /// <summary>
        /// To do something, in the application or beside it, and to say when it is done.
        /// </summary>
        Action
    }
}
