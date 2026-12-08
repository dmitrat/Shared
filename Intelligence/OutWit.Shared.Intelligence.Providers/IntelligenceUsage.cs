using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;
using OutWit.Common.Values;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// The tokens a request spent, as the service counted them: a count the service did not give is null, never 0.
    /// </summary>
    public sealed class IntelligenceUsage : ModelBase
    {
        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceUsage other && InputTokens == other.InputTokens && OutputTokens == other.OutputTokens &&
                   CachedInputTokens == other.CachedInputTokens && ReasoningTokens == other.ReasoningTokens;
        }

        /// <inheritdoc />
        public override IntelligenceUsage Clone()
        {
            return new IntelligenceUsage { InputTokens = InputTokens, OutputTokens = OutputTokens, CachedInputTokens = CachedInputTokens, ReasoningTokens = ReasoningTokens };
        }

        #endregion

        #region Properties

        /// <summary>The input tokens; null when not counted.</summary>
        public int? InputTokens { get; set; }

        /// <summary>The output tokens, thinking included where the service counts it there; null when not counted.</summary>
        public int? OutputTokens { get; set; }

        /// <summary>The input tokens read from the service's cache; null when not counted.</summary>
        public int? CachedInputTokens { get; set; }

        /// <summary>The output tokens spent thinking; null when not counted.</summary>
        public int? ReasoningTokens { get; set; }

        #endregion
    }
}
