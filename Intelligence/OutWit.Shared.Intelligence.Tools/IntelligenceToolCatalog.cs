using System;
using System.Collections.Generic;
using System.Linq;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// The registered tools at one moment, in the order they were registered: what a front lists and what a call is
    /// resolved against. A catalog never changes; the registry's next one has a higher revision.
    /// </summary>
    public sealed class IntelligenceToolCatalog
    {
        #region Fields

        private readonly Dictionary<string, IntelligenceToolCatalogEntry> m_byName;

        #endregion

        #region Constructors

        internal IntelligenceToolCatalog(long revision, IReadOnlyList<IntelligenceToolCatalogEntry> tools)
        {
            Revision = revision;
            Tools = tools;
            m_byName = tools.ToDictionary(tool => tool.Definition.Name, StringComparer.Ordinal);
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
