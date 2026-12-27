using OutWit.Shared.Intelligence.Providers.Model;
using OutWit.Shared.Intelligence.Providers.Utils;

namespace OutWit.Shared.Intelligence.Providers.Tests.Model
{
    /// <summary>
    /// The models of a service and what is known of the way to it: data compared by value, a failure that says what
    /// failed, and whether an address leaves the network.
    /// </summary>
    [TestFixture]
    public sealed class IntelligenceModelListTests
    {
        #region List Tests

        [Test]
        public void AListComparesByValueAndSaysWhatFailedTest()
        {
            var model = new IntelligenceModelInfo
            {
                Id = "m", DisplayName = "M", ContextTokens = 8192, MaximumOutputTokens = 1000, SizeBytes = 5, IsLoaded = true, IsRemote = false,
                Capabilities = new IntelligenceCapabilities().With(IntelligenceCapability.VisionInput, IntelligenceCapabilityState.Supported, IntelligenceCapabilitySource.EndpointReported)
            };
            var list = IntelligenceModelList.Of([model]);

            Assert.Multiple(() =>
            {
                Assert.That(list.Clone().Is(list), Is.True);
                Assert.That(IntelligenceModelList.Of([new IntelligenceModelInfo { Id = "m", DisplayName = "M" }]).Is(list), Is.False);
                Assert.That((list.IsListed, IntelligenceModelList.Of([]).IsListed), Is.EqualTo((true, true)), "a service with no models yet did answer");
                Assert.That(IntelligenceModelList.Failed(IntelligenceTransportErrorCode.AccessDenied, 401).IsListed, Is.False);
                Assert.That(IntelligenceModelList.Unreadable().IsListed, Is.False);
                Assert.That(IntelligenceModelList.Unreadable().Is(IntelligenceModelList.Of([])), Is.False);
                Assert.That(IntelligenceModelList.Failed(IntelligenceTransportErrorCode.AccessDenied, 401).Clone().StatusCode, Is.EqualTo(401));
            });
        }

        #endregion

        #region Address Tests

        [TestCase("http://localhost:11434/v1", false)]
        [TestCase("http://127.0.0.1:1234/v1", false)]
        [TestCase("http://[::1]:1234/v1", false)]
        [TestCase("http://10.1.2.3/v1", false)]
        [TestCase("http://172.16.0.9/v1", false)]
        [TestCase("http://172.32.0.9/v1", true)]
        [TestCase("http://192.168.1.20:8080/v1", false)]
        [TestCase("http://169.254.7.7/v1", false)]
        [TestCase("http://[fd00::12]/v1", false)]
        [TestCase("http://[fe80::12]/v1", false)]
        [TestCase("http://[::ffff:192.168.1.20]/v1", false)]
        [TestCase("http://[2001:db8::1]/v1", true)]
        [TestCase("http://8.8.8.8/v1", true)]
        [TestCase("http://gpu-server:11434/v1", false)]
        [TestCase("http://lab-machine.local:11434/v1", false)]
        [TestCase("http://models.home.arpa/v1", false)]
        [TestCase("https://api.openai.com/v1", true)]
        [TestCase("https://local.example.com/v1", true)]
        [TestCase("not an address", true)]
        [TestCase(null, true)]
        public void AnAddressSaysWhetherItLeavesTheNetworkTest(string? url, bool isHosted)
        {
            Assert.That(IntelligenceAddress.IsHosted(url), Is.EqualTo(isHosted));
        }

        #endregion

        #region Connection Tests

        [Test]
        public void AConnectionNeedsNoModelToAskForTheModelsTest()
        {
            var connection = new IntelligenceConnection { IsPromptCached = false };

            Assert.Multiple(() =>
            {
                Assert.That(connection.Problem(), Does.Contain("model"));
                Assert.That(connection.ServiceProblem(), Is.Null);
                Assert.That(new IntelligenceConnection { BaseUrl = "ftp://x", ModelId = "m" }.ServiceProblem(), Does.Contain("base URL"));
                Assert.That(connection.Clone().Is(connection), Is.True);
                Assert.That(new IntelligenceConnection().Is(connection), Is.False);
            });
        }

        [Test]
        public void AConnectionSaysHowAServerLoadsItsModelTest()
        {
            var connection = new IntelligenceConnection { ModelId = "m", ContextTokens = 32768, KeepLoaded = Timeout.InfiniteTimeSpan };

            Assert.Multiple(() =>
            {
                Assert.That(connection.Problem(), Is.Null);
                Assert.That(connection.Clone().Is(connection), Is.True);
                Assert.That(new IntelligenceConnection { ModelId = "m", ContextTokens = 4096, KeepLoaded = Timeout.InfiniteTimeSpan }.Is(connection), Is.False);
                Assert.That(new IntelligenceConnection { ModelId = "m", ContextTokens = 32768 }.Is(connection), Is.False);
                Assert.That(new IntelligenceConnection { ModelId = "m", ContextTokens = 0 }.Problem(), Does.Contain("context"));
                Assert.That(new IntelligenceConnection { ModelId = "m", KeepLoaded = TimeSpan.FromSeconds(-5) }.Problem(), Does.Contain("kept loaded"));
                Assert.That(new IntelligenceConnection { ModelId = "m", KeepLoaded = TimeSpan.Zero }.Problem(), Is.Null);
            });
        }

        [Test]
        public void ADescriptorIsHostedUnlessSaidOtherwiseTest()
        {
            var descriptor = new IntelligenceDescriptor { ProviderKey = "p" };

            Assert.That(descriptor.IsHosted, Is.True);
            Assert.That(new IntelligenceDescriptor { ProviderKey = "p", IsHosted = false }.Is(descriptor), Is.False);
            Assert.That(new IntelligenceDescriptor { ProviderKey = "p", IsHosted = false }.Clone().IsHosted, Is.False);
        }

        #endregion
    }
}
