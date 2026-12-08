using System;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// A registered tool as a catalog holds it: its definition, its schemas read, and its handler, which only the
    /// dispatcher runs.
    /// </summary>
    public sealed class IntelligenceToolCatalogEntry
    {
        #region Constructors

        internal IntelligenceToolCatalogEntry(IntelligenceToolContribution contribution)
        {
            ArgumentNullException.ThrowIfNull(contribution);

            Definition = contribution.Definition;
            Handler = contribution.Handler;
            Input = new IntelligenceToolSchema(Definition.InputSchema);
            Output = string.IsNullOrWhiteSpace(Definition.OutputSchema) ? null : new IntelligenceToolSchema(Definition.OutputSchema);
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the tool is.
        /// </summary>
        public IntelligenceToolDefinition Definition { get; }

        /// <summary>
        /// The schema its arguments are held to.
        /// </summary>
        public IntelligenceToolSchema Input { get; }

        /// <summary>
        /// The schema its answer is held to, when it declares one.
        /// </summary>
        public IntelligenceToolSchema? Output { get; }

        /// <summary>
        /// What runs it: the dispatcher's alone.
        /// </summary>
        internal IIntelligenceToolHandler Handler { get; }

        #endregion
    }
}
