using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OutWit.Shared.Intelligence.Tools.Exceptions;
using OutWit.Shared.Intelligence.Tools.Interfaces;
using OutWit.Shared.Intelligence.Tools.Model;

namespace OutWit.Shared.Intelligence.Tools
{
    /// <summary>
    /// The registry of an application's tools: ordered, safe across threads, one tool to a name. A tool registered under
    /// a name that is taken is refused, never shadowing the one there; each registration and each retirement raises the
    /// revision, so a front can tell that its catalog is old.
    /// </summary>
    public sealed class IntelligenceToolRegistry : IIntelligenceToolRegistry
    {
        #region Events

        /// <inheritdoc />
        public event EventHandler? Changed;

        #endregion

        #region Fields

        private readonly object m_lock = new();

        private readonly List<IntelligenceToolCatalogEntry> m_tools = [];

        private long m_revision;

        private IntelligenceToolCatalog? m_snapshot;

        #endregion

        #region IIntelligenceToolRegistry

        /// <inheritdoc />
        public IDisposable Register(IntelligenceToolContribution contribution)
        {
            ArgumentNullException.ThrowIfNull(contribution);

            if (contribution.Definition.Problem() is { } problem)
                throw new ArgumentException(problem, nameof(contribution));

            // The schemas are read before the lock: a schema that cannot be held never reaches the catalog.
            var entry = new IntelligenceToolCatalogEntry(contribution);

            lock (m_lock)
            {
                var holder = m_tools.FirstOrDefault(tool => string.Equals(tool.Name, entry.Name, StringComparison.Ordinal));
                if (holder != null)
                    throw new IntelligenceToolCollisionException(entry.Name, entry.Definition.Owner, holder.Definition.Owner);

                m_tools.Add(entry);
                Revise();
            }

            var lease = new Lease(this, entry);
            Changed?.Invoke(this, EventArgs.Empty);
            return lease;
        }

        /// <inheritdoc />
        public IntelligenceToolCatalog Snapshot()
        {
            lock (m_lock)
                return m_snapshot ??= new IntelligenceToolCatalog(m_revision, m_tools.ToArray());
        }

        #endregion

        #region Tools

        private void Retire(IntelligenceToolCatalogEntry entry)
        {
            lock (m_lock)
            {
                if (!m_tools.Remove(entry))
                    return;

                Revise();
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Revise()
        {
            m_revision++;
            m_snapshot = null;
        }

        #endregion

        #region Nested

        private sealed class Lease : IDisposable
        {
            private IntelligenceToolRegistry? m_registry;

            private readonly IntelligenceToolCatalogEntry m_entry;

            public Lease(IntelligenceToolRegistry registry, IntelligenceToolCatalogEntry entry)
            {
                m_registry = registry;
                m_entry = entry;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref m_registry, null)?.Retire(m_entry);
            }
        }

        #endregion
    }
}
