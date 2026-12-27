using System;
using System.Text.Json;
using OutWit.Common.Abstract;
using OutWit.Common.Values;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// One call of a tool, as the dispatcher takes it. Two kinds of facts travel together and are never mixed: what
    /// the caller (a model, an MCP client) supplied, which is untrusted (the name, the arguments, its call id), and
    /// what the host supplied, which is trusted (where the call came from, who it is for, its session, its progress, its time).
    /// Nothing a caller sends can stand in for a host fact. The progress and the time are services, compared and copied by reference.
    /// </summary>
    public sealed class IntelligenceToolInvocation : ModelBase
    {
        #region Constants

        private static readonly IDisposable NO_ONE_MEASURES = new Unmeasured();

        #endregion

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

        #region Functions

        /// <summary>
        /// Says that the tool asks a person: until what it returns is disposed, their time counts against no limit, neither
        /// the tool's own nor that of the agent's turn the call belongs to; the call can still be cancelled. For any tool that
        /// waits for a person, one that opens the application's own dialog included.
        /// </summary>
        /// <returns>What to dispose once the person answered.</returns>
        /// <example><code>using (invocation.PersonIsAsked())
        ///     return await dialog.ShowAsync(cancellationToken);</code></example>
        public IDisposable PersonIsAsked()
        {
            return PersonTime?.PersonIsAsked() ?? NO_ONE_MEASURES;
        }

        // The same call as the dispatcher gives it to the handler: its steps said through the gate, its time measured here.
        internal IntelligenceToolInvocation Running(IProgress<IntelligenceToolStep>? progress, IIntelligencePersonTime personTime)
        {
            return Copy(Arguments, progress, personTime);
        }

        internal IntelligenceToolInvocation Taking(JsonElement arguments)
        {
            return Copy(arguments, Progress, PersonTime);
        }

        private IntelligenceToolInvocation Copy(JsonElement arguments, IProgress<IntelligenceToolStep>? progress, IIntelligencePersonTime? personTime)
        {
            return new IntelligenceToolInvocation(Name, arguments)
            {
                CallId = CallId, InvocationId = InvocationId, Origin = Origin, SessionId = SessionId, Principal = Principal, Caller = Caller, Approval = Approval?.Clone(),
                Progress = progress, PersonTime = personTime
            };
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolInvocation other && string.Equals(Name, other.Name, StringComparison.Ordinal) &&
                   Arguments.ValueKind == other.Arguments.ValueKind &&
                   (Arguments.ValueKind == JsonValueKind.Undefined || string.Equals(Arguments.GetRawText(), other.Arguments.GetRawText(), StringComparison.Ordinal)) &&
                   string.Equals(CallId, other.CallId, StringComparison.Ordinal) && InvocationId == other.InvocationId &&
                   string.Equals(Origin, other.Origin, StringComparison.Ordinal) && string.Equals(SessionId, other.SessionId, StringComparison.Ordinal) &&
                   string.Equals(Principal, other.Principal, StringComparison.Ordinal) && string.Equals(Caller, other.Caller, StringComparison.Ordinal) &&
                   Approval.Check(other.Approval) && ReferenceEquals(Progress, other.Progress) &&
                   ReferenceEquals(PersonTime, other.PersonTime);
        }

        /// <inheritdoc />
        public override IntelligenceToolInvocation Clone()
        {
            return Copy(Arguments, Progress, PersonTime);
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
        /// The program outside the application that makes the call, by the name it gives itself (untrusted: for words and a log,
        /// never the ground of a permission); null for a call from inside.
        /// </summary>
        public string? Caller { get; init; }

        /// <summary>
        /// A person's approval of this very call, set by the host after its approval workflow; null when none was asked.
        /// </summary>
        public IntelligenceToolApproval? Approval { get; init; }

        /// <summary>
        /// Receives the call's steps, in order, all of them before the answer; null when no one listens.
        /// </summary>
        public IProgress<IntelligenceToolStep>? Progress { get; init; }

        /// <summary>
        /// What measures the call's time and is told while a person is asked, set by the one who makes the call; null when no
        /// one measures it.
        /// </summary>
        public IIntelligencePersonTime? PersonTime { get; init; }

        #endregion

        #region Nested

        private sealed class Unmeasured : IDisposable
        {
            public void Dispose()
            {
            }
        }

        #endregion
    }
}
