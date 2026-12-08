using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers.Model
{
    /// <summary>
    /// A model's call of a declared tool: the provider's id of the call, the tool's name and the arguments as a JSON
    /// object. Untrusted: whoever runs the tool checks all three.
    /// </summary>
    public sealed class IntelligenceToolCallPart : IntelligencePart
    {
        #region Constructors

        /// <summary>
        /// Creates the part.
        /// </summary>
        /// <param name="callId">The provider's id of the call.</param>
        /// <param name="name">The tool's name.</param>
        /// <param name="arguments">The arguments, a JSON object as text.</param>
        public IntelligenceToolCallPart(string callId, string name, string arguments)
        {
            CallId = callId ?? string.Empty;
            Name = name ?? string.Empty;
            Arguments = string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments;
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolCallPart other && string.Equals(CallId, other.CallId, StringComparison.Ordinal) &&
                   string.Equals(Name, other.Name, StringComparison.Ordinal) && string.Equals(Arguments, other.Arguments, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override IntelligenceToolCallPart Clone()
        {
            return new IntelligenceToolCallPart(CallId, Name, Arguments);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The provider's id of the call: the tool's answer names it.
        /// </summary>
        public string CallId { get; }

        /// <summary>
        /// The tool's name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The arguments, a JSON object as text.
        /// </summary>
        public string Arguments { get; }

        #endregion
    }
}
