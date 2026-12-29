using System;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Mcp.Model
{
    /// <summary>
    /// What an <see cref="IntelligenceMcpBridge"/> says to an agent by itself while the program is not open.
    /// </summary>
    public sealed class IntelligenceMcpAbsence : ModelBase
    {
        #region Constants

        /// <summary>What a call is answered that was under way when the program closed, unless the host says it better.</summary>
        public const string INTERRUPTED = "The program closed before the call ended. The call may have been carried out, whole or in part: look before making it again.";

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceMcpAbsence other && Server.Is(other.Server, tolerance) && string.Equals(Message, other.Message, StringComparison.Ordinal) &&
                   string.Equals(NotAllowedMessage, other.NotAllowedMessage, StringComparison.Ordinal) &&
                   string.Equals(InterruptedMessage, other.InterruptedMessage, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceMcpAbsence Clone()
        {
            return new IntelligenceMcpAbsence { Server = Server.Clone(), Message = Message, NotAllowedMessage = NotAllowedMessage, InterruptedMessage = InterruptedMessage };
        }

        #endregion

        #region Properties

        /// <summary>
        /// Who the program's server is, as the program says it: an agent that came before the program is told it once and not
        /// again. Only the name, the title, the version and the instructions are used.
        /// </summary>
        public required IntelligenceMcpServerOptions Server { get; init; }

        /// <summary>What a call is answered while the program is not open (<c>Open Reports, then ask again.</c>).</summary>
        public required string Message { get; init; }

        /// <summary>
        /// What a call is answered while the program runs as another user or with other rights (as an administrator); empty for
        /// <see cref="Message"/>.
        /// </summary>
        public string NotAllowedMessage { get; init; } = string.Empty;

        /// <summary>What a call is answered that was under way when the program closed.</summary>
        public string InterruptedMessage { get; init; } = INTERRUPTED;

        #endregion
    }
}
