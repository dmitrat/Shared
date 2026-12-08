using System.Threading;
using System.Threading.Tasks;
using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Providers
{
    /// <summary>
    /// A key held in memory for the source's lifetime: the key a job brought, a test's key, or none at all for a
    /// key-less local server. It never appears in <see cref="object.ToString"/>.
    /// </summary>
    public sealed class IntelligenceKeySourceFixed : IIntelligenceKeySource
    {
        #region Constants

        /// <summary>
        /// A source with no key.
        /// </summary>
        public static readonly IntelligenceKeySourceFixed NONE = new IntelligenceKeySourceFixed(null);

        #endregion

        #region Fields

        private readonly string? m_key;

        #endregion

        #region Constructors

        /// <summary>
        /// Holds a key.
        /// </summary>
        /// <param name="key">The key, or null for none.</param>
        public IntelligenceKeySourceFixed(string? key)
        {
            m_key = key;
        }

        #endregion

        #region IIntelligenceKeySource

        /// <inheritdoc />
        public Task<string?> GetKeyAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(m_key);
        }

        #endregion

        #region Object

        /// <inheritdoc />
        public override string ToString()
        {
            return m_key is null ? "no key" : "a key";
        }

        #endregion
    }
}
