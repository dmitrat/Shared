using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OutWit.Shared.Intelligence.Tools.Interfaces;

namespace OutWit.Shared.Intelligence.Mcp
{
    /// <summary>
    /// Tells a client that the list of tools it knows is no longer the one there is: once for a run of changes, as a module
    /// that comes registers its tools one after another, and not at all when it has read the changed list already.
    /// </summary>
    internal sealed class IntelligenceMcpChanges
    {
        #region Constants

        /// <summary>How long a run of changes is waited out.</summary>
        public static readonly TimeSpan SETTLE = TimeSpan.FromMilliseconds(200);

        #endregion

        #region Fields

        private readonly IIntelligenceToolRegistry m_registry;

        private readonly Channel<bool> m_changed = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

        private long m_known;

        #endregion

        #region Constructors

        public IntelligenceMcpChanges(IIntelligenceToolRegistry registry)
        {
            m_registry = registry;
            m_known = registry.Snapshot().Revision;
        }

        #endregion

        #region Functions

        /// <summary>
        /// The client read the list.
        /// </summary>
        /// <param name="revision">The revision of the catalog it was read from.</param>
        public void Listed(long revision)
        {
            Interlocked.Exchange(ref m_known, revision);
        }

        /// <summary>
        /// Tells of changes until the token is cancelled.
        /// </summary>
        /// <param name="cancellationToken">Ends the telling.</param>
        /// <returns>A task that ends with it.</returns>
        public async Task TellAsync(CancellationToken cancellationToken)
        {
            m_registry.Changed += OnRegistryChanged;
            try
            {
                while (await m_changed.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    await Task.Delay(SETTLE, cancellationToken).ConfigureAwait(false);
                    m_changed.Reader.TryRead(out _);
                    if (Interlocked.Read(ref m_known) != m_registry.Snapshot().Revision)
                        Signal.Tell();
                }
            }
            catch (OperationCanceledException)
            {
                // The session is over.
            }
            finally
            {
                m_registry.Changed -= OnRegistryChanged;
            }
        }

        #endregion

        #region Event Handlers

        private void OnRegistryChanged(object? sender, EventArgs e)
        {
            m_changed.Writer.TryWrite(true);
        }

        #endregion

        #region Properties

        /// <summary>
        /// What the protocol's server listens to: it knows how each revision of the protocol tells a client of a changed list.
        /// </summary>
        public Collection Signal { get; } = new();

        #endregion

        #region Nested

        /// <summary>A collection that holds no tool, those being the registry's, and only says that it changed.</summary>
        internal sealed class Collection : McpServerPrimitiveCollection<McpServerTool>
        {
            public void Tell()
            {
                RaiseChanged();
            }
        }

        #endregion
    }
}
