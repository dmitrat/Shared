using System;
using System.Collections.Generic;
using System.Linq;
using OutWit.Common.Abstract;

namespace OutWit.Shared.Intelligence.Tools.Model
{
    /// <summary>
    /// The registered tools at one moment, in the order they were registered: what a front lists and what a call is
    /// resolved against. A catalog never changes; the registry's next one has a higher revision.
    /// </summary>
    public sealed class IntelligenceToolCatalog : ModelBase
    {
        #region Fields

        private readonly Dictionary<string, IntelligenceToolCatalogEntry> m_byName;

        #endregion

        #region Constructors

        internal IntelligenceToolCatalog(long revision, IReadOnlyList<IntelligenceToolCatalogEntry> tools)
        {
            Revision = revision;
            Tools = tools;
            m_byName = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        }

        #endregion

        #region ModelBase

        /// <inheritdoc />
        public override bool Is(ModelBase modelBase, double tolerance = DEFAULT_TOLERANCE)
        {
            return modelBase is IntelligenceToolCatalog other && Revision == other.Revision && Tools.Count == other.Tools.Count &&
                   Tools.Zip(other.Tools).All(pair => pair.First.Is(pair.Second, tolerance));
        }

        /// <inheritdoc />
        public override IntelligenceToolCatalog Clone()
        {
            return new IntelligenceToolCatalog(Revision, Tools.Select(tool => tool.Clone()).ToArray());
        }

        #endregion

        #region Functions

        /// <summary>
        /// The tool of a name.
        /// </summary>
        /// <param name="name">The name, as JSON has it: case counts.</param>
        /// <returns>The tool; null when there is none of that name.</returns>
        public IntelligenceToolCatalogEntry? Find(string? name)
        {
            return name != null && m_byName.TryGetValue(name, out var tool) ? tool : null;
        }

        #endregion

        #region Properties

        /// <summary>
        /// The revision: higher for every registration and every retirement.
        /// </summary>
        public long Revision { get; }

        /// <summary>
        /// The tools, in the order they were registered.
        /// </summary>
        public IReadOnlyList<IntelligenceToolCatalogEntry> Tools { get; }

        #endregion
    }
}
