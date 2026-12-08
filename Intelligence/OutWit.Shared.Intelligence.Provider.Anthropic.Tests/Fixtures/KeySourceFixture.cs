using OutWit.Shared.Intelligence.Providers.Interfaces;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures
{
    /// <summary>
    /// A key source that counts its reads.
    /// </summary>
    internal sealed class KeySourceFixture : IIntelligenceKeySource
    {
        #region Constructors

        public KeySourceFixture(string? key)
        {
            Key = key;
        }

        #endregion

        #region IIntelligenceKeySource

        public Task<string?> GetKeyAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Key);
        }

        #endregion

        #region Properties

        public string? Key { get; }

        public int Reads { get; private set; }

        #endregion
    }
}
