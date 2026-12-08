namespace OutWit.Shared.Intelligence.Agent
{
    /// <summary>
    /// Opens agent sessions over the host's tools: one registry, one dispatcher, one policy for every session and for
    /// every other front.
    /// </summary>
    public interface IIntelligenceAgentRuntime
    {
        /// <summary>
        /// Opens a session.
        /// </summary>
        /// <param name="options">What it is opened with.</param>
        /// <returns>The session.</returns>
        IIntelligenceAgentSession OpenSession(IntelligenceAgentSessionOptions options);
    }
}
