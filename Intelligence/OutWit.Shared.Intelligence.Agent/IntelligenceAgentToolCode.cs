namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// The codes of the calls the agent itself did not run, in <c>IntelligenceToolResult.Code</c>: stable, for a host that
    /// says it in its own words. The dispatcher's codes are its own (<c>IntelligenceToolDispatcher</c>).
    /// </summary>
    public static class IntelligenceAgentToolCode
    {
        #region Constants

        /// <summary>The person did not approve the call.</summary>
        public const string NOT_APPROVED = "not-approved";

        /// <summary>The turn made as many calls as its budget allows.</summary>
        public const string CALL_LIMIT = "call-limit";

        /// <summary>The same call ran in the turn as often as its budget allows.</summary>
        public const string REPEATED = "repeated-call";

        /// <summary>The arguments are not a JSON object.</summary>
        public const string UNREADABLE_ARGUMENTS = "unreadable-arguments";

        /// <summary>The tool is not among those offered, is no longer here, or cannot be used at the moment.</summary>
        public const string NOT_OFFERED = "not-offered";

        /// <summary>The person gave no answer to the model's question.</summary>
        public const string NOT_ANSWERED = "not-answered";

        /// <summary>The application could not ask the person, or could not read their answer.</summary>
        public const string NOT_ASKED = "not-asked";

        /// <summary>The turn ended before the call started.</summary>
        public const string NOT_STARTED = "not-started";

        /// <summary>The turn ended while the call ran: what it did is not known.</summary>
        public const string CUT_WHILE_RUNNING = "cut-while-running";

        #endregion
    }
}
