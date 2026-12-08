using System;
using System.Text.Json;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// One call of a tool, as the dispatcher takes it. Two kinds of facts travel together and are never mixed: what
    /// the caller (a model, an MCP client) supplied, which is untrusted (the name, the arguments, its call id), and
    /// what the host supplied, which is trusted (where the call came from, who it is for, its session, its progress).
    /// Nothing a caller sends can stand in for a host fact.
    /// </summary>
    public sealed class IntelligenceToolInvocation
    {
        #region Constructors

        /// <summary>
        /// Creates a call.
        /// </summary>
        /// <param name="name">The tool's name, as the caller sent it.</param>
        /// <param name="arguments">The arguments, as the caller sent them; copied.</param>
        public IntelligenceToolInvocation(string name, JsonElement arguments)
        {
            Name = name ?? string.Empty;
            Arguments = arguments.ValueKind == JsonValueKind.Undefined ? arguments : arguments.Clone();
        }

        #endregion

        #region Properties

        /// <summary>
        /// The tool's name, as the caller sent it (untrusted).
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The arguments, as the caller sent them (untrusted); undefined for none.
        /// </summary>
        public JsonElement Arguments { get; }

        /// <summary>
        /// The caller's id of the call, when it has one (untrusted; echoed, never relied on).
        /// </summary>
        public string? CallId { get; init; }

        /// <summary>
        /// The host's id of the call.
        /// </summary>
        public Guid InvocationId { get; init; } = Guid.NewGuid();

        /// <summary>
        /// Where the call came from, as the host names it (<c>mcp</c>, <c>agent</c>, <c>test</c>).
        /// </summary>
        public string Origin { get; init; } = string.Empty;

        /// <summary>
        /// The session the call belongs to, as the host names it; null outside a session.
        /// </summary>
        public string? SessionId { get; init; }

        /// <summary>
        /// Who the call is made for, as the host knows them; null when the host has no principal.
        /// </summary>
        public string? Principal { get; init; }

        /// <summary>
        /// A person's approval of this very call, set by the host after its approval workflow; null when none was asked.
        /// </summary>
        public IntelligenceToolApproval? Approval { get; init; }

        /// <summary>
        /// Receives the call's steps, in order, all of them before the answer; null when no one listens.
        /// </summary>
        public IProgress<IntelligenceToolStep>? Progress { get; init; }

        #endregion
    }
}
