using System;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Schema;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// A registered tool as a catalog holds it: its definition, its schemas read, and its handler, which only the
    /// dispatcher runs. The entry keeps its own copy of the definition and gives a copy out: what the catalog resolves
    /// a call by never changes under it. The handler is a service, compared and copied by reference.
    /// </summary>
    public sealed class IntelligenceToolCatalogEntry : ModelBase
    {
        #region Fields

        private readonly IntelligenceToolDefinition m_definition;

        #endregion

        #region Constructors

        internal IntelligenceToolCatalogEntry(IntelligenceToolContribution contribution)
        {
            ArgumentNullException.ThrowIfNull(contribution);
            m_definition = contribution.Definition.Clone();
            Handler = contribution.Handler;
            Input = new IntelligenceToolSchema(m_definition.InputSchema);
            Output = string.IsNullOrWhiteSpace(m_definition.OutputSchema) ? null : new IntelligenceToolSchema(m_definition.OutputSchema);
        }

        private IntelligenceToolCatalogEntry(IntelligenceToolCatalogEntry entry)
        {
            m_definition = entry.m_definition.Clone();
            Handler = entry.Handler;
            Input = entry.Input.Clone();
            Output = entry.Output?.Clone();
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolCatalogEntry other && m_definition.Is(other.m_definition, tolerance) && ReferenceEquals(Handler, other.Handler);
        }

        /// <inheritdoc />
        public override IntelligenceToolCatalogEntry Clone()
        {
            return new IntelligenceToolCatalogEntry(this);
        }

        #endregion

        #region Properties

        /// <summary>
        /// The name the tool was registered under.
        /// </summary>
        public string Name => m_definition.Name;

        /// <summary>
        /// What the tool is: a copy, so changing it changes nothing in the catalog.
        /// </summary>
        public IntelligenceToolDefinition Definition => m_definition.Clone();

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
