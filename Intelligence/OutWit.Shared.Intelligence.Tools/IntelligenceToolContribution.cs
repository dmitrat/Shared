using System;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// A tool as its owner contributes it: the definition and the handler that runs it.
    /// </summary>
    public sealed class IntelligenceToolContribution
    {
        #region Constructors

        /// <summary>
        /// Creates the contribution.
        /// </summary>
        /// <param name="definition">What the tool is; copied.</param>
        /// <param name="handler">What runs it.</param>
        public IntelligenceToolContribution(IntelligenceToolDefinition definition, IIntelligenceToolHandler handler)
        {
            Definition = definition?.Clone() ?? throw new ArgumentNullException(nameof(definition));
            Handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the tool is.
        /// </summary>
        public IntelligenceToolDefinition Definition { get; }

        /// <summary>
        /// What runs it.
        /// </summary>
        public IIntelligenceToolHandler Handler { get; }

        #endregion
    }
}
