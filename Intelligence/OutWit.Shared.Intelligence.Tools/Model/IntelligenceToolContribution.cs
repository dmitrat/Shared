using System;
using OutWit.Common.Abstract;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// A tool as its owner contributes it: the definition and the handler that runs it. The handler is a service,
    /// compared and copied by reference.
    /// </summary>
    public sealed class IntelligenceToolContribution : ModelBase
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

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolContribution other && Definition.Is(other.Definition, tolerance) && ReferenceEquals(Handler, other.Handler);
        }

        /// <inheritdoc />
        public override IntelligenceToolContribution Clone()
        {
            return new IntelligenceToolContribution(Definition, Handler);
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
