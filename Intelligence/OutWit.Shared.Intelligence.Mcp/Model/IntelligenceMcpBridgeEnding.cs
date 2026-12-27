namespace OutWit.Shared.Intelligence.Mcp.Model
{
    /// <summary>
    /// How an <see cref="IntelligenceMcpBridge"/> ended.
    /// </summary>
    public enum IntelligenceMcpBridgeEnding
    {
        /// <summary>
        /// No window of the program answers; nothing was read from the agent.
        /// </summary>
        NotRunning,

        /// <summary>
        /// The program runs as another user or with other rights (as an administrator); nothing was read from the agent.
        /// </summary>
        NotAllowed,

        /// <summary>
        /// The agent left, and what it had asked for was answered.
        /// </summary>
        AgentLeft,

        /// <summary>
        /// The program closed, or lets no one in any more.
        /// </summary>
        ProgramLeft
    }
}
