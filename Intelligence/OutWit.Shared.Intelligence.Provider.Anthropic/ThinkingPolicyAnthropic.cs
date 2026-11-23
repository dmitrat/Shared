using System;
using System.Linq;
using Anthropic.Models.Messages;

namespace OutWit.Shared.Intelligence.Provider.Anthropic
{
    /// <summary>
    /// Keeps a model's thinking out of the short structured answer's output limit. Thinking tokens count against the
    /// same limit, so a model that thinks by default could spend all of it before the answer. Each model family gets
    /// the lowest setting its documentation accepts; a model not named here keeps its default, which for earlier
    /// models is no thinking.
    /// </summary>
    internal static class ThinkingPolicyAnthropic
    {
        #region Constants

        // Thinking is on by default and turns off only with between_tools.
        private static readonly string[] BETWEEN_TOOLS = ["claude-sonnet-5-5"];

        // Thinking is on by default and turns off with disabled at the default effort.
        private static readonly string[] DISABLED = ["claude-sonnet-5", "claude-opus-5", "claude-haiku-5-5"];

        // Thinking is always on; effort is the only control, and low keeps it short.
        private static readonly string[] LOW_EFFORT =
            ["claude-opus-5-5", "claude-fable-5", "claude-fable-5-1", "claude-fable-5-2", "claude-mythos-5", "claude-mythos-5-1", "claude-mythos-5-2"];

        private const int SNAPSHOT_DATE_LENGTH = 8;

        #endregion

        #region Functions

        /// <summary>
        /// Gives the request the thinking setting that suits its model.
        /// </summary>
        /// <param name="parameters">The request without a thinking setting.</param>
        /// <param name="model">The model the request is sent to.</param>
        /// <returns>The request, with its thinking or effort set when its model needs it.</returns>
        internal static MessageCreateParams Apply(MessageCreateParams parameters, string model)
        {
            if (Matches(model, BETWEEN_TOOLS))
                return parameters with { Thinking = new ThinkingConfigBetweenTools() };
            if (Matches(model, DISABLED))
                return parameters with { Thinking = new ThinkingConfigDisabled() };
            if (Matches(model, LOW_EFFORT))
                return parameters with { OutputConfig = new OutputConfig { Format = parameters.OutputConfig?.Format, Effort = Effort.Low } };
            return parameters;
        }

        // A family's own identifier or its dated snapshot, never a later model that shares the prefix:
        // claude-opus-5-5 is not a snapshot of claude-opus-5.
        private static bool Matches(string model, string[] families)
        {
            return families.Any(family => model == family ||
                model.Length == family.Length + 1 + SNAPSHOT_DATE_LENGTH && model.StartsWith(family + "-", StringComparison.Ordinal) &&
                model.Substring(family.Length + 1).All(char.IsAsciiDigit));
        }

        #endregion
    }
}
