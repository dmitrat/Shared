using System;
using OutWit.Common.Abstract;
using OutWit.Common.Values;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Agent.Model
{
    /// <summary>
    /// A tool call of a turn, and how it ended.
    /// </summary>
    public sealed class IntelligenceTurnCall : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceTurnCall other && string.Equals(CallId, other.CallId, StringComparison.Ordinal) &&
                   string.Equals(Name, other.Name, StringComparison.Ordinal) && string.Equals(Arguments, other.Arguments, StringComparison.Ordinal) &&
                   Result.Is(other.Result, tolerance);
        }

        /// <inheritdoc />
        public override IntelligenceTurnCall Clone()
        {
            return new IntelligenceTurnCall { CallId = CallId, Name = Name, Arguments = Arguments, Result = Result.Clone() };
        }

        #endregion

        #region Properties

        /// <summary>The model's id of the call.</summary>
        public string CallId { get; init; } = string.Empty;

        /// <summary>The tool's name.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>The arguments, a JSON object as text.</summary>
        public string Arguments { get; init; } = string.Empty;

        /// <summary>How the call ended and what it answered, before it was cut to the budget.</summary>
        public IntelligenceToolResult Result { get; init; } = new();

        #endregion
    }
}
