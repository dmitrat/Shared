using System;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Agent.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Mcp.Model
{
    /// <summary>
    /// Who an MCP server is, which tools it offers and who approves a call. The filter and the broker are services, compared
    /// and copied by reference.
    /// </summary>
    public sealed class IntelligenceMcpServerOptions : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceMcpServerOptions other && string.Equals(Name, other.Name, StringComparison.Ordinal) &&
                   string.Equals(Title, other.Title, StringComparison.Ordinal) && string.Equals(Version, other.Version, StringComparison.Ordinal) &&
                   string.Equals(Instructions, other.Instructions, StringComparison.Ordinal) && string.Equals(Origin, other.Origin, StringComparison.Ordinal) &&
                   string.Equals(Principal, other.Principal, StringComparison.Ordinal) && Grace == other.Grace && ReferenceEquals(Offers, other.Offers) &&
                   ReferenceEquals(Approvals, other.Approvals);
        }

        /// <inheritdoc />
        public override IntelligenceMcpServerOptions Clone()
        {
            return new IntelligenceMcpServerOptions
            {
                Name = Name, Title = Title, Version = Version, Instructions = Instructions, Origin = Origin, Principal = Principal, Grace = Grace,
                Offers = Offers, Approvals = Approvals
            };
        }

        #endregion

        #region Properties

        /// <summary>The server's name, as clients and their settings have it (<c>reports</c>).</summary>
        public required string Name { get; init; }

        /// <summary>The application's name for people; empty for <see cref="Name"/>.</summary>
        public string Title { get; init; } = string.Empty;

        /// <summary>The application's version.</summary>
        public string Version { get; init; } = "0.0.0";

        /// <summary>What a client's model should know of the application and its tools before it calls one; empty for nothing.</summary>
        public string Instructions { get; init; } = string.Empty;

        /// <summary>Where the dispatcher and the policy are told a call comes from.</summary>
        public string Origin { get; init; } = "mcp";

        /// <summary>
        /// Who the calls are made for, as the host knows them: over stdio and over the pipe that is the user who runs the
        /// application. A client says nothing of them that could be relied on.
        /// </summary>
        public string? Principal { get; init; }

        /// <summary>
        /// Which of the registry's tools an agent outside may see and call; null for all. Asked at every listing and every call;
        /// what it turns away is not there for the client.
        /// </summary>
        public Func<IntelligenceToolCatalogEntry, bool>? Offers { get; init; }

        /// <summary>
        /// Who asks a person to approve a call the policy wants approved: the application's own window, the same that asks for
        /// its assistant. Null runs no call that needs approval.
        /// </summary>
        public IIntelligenceApprovalBroker? Approvals { get; init; }

        /// <summary>How long the calls of a client that left may go on: enough for an answer already on its way.</summary>
        public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(5);

        #endregion
    }
}
